using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HighlightActions.App;

internal sealed class Controller : IDisposable
{
    public static readonly string SettingsPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HighlightActions", "settings.json");

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly HwndSource? _messages;
    private readonly IconWindow _icon = new();
    private readonly SelectionWatcher? _watcher;
    private readonly Tray? _tray;
    private readonly PowerToys _powerToys;
    private readonly TextTransfer? _transfer;
    private readonly string _settingsPath;
    private volatile AppSettings _settings = new();
    private (nint Window, int X, int Y) _offered;
    private ActionListWindow? _list;
    private ResultWindow? _result, _past, _note;
    private readonly ResultHistory _history = new();
    private SettingsForm? _settingsForm;
    private WelcomeForm? _welcome;
    private string? _lastApp;
    private bool _busy;
    private bool _disposed;
    // Read by the watcher's thread.
    private volatile bool _floating;
    private readonly CancellationTokenSource _exit = new();
    private readonly List<Task> _running = [];
    private Task _activeTransfer = Task.CompletedTask;
    // Kept in memory only, so a prompt can be reused until the app closes.
    private string _lastPrompt = "";

    public Controller(string settingsPath, string workFolder, bool showWelcome = false) : this(settingsPath, workFolder, allowScripts: false, showWelcome: showWelcome) { }

    internal Controller(string settingsPath, string workFolder, bool allowScripts, bool showWelcome = false, string? toolLogs = null)
    {
        _settingsPath = settingsPath;
        _powerToys = toolLogs is null ? new(() => _settings, workFolder, allowScripts) : new(() => _settings, workFolder, allowScripts) { ToolLogs = toolLogs };
        try
        {
            _settings = AppSettings.Load(settingsPath, out var invalid);
            _messages = new HwndSource(new HwndSourceParameters("HighlightActions") { ParentWindow = -3, WindowStyle = 0 });
            _messages.AddHook(OnMessage);
            _transfer = new(new Desktop(_messages, () => _settings.MaxCharacters));
            _tray = new(() => _settings, () => _lastApp, () => _history.Entries);
            _tray.HistoryPicked += entry => Guard(() => ShowPast(entry).FocusResult());
            _tray.ClearHistory += _history.Clear;
            _transfer.RestoreFailed += () => _tray.Notify("What you had copied before could not be put back, because another app was using the clipboard.");
            _tray.TogglePause += () => Change(s => s.Paused = !s.Paused);
            _tray.ToggleApp += app => Change(s => { if (s.IsExcluded(app)) s.ExcludedApps.RemoveAll(a => new AppSettings { ExcludedApps = [a] }.IsExcluded(app)); else s.ExcludedApps.Add(app); });
            _tray.OpenSettings += () => Guard(OpenSettings);
            _tray.Exit += () => Application.Current.Shutdown();
            _icon.Clicked += () => _ = OpenListAsync(_offered.Window, _offered.X, _offered.Y, keyboard: false);
            _watcher = new(() => _settings);
            _watcher.Failed += e => _ui.BeginInvoke(() => Report("Highlight detection stopped. Restart the app.", e));
            _icon.IsVisibleChanged += (_, _) => UpdateFloating();
            _watcher.Pressed += input =>
            {
                // Scrolling sends many of these, and they only matter while something is open.
                if (input.Kind != MouseKind.Wheel || _floating) _ui.BeginInvoke(() => OnPressed(input));
            };
            _watcher.Selected += (window, x, y) => _ui.BeginInvoke(() =>
            {
                if (_disposed || _settings.Paused || _busy || _list is not null) return;
                _lastApp = SelectionWatcher.ProcessName(window);
                _offered = (window, x, y);
                _icon.Offer(x, y, _settings.IconVisibleMs);
            });
            if (invalid) NotifyInvalid();
            _icon.Look = IconPicture.Look(settingsPath, _settings);
            RegisterHotkey();
            AdvancedPasteCli.TryDelete(workFolder);
            var firstRun = !File.Exists(settingsPath);
            if (firstRun) Guard(() => _settings.Save(settingsPath));
            if (firstRun || showWelcome)
            {
                // The first run, or after an install/reinstall. The welcome message also reports what is missing.
                var welcome = OpenWelcome();
                welcome.Show();
                welcome.Activate();
            }
            else _ = WarmUpAsync();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal WelcomeForm OpenWelcome()
    {
        if (_welcome is { } open) return open;
        var form = _welcome = new WelcomeForm(_settings.Hotkey, Tray.StartsWithWindows, CheckSetupAsync);
        form.FormClosed += (_, _) => _welcome = null;
        form.SettingsRequested += () => Guard(OpenSettings);
        form.StartupChosen += on => Guard(() => { if (Tray.StartsWithWindows != on) Tray.StartsWithWindows = on; });
        form.OpenPageRequested += OpenPage;
        form.OpenPowerToysRequested += () => Guard(_powerToys.OpenAdvancedPasteSettings);
        return form;
    }

    private async Task<SetupStatus> CheckSetupAsync()
    {
        try
        {
            if (_powerToys.ExecutablePath is null) return new(false, null, null);
            var model = (await _powerToys.GetCatalogAsync(_exit.Token)).DefaultProvider;
            return new(true, model is null ? null : $"{model.Name} ({model.ServiceType})", null);
        }
        catch (Exception e) { Log.Error("Check setup", e); return new(true, null, e.Message); }
    }

    private void OpenPage(string url) => Guard(() => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose());

    private void OpenSettings()
    {
        if (_settingsForm is { } open) { open.Activate(); return; }
        // Reading the file again also picks up edits made by hand.
        Apply(LoadSettings());
        var form = _settingsForm = new SettingsForm(_settings, Tray.StartsWithWindows, RunningApps(),
            IconPicture.Look(_settingsPath, _settings), _powerToys.DetectedPath, SaveSettings);
        form.FormClosed += (_, _) => _settingsForm = null;
        form.OpenFileRequested += () => Guard(() =>
        {
            if (!File.Exists(_settingsPath)) _settings.Save(_settingsPath);
            OpenInNotepad(_settingsPath);
        });
        form.OpenLogRequested += () => Guard(() => OpenInNotepad(Log.FilePath));
        form.OpenProjectRequested += OpenPage;
        form.ShowFileRequested += path => Guard(() => Process.Start(new ProcessStartInfo(
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\""))?.Dispose());
        form.CreateAction = CreateAction;
        form.TurnAction = TurnAction;
        form.ToolChanged += () => _ = FillActionsAsync(form);
        form.WelcomeRequested += () => { var welcome = OpenWelcome(); welcome.Show(); welcome.Activate(); };
        form.Show();
        form.Activate();
        _ = FillActionsAsync(form);
    }

    internal (PasteAction?, string?) CreateAction(string name, string prompt, string description)
    {
        try
        {
            var action = _powerToys.AddAction(name, prompt, description);
            // PowerToys can give a new action the number of a deleted one that was hidden here.
            var key = AppSettings.Key(action);
            if (_settings.IsHidden(key)) Change(s => s.HiddenActions.Remove(key));
            return (action, null);
        }
        // The message is for the user, and can contain the name of an action, which does not belong in the log.
        catch (InvalidOperationException e) { return (null, e.Message); }
        catch (Exception e) { Log.Error("Add an action", e); return (null, e.Message); }
    }

    internal string? TurnAction(int id, bool on)
    {
        try { _powerToys.TurnAction(id, on); return null; }
        catch (InvalidOperationException e) { return e.Message; }
        catch (Exception e) { Log.Error("Turn an action on or off", e); return e.Message; }
    }

    private async Task FillActionsAsync(SettingsForm form)
    {
        IReadOnlyList<PasteAction>? actions = null;
        string? problem = null;
        try { actions = (await _powerToys.GetCatalogAsync(_exit.Token)).Actions; }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { Log.Error("List actions for settings", e); problem = e.Message; }
        if (form.IsDisposed) return;
        var (all, off) = actions is null ? (null, null) : _powerToys.WithOff(actions);
        form.ShowActions(all, problem, off);
    }

    private static void OpenInNotepad(string path) =>
        Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), [path]))?.Dispose();

    internal string? SaveSettings(Action<AppSettings> edit, bool? startWithWindows, IconChange? icon)
    {
        var oldHotkey = _settings.Hotkey;
        var hotkeyChanged = false;
        try
        {
            var settings = LoadSettings();
            edit(settings);
            if (icon is not null)
            {
                settings.IconStyle = icon.Style;
                if (icon.NewPicture is not null) settings.IconImage = IconPicture.FileName;
            }
            if (!string.IsNullOrWhiteSpace(settings.Hotkey) && Hotkey.Parse(settings.Hotkey) is null)
                return $"The hotkey \"{settings.Hotkey}\" is not valid.";
            if (!string.Equals(settings.Hotkey, oldHotkey, StringComparison.Ordinal))
            {
                if (TryRegisterHotkey(settings.Hotkey) is { } problem)
                {
                    TryRegisterHotkey(oldHotkey);
                    return problem;
                }
                hotkeyChanged = true;
            }
            var startupChanged = false;
            try
            {
                // This comes first because it is the easiest to undo.
                if (startWithWindows is { } start && Tray.StartsWithWindows != start) { Tray.StartsWithWindows = start; startupChanged = true; }
                if (icon?.NewPicture is { } picture) IconPicture.Save(_settingsPath, picture);
                settings.Save(_settingsPath);
            }
            catch
            {
                if (startupChanged) try { Tray.StartsWithWindows = !Tray.StartsWithWindows; } catch (Exception e) { Log.Error("Undo start with Windows", e); }
                if (hotkeyChanged) TryRegisterHotkey(oldHotkey);
                throw;
            }
            CommitSettings(settings);
            return null;
        }
        catch (Exception e) { Log.Error("Save settings", e); return $"Could not save: {e.Message}"; }
    }

    private static List<string> RunningApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { if (process.MainWindowHandle != 0 && process.Id != Environment.ProcessId) names.Add(process.ProcessName); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return [.. names];
    }

    public void Report(string message, Exception e)
    {
        Log.Error(message, e);
        _tray?.Notify($"{message} Details: {Log.FilePath}");
    }

    private void NotifyInvalid() => _tray?.Notify($"The settings file is not valid, so defaults are in use. Your version was kept as {_settingsPath}.invalid");

    private AppSettings LoadSettings()
    {
        AppSettings settings;
        bool invalid;
        try { settings = AppSettings.Load(_settingsPath, out invalid, mustRead: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException("The settings file is in use by another program. Try again.", e); }
        if (invalid) NotifyInvalid();
        return settings;
    }

    private async Task WarmUpAsync()
    {
        try { await _powerToys.GetCatalogAsync(_exit.Token); }
        catch (OperationCanceledException) when (_exit.IsCancellationRequested) { }
        catch (Exception e) { _tray?.Notify(e.Message); }
    }

    private void UpdateFloating() => _floating = _icon.IsVisible || _list is not null;

    private void OnPressed(MouseInput input)
    {
        if (!_icon.Contains(input.X, input.Y)) _icon.Dismiss();
        if (_list is { } list && !list.Contains(input.X, input.Y)) list.Close();
    }

    private nint OnMessage(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0x312) return 0;
        handled = true;
        var window = Native.GetForegroundWindow();
        if (!SelectionWatcher.IsAllowed(window, _settings)) return 0;
        _lastApp = SelectionWatcher.ProcessName(window);
        var (x, y) = SelectionWatcher.PointFor(window);
        _ = OpenListAsync(window, x, y, keyboard: true);
        return 0;
    }

    private async Task OpenListAsync(nint window, int x, int y, bool keyboard)
    {
        if (_disposed || _busy || _transfer is null) return;
        _busy = true;
        try
        {
            _icon.Dismiss();
            _list?.Close();
            var loading = _powerToys.GetCatalogAsync(_exit.Token);
            var capture = _transfer.CaptureAsync(window);
            _activeTransfer = capture;
            var source = await capture;
            if (_disposed) { _ = Swallow(loading); return; }
            if (source is null) { Message("Nothing to work on", "Could not read any selected text here.", x, y); _ = Swallow(loading); return; }
            if (source.Text.Length > _settings.MaxCharacters) { Message("Too much text", $"The selection is longer than {_settings.MaxCharacters:N0} characters.", x, y); _ = Swallow(loading); return; }
            var catalog = await loading;
            // Loading can take a while. Do not open the list if the user has gone to another app.
            if (_disposed || Native.GetForegroundWindow() != window) return;
            var model = catalog.DefaultProvider;
            var settings = _settings;
            var actions = settings.Arrange(catalog.Actions).Where(a => !settings.IsHidden(AppSettings.Key(a))).ToList();
            var formats = PasteFormats.All.Where(f => !settings.IsHidden(PasteFormats.Key(f))).ToList();
            var prompt = !settings.IsHidden(AppSettings.PromptKey);
            if (formats.Count == 0 && model is null) { Message("No AI model set up", "Add a model in PowerToys Settings > Advanced Paste.", x, y); return; }
            if (formats.Count == 0 && actions.Count == 0 && !prompt) { Message("No actions to show", "All of them are hidden. Choose what to show in Settings > Actions.", x, y); return; }
            var list = _list = new ActionListWindow(actions, model is null
                ? "No AI model is set up. To use your own actions, add one in PowerToys Settings > Advanced Paste."
                : model.Name, keyboard, ai: model is not null,
                footerTip: model is null ? null : $"Default model in PowerToys: {model.Name} ({model.ServiceType})", prompt: prompt, formats: formats, history: _history.Entries);
            list.Closed += (_, _) => { if (_list == list) _list = null; UpdateFloating(); };
            UpdateFloating();
            list.Picked += action =>
            {
                list.Close();
                var window = OpenResult(action.Name, null, source, x, y);
                if (keyboard) window.TakeKeyboard();
                _ = RunAsync(window, AdvancedPasteCli.ActionArguments(action.Id), source);
            };
            list.HistoryPicked += entry => { list.Close(); var window = OpenResult(entry.Title, null, source, x, y, fromHistory: true); window.ShowResult(entry.Text); window.FocusText(); };
            // The window hides at once, and shows again only to report a problem.
            list.HistoryReplace += entry => { list.Close(); var window = OpenResult(entry.Title, null, source, x, y, fromHistory: true); window.ShowResult(entry.Text); window.RequestReplace(); };
            list.CopyHistory = entry => Copy(OutputText.MatchLineEndings(source.Text, entry.Text));
            list.HistoryCleared += _history.Clear;
            list.PromptPicked += () =>
            {
                list.Close();
                var window = OpenResult("Custom prompt", _lastPrompt, source, x, y);
                window.RunRequested += prompt =>
                {
                    _lastPrompt = prompt;
                    window.StartWorking();
                    _ = RunAsync(window, AdvancedPasteCli.PromptArguments(prompt), source);
                };
                window.TakeFocus();
            };
            list.FormatPicked += format => { list.Close(); _ = PasteAsAsync(format, source, x, y, keyboard); };
            list.ShowNear(x, y, 8);
            if (keyboard) list.TakeFocus();
        }
        catch (Exception e) { Log.Error("Open list", e); Message("Something went wrong", e.Message, x, y); }
        finally { _busy = false; }
    }

    private async Task PasteAsAsync(PasteFormat format, CapturedText source, int x, int y, bool keyboard)
    {
        if (_disposed || _busy || _transfer is null || _messages is null) return;
        var name = PasteFormats.Name(format);
        try
        {
            string? html = null;
            if (PasteFormats.NeedsHtml(format))
            {
                _busy = true;
                try
                {
                    var capture = _transfer.CaptureHtmlAsync(source);
                    _activeTransfer = capture;
                    var formatted = await capture;
                    if (_disposed) return;
                    if (formatted.Problem is { } problem) { Message(name, problem, x, y); return; }
                    html = formatted.Html;
                }
                finally { _busy = false; }
            }
            var input = format == PasteFormat.Markdown ? PasteFormats.MarkdownInput(source.Text, html) : source.Text;
            // PowerToys removes the line breaks from plain text here.
            if (input is null)
            {
                Message(name, "This app gave only plain text, so there is no formatting to convert.", x, y);
                return;
            }
            if (format is PasteFormat.Json or PasteFormat.Markdown)
            {
                var window = OpenResult(name, null, source, x, y);
                if (keyboard) window.TakeKeyboard();
                await RunAsync(window, AdvancedPasteCli.FormatArguments(format), source with { Text = input });
                return;
            }
            var path = format == PasteFormat.HtmlFile
                ? _powerToys.SaveFile(".html", PasteFormats.HtmlPage(html, source.Text))
                : _powerToys.SaveFile(".txt", OutputText.MatchLineEndings("", source.Text));
            Message(name, _transfer.ReplaceLateCopyWith(source.Window, () => ClipboardStore.WriteFile(_messages.Handle, path))
                ? "The file is on the clipboard. Paste it into a folder or an email."
                : "The clipboard is in use by another app. Try again.", x, y);
        }
        catch (Exception e) { Log.Error("Paste as", e); if (!_disposed) Message(name, e.Message, x, y); }
    }

    /// <param name="fromHistory">Uses a window of its own, so that a running action goes on.</param>
    private ResultWindow OpenResult(string title, string? prompt, CapturedText source, int x, int y, bool fromHistory = false)
    {
        _note?.Close();
        if (!fromHistory) _result?.Close();
        var window = fromHistory ? NewPast(title) : NewResult(title, prompt);
        var open = true;
        window.Closed += (_, _) => open = false;
        window.ReplaceRequested += async text =>
        {
            if (_disposed || _busy || _transfer is null || _messages is null) return;
            _busy = true;
            try
            {
                window.Hide();
                var replace = _transfer.ReplaceAsync(source, text);
                _activeTransfer = replace;
                var outcome = await replace;
                if (outcome == ReplaceResult.Replaced) { if (open) window.Close(); return; }
                if (outcome == ReplaceResult.Overwritten)
                {
                    if (!open || _disposed) return;
                    window.Show();
                    window.ShowMessage("Something else was copied, so nothing was replaced. Use Copy to get the result.");
                    return;
                }
                var output = OutputText.MatchLineEndings(source.Text, text);
                var copied = outcome == ReplaceResult.SelectionChanged
                    ? _transfer.ReplaceLateCopyWith(source.Window, () => ClipboardStore.WriteText(_messages.Handle, output, false))
                    : ClipboardStore.WriteText(_messages.Handle, output, false);
                if (!open || _disposed) return;
                window.Show();
                window.ShowMessage((outcome switch
                {
                    ReplaceResult.SelectionChanged => "The selection changed, so nothing was replaced.",
                    ReplaceResult.NotTaken => "The app did not take the text.",
                    ReplaceResult.WindowUnavailable => "Could not return to the original window.",
                    _ => "The clipboard is in use by another app.",
                }) + (copied ? " The result is on the clipboard." : " Use Copy to try again."));
            }
            catch (Exception e) { Log.Error("Replace", e); if (open && !_disposed) { window.Show(); window.ShowMessage(e.Message); } }
            finally { _busy = false; }
        };
        window.CopyRequested += text =>
        {
            if (Copy(OutputText.MatchLineEndings(source.Text, text))) window.Close();
            else window.ShowMessage("The clipboard is in use by another app. Try again.");
        };
        window.ShowNear(x, y, 8);
        return window;
    }

    internal async Task RunAsync(ResultWindow window, string[] what, CapturedText source)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_exit.Token);
        var open = true;
        void OnClosed(object? sender, EventArgs e) { open = false; cancel.Cancel(); }
        window.Closed += OnClosed;
        var started = DateTime.Now;
        void ReportFailure(Failure why, string? code, (string Type, string Message)? reason)
        {
            var facts = $"Error code: {code ?? "none"}\nDefault model: {_powerToys.LastModel ?? "unknown"}\nStarted: {started:T}, failed after {(DateTime.Now - started).TotalSeconds:0} s";
            // The reason itself stays out of the log, because an AI service can quote the text in it. So does the custom prompt.
            Log.Problem("Action failed", $"{why.Message} {why.Advice} ({(what[0] == "--custom-action" ? "action " : "")}{what[1]}, {facts.ReplaceLineEndings(", ")}{(reason is { } r ? $", {r.Type}" : "")})");
            if (!open) return;
            var said = reason?.Message is { } m ? $"\n\nPowerToys reported:\n{(m.Length > 1500 ? m[..1500] + "\u2026" : m)}" : "";
            window.ShowFailure(why, $"{facts}{said}");
        }
        try
        {
            var cli = _powerToys.OpenCli();
            cancel.CancelAfter(TimeSpan.FromSeconds(_settings.TimeoutSeconds));
            // Away from this thread, so it can still clean up while Dispose waits for it.
            var token = cancel.Token;
            var work = Task.Run(() => cli.TransformAsync(what, source.Text, token));
            _running.RemoveAll(t => t.IsCompleted);
            _running.Add(work);
            var result = await work;
            if (!open) return;
            if (result.Success && _settings.KeepHistory) _history.Add(window.Title, result.Text, DateTime.Now);
            if (result.Success) { window.ShowResult(result.Text); return; }
            var reason = await Task.Run(() => PowerToysLog.Reason(_powerToys.ToolLogs, started));
            var why = Failure.Explain(result.Text, result.Code, reason?.Message);
            ReportFailure(why, result.Code, reason);
        }
        catch (OperationCanceledException) { if (open && !_exit.IsCancellationRequested) ReportFailure(Failure.NoAnswer(_settings.TimeoutSeconds), "timeout", null); }
        catch (Exception e) { Log.Error("Run action", e); if (open) window.ShowMessage(e.Message); }
        finally { window.Closed -= OnClosed; }
    }

    /// <summary>Opens a result from the tray. Nothing is selected then, so it can only be copied. A running action goes on.</summary>
    internal ResultWindow ShowPast(HistoryEntry entry)
    {
        var window = NewPast(entry.Title);
        window.CopyRequested += text =>
        {
            if (Copy(OutputText.MatchLineEndings("", text))) window.Close();
            else window.ShowMessage("The clipboard is in use by another app. Try again.");
        };
        window.ShowResult(entry.Text, canReplace: false);
        Native.GetCursorPos(out var p);
        window.ShowNear(p.X, p.Y, 8);
        return window;
    }

    private ResultWindow NewPast(string title)
    {
        _past?.Close();
        var window = _past = new ResultWindow(title);
        window.Closed += (_, _) => { if (_past == window) _past = null; };
        return window;
    }

    /// <summary>Copies a result. If a slow app then copies something over it, the result is put back.</summary>
    private bool Copy(string text) => _messages is not null && _transfer is not null
        && _transfer.ReplaceLateCopyWith(0, () => ClipboardStore.WriteText(_messages.Handle, text, false));

    internal IReadOnlyList<HistoryEntry> Past => _history.Entries;

    /// <summary>Has a window of its own, because closing the result window would stop a running action.</summary>
    internal ResultWindow Message(string title, string text, int x, int y)
    {
        _note?.Close();
        var window = _note = new ResultWindow(title);
        window.Closed += (_, _) => { if (_note == window) _note = null; };
        window.ShowMessage(text);
        window.ShowNear(x, y, 8);
        return window;
    }

    private ResultWindow NewResult(string title, string? prompt = null)
    {
        var window = _result = new ResultWindow(title, prompt);
        window.Closed += (_, _) => { if (_result == window) _result = null; };
        return window;
    }

    private static async Task Swallow(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("Background catalog load", e); }
    }

    // Starts from the file, so edits the user made by hand are kept.
    private void Change(Action<AppSettings> edit) => Guard(() =>
    {
        var settings = LoadSettings();
        edit(settings);
        settings.Save(_settingsPath);
        Apply(settings);
    });

    private string? Apply(AppSettings settings, bool notify = true)
    {
        CommitSettings(settings);
        return RegisterHotkey(notify);
    }

    private void CommitSettings(AppSettings settings)
    {
        _settings = settings;
        if (!settings.KeepHistory) _history.Clear();
        _icon.Look = IconPicture.Look(_settingsPath, settings);
        _tray?.Update(settings.Paused);
        _watcher?.SettingsChanged();
        if (settings.Paused) _icon.Dismiss();
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { Report(e.Message, e); }
    }

    private string? RegisterHotkey(bool notify = true)
    {
        var problem = TryRegisterHotkey(_settings.Hotkey);
        if (problem is not null && notify) _tray?.Notify(problem);
        return problem;
    }

    private string? TryRegisterHotkey(string hotkey)
    {
        if (_messages is null) return null;
        Native.UnregisterHotKey(_messages.Handle, 1);
        if (string.IsNullOrWhiteSpace(hotkey)) return null;
        return Hotkey.Parse(hotkey) is not { } key ? $"The hotkey \"{hotkey}\" is not valid."
            : !Native.RegisterHotKey(_messages.Handle, 1, key.Modifiers | 0x4000, key.VirtualKey) ? $"Another app already uses {hotkey}. Choose another hotkey in Settings."
            : null;
    }

    private void WaitForTaskWithoutDeadlock(Task task, TimeSpan timeout)
    {
        if (task.IsCompleted) return;
        if (!_ui.CheckAccess() || _ui.HasShutdownStarted || _ui.HasShutdownFinished)
        {
            task.ContinueWith(_ => { }, TaskScheduler.Default).Wait(timeout);
            return;
        }
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = timeout };
        void Stop() { timer.Stop(); frame.Continue = false; }
        timer.Tick += (_, _) => Stop();
        _ = task.ContinueWith(_ => _ui.BeginInvoke(Stop), TaskScheduler.Default);
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        catch (InvalidOperationException) { }
        finally { timer.Stop(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _settingsForm?.Close();
        _welcome?.Close();
        _list?.Close();
        _result?.Close();
        _past?.Close();
        _note?.Close();
        _icon.Dismiss();
        _icon.Close();
        if (_messages is not null) Native.UnregisterHotKey(_messages.Handle, 1);
        _watcher?.Dispose();
        _tray?.Dispose();
        // Stops a running request and waits until the file with the user's text is gone.
        _exit.Cancel();
        var pending = _running.Where(t => !t.IsCompleted).ToArray();
        if (pending.Length > 0)
            Task.WhenAll(pending).ContinueWith(_ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(6));
        if (!_activeTransfer.IsCompleted)
            WaitForTaskWithoutDeadlock(_activeTransfer, TimeSpan.FromSeconds(2));
        if (_transfer is not null && !_transfer.LateCopy.IsCompleted)
            WaitForTaskWithoutDeadlock(_transfer.LateCopy, TimeSpan.FromMilliseconds(500));
        // Destroying the HWND triggers WM_RENDERALLFORMATS if delayed clipboard text is still offered.
        _messages?.Dispose();
        _powerToys?.DeleteSavedFile();
        _exit.Dispose();
    }
}
