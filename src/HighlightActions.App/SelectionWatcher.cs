using System.Diagnostics;

namespace HighlightActions.App;

/// <summary>Turns mouse events into "text was probably just selected here".</summary>
internal sealed class SelectionWatcher : IDisposable
{
    private readonly MouseHook _hook = new();
    private readonly Func<AppSettings> _settings;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _checkGate = new();
    private CancellationTokenSource? _check;
    private bool _disposed;
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly Task[] _loops;
    // A hash is enough to notice a change, without keeping what the user selected.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, int> _lastSelection = new();

    public event Action<MouseInput>? Pressed;
    public event Action<nint, int, int>? Selected;
    public event Action<Exception>? Failed;

    public SelectionWatcher(Func<AppSettings> settings)
    {
        _settings = settings;
        _loops = [Run(PumpAsync), Run(WatchSelectAllAsync)];
    }

    /// <summary>Call after the settings were replaced, so a paused check can start again.</summary>
    public void SettingsChanged()
    {
        lock (_checkGate)
        {
            if (_disposed || _changed.CurrentCount != 0) return;
            try { _changed.Release(); }
            catch (SemaphoreFullException) { }
        }
    }

    private CancellationTokenSource? ReplaceCheck()
    {
        lock (_checkGate)
        {
            if (_disposed) return null;
            _check?.Cancel();
            return _check = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        }
    }

    private void CancelCheck()
    {
        lock (_checkGate) _check?.Cancel();
    }

    private Task Run(Func<Task> loop) => Task.Run(async () =>
    {
        try { await loop(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!Volatile.Read(ref _disposed)) Failed?.Invoke(e); }
    });

    /// <summary>Reads the state of Ctrl, A and the other modifiers. A keyboard hook would see everything the user types.</summary>
    private async Task WatchSelectAllAsync()
    {
        static bool Down(int key) => Native.GetAsyncKeyState(key) < 0;
        var detector = new SelectAllDetector();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(SelectAllDetector.FastMs));
        while (await timer.WaitForNextTickAsync(_stop.Token))
        {
            var settings = _settings();
            if (settings.Paused || !settings.ShowAfterSelectAll)
            {
                await _changed.WaitAsync(_stop.Token);
                detector = new();
                continue;
            }
            var period = TimeSpan.FromMilliseconds(SelectAllDetector.IntervalMs(Native.IdleMs()));
            if (timer.Period != period) timer.Period = period;
            var ctrl = Down(0x11);
            if (!detector.Process(ctrl, Down(0x41), ctrl && (Down(0x10) || Down(0x12) || Down(0x5B) || Down(0x5C)))) continue;
            if (ReplaceCheck() is { } cts) _ = CheckAsync(null, false, cts);
        }
    }

    /// <summary>The pointer when it is over the window, otherwise the middle of the window.</summary>
    internal static (int X, int Y) PointFor(nint window)
    {
        Native.GetCursorPos(out var p);
        if (!Native.GetWindowRect(window, out var r) || (p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom)) return (p.X, p.Y);
        return ((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    private async Task PumpAsync()
    {
        var gestures = new GestureDetector(Math.Max(6, Native.GetSystemMetrics(68) * 2), Native.GetDoubleClickTime(), Native.GetSystemMetrics(36));
        var textCursorAtPress = false;
        await foreach (var input in _hook.Events.ReadAllAsync(_stop.Token))
        {
            if (input.Kind != MouseKind.LeftUp)
            {
                CancelCheck();
                if (!Volatile.Read(ref _disposed)) Pressed?.Invoke(input);
            }
            if (input.Kind == MouseKind.LeftDown) textCursorAtPress = Native.IsTextCursor();
            if (!gestures.Process(input) || _settings().Paused) continue;
            var textCursor = textCursorAtPress || Native.IsTextCursor();
            if (ReplaceCheck() is { } cts) _ = CheckAsync(input, textCursor, cts);
        }
    }

    /// <param name="mouse">Where the mouse gesture ended, or null after Ctrl+A.</param>
    private async Task CheckAsync(MouseInput? mouse, bool textCursor, CancellationTokenSource cts)
    {
        try
        {
            var ct = cts.Token;
            // Lets the app update its selection, and lets a double click become a triple click.
            await Task.Delay(150, ct);
            var window = Native.GetForegroundWindow();
            if (mouse is { } at && Native.ProcessId(Native.WindowFromPoint(new() { X = at.X, Y = at.Y })) == Environment.ProcessId) return;
            if (!IsAllowed(window, _settings())) return;
            var reading = await SelectionReader.ReadAsync(500, 200, background: true);
            var changed = true;
            if (reading.State is SelectionState.Selected or SelectionState.Empty)
            {
                var hash = reading.Text.GetHashCode();
                changed = !_lastSelection.TryGetValue(window, out var last) || last != hash;
                if (_lastSelection.Count > 500) _lastSelection.Clear();
                _lastSelection[window] = hash;
            }
            var offer = mouse is null ? SelectionPolicy.ShouldOfferAfterSelectAll(reading.State) : SelectionPolicy.ShouldOffer(reading.State, textCursor, changed);
            if (ct.IsCancellationRequested || Volatile.Read(ref _disposed) || !offer) return;
            var (x, y) = mouse is { } m ? (m.X, m.Y) : PointFor(window);
            Selected?.Invoke(window, x, y);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("Selection check", e); }
        finally
        {
            lock (_checkGate)
            {
                if (ReferenceEquals(_check, cts)) _check = null;
            }
            cts.Dispose();
        }
    }

    public static bool IsAllowed(nint window, AppSettings settings)
    {
        if (window == 0 || Native.ClassName(window) == "ConsoleWindowClass" || Native.IsFullScreenBusy()) return false;
        var pid = Native.ProcessId(window);
        if (pid == Environment.ProcessId || Native.IsOutOfReach(pid)) return false;
        return ProcessName(window) is { } name && !settings.IsExcluded(name);
    }

    public static string? ProcessName(nint window)
    {
        try { using var p = Process.GetProcessById((int)Native.ProcessId(window)); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    public void Dispose()
    {
        lock (_checkGate)
        {
            if (_disposed) return;
            _disposed = true;
            _check?.Cancel();
            _check = null;
        }
        _stop.Cancel();
        _hook.Dispose();
        if (Task.WhenAll(_loops).ContinueWith(_ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(1)))
        {
            _stop.Dispose();
            _changed.Dispose();
        }
    }
}
