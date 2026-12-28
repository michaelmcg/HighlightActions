using System.Diagnostics;

namespace HighlightActions.Core;

/// <summary>Everything that touches the user's desktop, so the logic can be tested without sending real input.</summary>
public interface IDesktop
{
    nint ForegroundWindow { get; }
    bool ModifierKeysDown { get; }
    uint ClipboardSequence { get; }
    /// <summary>True when the app that owns this window put the current contents on the clipboard.</summary>
    bool ClipboardIsFrom(nint window);
    /// <summary>True while the user holds Ctrl, or a mouse button over this app: they may be copying something themselves.</summary>
    bool UserMayBeCopying(nint window);
    bool Activate(nint window);
    void SendCopy();
    void SendPaste();
    bool TrySendCopy() { SendCopy(); return true; }
    bool TrySendPaste() { SendPaste(); return true; }
    object? SnapshotClipboard();
    /// <summary>False when another app has the clipboard open.</summary>
    bool RestoreClipboard(object snapshot);
    string? ReadClipboardText();
    /// <summary>The formatted version of the copied text, or null when the app gave only plain text.</summary>
    string? ReadClipboardHtml() => null;
    /// <summary>True when the app says that it copied something although nothing was selected.</summary>
    bool CopiedWithoutSelection => false;
    /// <summary>The process that filled the clipboard, or 0 when Windows does not know.</summary>
    uint ClipboardOwner => 0;
    /// <summary>True while another app, such as a clipboard manager, has the clipboard open.</summary>
    bool ClipboardIsBusy => false;
    /// <summary>Puts text on the clipboard in a way that shows when it is read.</summary>
    bool OfferText(string text, nint target);
    OfferState Offer { get; }
    Task<SelectionReading> ReadSelectionAsync();
    Task Delay(int milliseconds);
}

/// <summary>What happened to the offered text. Gone means that something newer is on the clipboard.</summary>
public enum OfferState { Waiting, ReadByOther, ReadByTarget, Gone }

public sealed record CapturedText(nint Window, string Text, bool FromAccessibility);

/// <param name="Problem">Why the selection could not be used, or null.</param>
/// <param name="Html">Null when the app gives only plain text.</param>
public sealed record HtmlCapture(string? Problem, string? Html);

public enum ReplaceResult { Replaced, WindowUnavailable, SelectionChanged, ClipboardBusy, NotTaken,
    /// <summary>Something else was copied before the app took the text. That must stay on the clipboard.</summary>
    Overwritten }

public sealed class TextTransfer(IDesktop desktop)
{
    private const int PollMs = 25, CopyWaitMs = 1500, LateCopyMs = 10_000;
    private const int UnreadMs = 5000, ReadByOtherMs = 3000, AfterReadMs = 600, RestoreMs = 3000, BusyMs = 500;
    private CancellationTokenSource? _watch;
    private long _lateCopyWindow;
    private long _lateCopyUntil;

    /// <summary>Completes when a copy that did not arrive in time is no longer waited for.</summary>
    public Task LateCopy { get; private set; } = Task.CompletedTask;

    /// <summary>The user's clipboard could not be put back, because another app kept it open.</summary>
    public event Action? RestoreFailed;

    private void CancelWatch()
    {
        Interlocked.Exchange(ref _lateCopyWindow, 0);
        Interlocked.Exchange(ref _lateCopyUntil, 0);
        var watch = Interlocked.Exchange(ref _watch, null);
        if (watch is null) return;
        watch.Cancel();
        watch.Dispose();
    }

    private void StartLateCopy(nint window, object backup, uint before)
    {
        var watch = new CancellationTokenSource();
        Interlocked.Exchange(ref _lateCopyWindow, window);
        Interlocked.Exchange(ref _lateCopyUntil, Stopwatch.GetTimestamp() + Stopwatch.Frequency * (LateCopyMs / 1000));
        var previous = Interlocked.Exchange(ref _watch, watch);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
        LateCopy = UndoLateCopyAsync(window, backup, before, watch);
    }

    /// <summary>Runs <paramref name="write"/> and, if a late-copy watch is active for <paramref name="window"/> (0 for any window), updates it to preserve the written clipboard contents instead of the old backup.</summary>
    public bool ReplaceLateCopyWith(nint window, Func<bool> write)
    {
        var watched = Interlocked.Read(ref _lateCopyWindow);
        if (window == 0) window = (nint)watched;
        var watching = watched != 0 && watched == window && Stopwatch.GetTimestamp() < Interlocked.Read(ref _lateCopyUntil);
        var wrote = write();
        if (wrote && watching)
        {
            if (!desktop.ClipboardIsFrom(window) && desktop.SnapshotClipboard() is { } snapshot)
                StartLateCopy(window, snapshot, desktop.ClipboardSequence);
            else
                CancelWatch();
        }
        return wrote;
    }

    public async Task<CapturedText?> CaptureAsync(nint window)
    {
        CancelWatch();
        if (window == 0 || desktop.ForegroundWindow != window) return null;

        var reading = await desktop.ReadSelectionAsync();
        if (reading.State == SelectionState.Protected) return null;
        if (reading.State == SelectionState.Selected && !string.IsNullOrWhiteSpace(reading.Text))
            return new CapturedText(window, reading.Text, true);

        // Ctrl+C with Shift, Alt or Win still held is a different shortcut in many apps.
        if (!await WaitAsync(() => !desktop.ModifierKeysDown, 1500)) return null;
        if (desktop.ForegroundWindow != window) return null;

        // Without a backup, copying would lose what the user had.
        if (desktop.SnapshotClipboard() is not { } backup) return null;
        var before = desktop.ClipboardSequence;
        if (!desktop.TrySendCopy()) return null;
        if (!await WaitAsync(() => desktop.ClipboardSequence != before, CopyWaitMs))
        {
            // Nothing was selected, or the app is slow. A copy that still arrives would replace what the user had.
            StartLateCopy(window, backup, before);
            return null;
        }

        var copied = Copied;
        var text = await ReadCopyAsync();
        await RestoreAfterCopyAsync(window, backup, copied);
        return string.IsNullOrWhiteSpace(text) ? null : new CapturedText(window, text, false);
    }

    /// <summary>Gets the formatted version of text that was captured before. It copies the selection and restores the clipboard.</summary>
    public async Task<HtmlCapture> CaptureHtmlAsync(CapturedText source)
    {
        const string changed = "The selection changed. Highlight the text again.", gone = "Could not return to the original window.";
        CancelWatch();
        if (!desktop.Activate(source.Window)
            || !await WaitAsync(() => desktop.ForegroundWindow == source.Window, 800)) return new(gone, null);
        await desktop.Delay(80);
        if (source.FromAccessibility)
        {
            // Also makes sure that something is selected, because Ctrl+C without a selection can stop a command.
            var now = await desktop.ReadSelectionAsync();
            if (now.State != SelectionState.Selected || !OutputText.SameText(now.Text, source.Text)) return new(changed, null);
        }
        if (!await WaitAsync(() => !desktop.ModifierKeysDown, 1500)) return new("Release Ctrl, Shift, Alt and Win, then try again.", null);
        if (desktop.SnapshotClipboard() is not { } backup) return new("The clipboard is in use by another app. Try again.", null);
        if (desktop.ForegroundWindow != source.Window) return new(gone, null);

        var before = desktop.ClipboardSequence;
        if (!desktop.TrySendCopy()) return new(gone, null);
        if (!await WaitAsync(() => desktop.ClipboardSequence != before, CopyWaitMs))
        {
            StartLateCopy(source.Window, backup, before);
            // The text is known to be selected, so go on without its formatting.
            return new(source.FromAccessibility ? null : changed, null);
        }
        var copied = Copied;
        var text = await ReadCopyAsync();
        await WaitAsync(() => !desktop.ClipboardIsBusy, BusyMs);
        var html = desktop.ReadClipboardHtml();
        await RestoreAfterCopyAsync(source.Window, backup, copied);
        // Apps can report and copy the same selection with small differences, so only a copy is compared with a copy.
        return !source.FromAccessibility && text != source.Text ? new(changed, null) : new(null, html);
    }

    /// <summary>The copied text, or null when nothing was selected.</summary>
    private async Task<string?> ReadCopyAsync()
    {
        // Some apps write the clipboard in several steps.
        await desktop.Delay(50);
        // Otherwise a clipboard manager that is reading the copy would make it look empty.
        await WaitAsync(() => !desktop.ClipboardIsBusy, BusyMs);
        return desktop.CopiedWithoutSelection ? null : desktop.ReadClipboardText();
    }

    private (uint Sequence, uint Owner) Copied => (desktop.ClipboardSequence, desktop.ClipboardOwner);

    // The number also goes up when an app writes in steps or renders late. In a Store app, the process that does this is not the one that owns the window.
    private Task RestoreAfterCopyAsync(nint window, object backup, (uint Sequence, uint Owner) copied) =>
        RestoreAsync(backup, () => desktop.ClipboardSequence != copied.Sequence && !desktop.ClipboardIsFrom(window)
            && (copied.Owner == 0 || desktop.ClipboardOwner != copied.Owner));

    /// <summary>Tries for a while, because another app may have the clipboard open.</summary>
    /// <param name="newer">True when something was copied since, which must stay.</param>
    private async Task RestoreAsync(object backup, Func<bool> newer)
    {
        var waited = 0L;
        for (; ; )
        {
            var start = Stopwatch.GetTimestamp();
            if (newer() || desktop.RestoreClipboard(backup)) return;
            waited += (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (waited >= RestoreMs) { RestoreFailed?.Invoke(); return; }
            start = Stopwatch.GetTimestamp();
            await desktop.Delay(PollMs);
            waited += Math.Max(PollMs, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    private async Task UndoLateCopyAsync(nint window, object backup, uint before, CancellationTokenSource watch)
    {
        var stop = watch.Token;
        try
        {
            for (var waited = 0; waited < LateCopyMs; waited += PollMs)
            {
                await desktop.Delay(PollMs);
                // When in doubt, leave the clipboard alone: undoing the user's own copy would be worse.
                if (stop.IsCancellationRequested || desktop.UserMayBeCopying(window)) return;
                var late = desktop.ClipboardSequence;
                if (late == before) continue;
                if (!desktop.ClipboardIsFrom(window)) return;
                await desktop.Delay(50);
                await RestoreAsync(backup, () => stop.IsCancellationRequested || desktop.UserMayBeCopying(window) || !desktop.ClipboardIsFrom(window));
                return;
            }
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _watch, null, watch) == watch)
                watch.Dispose();
        }
    }

    public async Task<ReplaceResult> ReplaceAsync(CapturedText source, string text)
    {
        CancelWatch();
        if (!desktop.Activate(source.Window)
            || !await WaitAsync(() => desktop.ForegroundWindow == source.Window, 800))
            return ReplaceResult.WindowUnavailable;
        await desktop.Delay(80);

        if (source.FromAccessibility)
        {
            var now = await desktop.ReadSelectionAsync();
            if (now.State != SelectionState.Selected || !OutputText.SameText(now.Text, source.Text))
                return ReplaceResult.SelectionChanged;
        }

        if (!await WaitAsync(() => !desktop.ModifierKeysDown, 1500)) return ReplaceResult.WindowUnavailable;
        if (desktop.SnapshotClipboard() is not { } backup) return ReplaceResult.ClipboardBusy;
        (uint Sequence, uint Owner) copied = default;
        if (!source.FromAccessibility)
        {
            // This app does not say what is selected, so copy again. The user may have changed tabs or clicked elsewhere.
            if (desktop.ForegroundWindow != source.Window) return ReplaceResult.WindowUnavailable;
            var before = desktop.ClipboardSequence;
            if (!desktop.TrySendCopy()) return ReplaceResult.WindowUnavailable;
            if (!await WaitAsync(() => desktop.ClipboardSequence != before, CopyWaitMs))
            {
                StartLateCopy(source.Window, backup, before);
                return ReplaceResult.SelectionChanged;
            }
            copied = Copied;
            // Exactly the same, because some editors copy the whole line when nothing is selected.
            var same = await ReadCopyAsync() == source.Text;
            if (!same || !await WaitAsync(() => !desktop.ModifierKeysDown, 1500))
            {
                await RestoreAfterCopyAsync(source.Window, backup, copied);
                return same ? ReplaceResult.WindowUnavailable : ReplaceResult.SelectionChanged;
            }
        }

        if (desktop.ForegroundWindow != source.Window)
        {
            if (!source.FromAccessibility)
                await RestoreAfterCopyAsync(source.Window, backup, copied);
            return ReplaceResult.WindowUnavailable;
        }

        if (!desktop.OfferText(OutputText.ForReplacement(source.Text, text), source.Window))
        {
            if (!source.FromAccessibility)
                await RestoreAfterCopyAsync(source.Window, backup, copied);
            return ReplaceResult.ClipboardBusy;
        }

        if (desktop.ForegroundWindow != source.Window)
        {
            await RestoreAsync(backup, () => desktop.Offer == OfferState.Gone);
            return ReplaceResult.WindowUnavailable;
        }

        if (!desktop.TrySendPaste())
        {
            await RestoreAsync(backup, () => desktop.Offer == OfferState.Gone);
            return ReplaceResult.WindowUnavailable;
        }
        // The app reads the clipboard some time after the keystroke. Restoring too early pastes the old contents.
        await WaitAsync(() => desktop.Offer is not OfferState.Waiting, UnreadMs);
        // Leave the text there: a very slow app still pastes the right thing.
        if (desktop.Offer == OfferState.Waiting) return ReplaceResult.NotTaken;
        // Another app overwrote the clipboard before anything read our offered text.
        if (desktop.Offer == OfferState.Gone) return ReplaceResult.Overwritten;
        // Another program, such as a clipboard manager, read it first. Windows reports only the first read, so allow extra time.
        if (desktop.Offer == OfferState.ReadByOther) await WaitAsync(() => desktop.Offer == OfferState.Gone, ReadByOtherMs);
        // Some apps read more than once.
        else await WaitAsync(() => desktop.Offer == OfferState.Gone, AfterReadMs);
        await RestoreAsync(backup, () => desktop.Offer == OfferState.Gone);
        return ReplaceResult.Replaced;
    }

    private async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs)
    {
        var waited = 0L;
        for (; ; )
        {
            var start = Stopwatch.GetTimestamp();
            if (condition()) return true;
            waited += (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (waited >= timeoutMs) return false;
            start = Stopwatch.GetTimestamp();
            await desktop.Delay(PollMs);
            waited += Math.Max(PollMs, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
