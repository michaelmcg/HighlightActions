using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HighlightActions.Core;
using Application = System.Windows.Application;

namespace HighlightActions.App.Tests;

/// <summary>Draws each window to a PNG in artifacts/render, and exercises UI windows off-screen.</summary>
public class RenderTests
{
    private const string FoundTool = @"C:\Users\someone\AppData\Local\PowerToys\WinUI3Apps\PowerToys.AdvancedPaste.Cli.exe";
    private static readonly Native.RECT FakeWork = new() { Left = -32000, Top = -32000, Right = -30000, Bottom = -31000 };
    private static readonly Lazy<Dispatcher> UiDispatcher = new(StartUiThread);

    private static Dispatcher StartUiThread()
    {
        Dispatcher? dispatcher = null;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    private static void RunOnUi(Action action)
    {
        Exception? failure = null;
        UiDispatcher.Value.Invoke(() =>
        {
            try { action(); }
            catch (Exception e) { failure = e; }
        });
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void WithFakeMonitor(Action action)
    {
        var previous = FloatingWindow.MonitorAt;
        FloatingWindow.MonitorAt = (_, _) => (FakeWork, 1);
        try { action(); }
        finally { FloatingWindow.MonitorAt = previous; }
    }

    [Fact]
    public void Windows_render_in_both_themes() => RunOnUi(() =>
    {
        var app = Application.Current!;
        var previousTheme = app.ThemeMode;
        try
        {
            foreach (var theme in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                app.ThemeMode = theme;
                Save(new IconWindow(), $"icon-{theme}");
                Save(new IconWindow { Look = new(IconPicture.PictureStyle, TestPicture()) }, $"icon-custom-{theme}");
                foreach (var icon in IconPicture.BuiltIn)
                {
                    Save(new IconWindow { Look = new(icon.Style, null) }, $"icon-{icon.Style}-{theme}");
                    Save(new IconWindow { Look = new(icon.Style, null) }, $"icon1x-{icon.Style}-{theme}", scale: 1);
                }
                Save(new ActionListWindow([new(1, "Fix spelling & grammar"), new(2, "Summarize"), new(3, "A very long action name that cannot fit on one line")], "example-model", false), $"list-{theme}");
                Save(new ResultWindow("Summarize"), $"working-{theme}");
                Save(new ActionListWindow([], "example-model", false), $"list-empty-{theme}");
                Save(new ActionListWindow([.. Enumerable.Range(1, 13).Select(i => new PasteAction(i, $"Action number {i}"))], "a-very-long-model-name-from-a-provider-2026-12-28", false), $"list-long-{theme}");
                Save(new ActionListWindow([new(1, "Hidden")], "No AI model is set up. To use your own actions, add one in PowerToys Settings > Advanced Paste.", false, ai: false), $"list-no-model-{theme}");
                Save(new ResultWindow("Custom prompt", ""), $"prompt-{theme}");
                var asked = new ResultWindow("Custom prompt", "Translate to French");
                asked.ShowResult("Le serveur est tombé en panne hier.");
                Save(asked, $"prompt-result-{theme}");
                var done = new ResultWindow("Fix spelling & grammar");
                done.ShowResult("The server went down yesterday, and we were not able to connect.\r\n\r\nSecond paragraph.");
                Save(done, $"result-{theme}");
                var error = new ResultWindow("Summarize");
                error.ShowMessage("Could not reach the model. Check that it is running.");
                Save(error, $"message-{theme}");
            }
        }
        finally { app.ThemeMode = previousTheme; }
    });

    [Fact]
    public void AppIcon_creates_valid_sizes() => RunOnUi(() =>
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "render");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "app.ico"), AppIcon.Create(true));
        File.WriteAllBytes(Path.Combine(folder, "app-paused.ico"), AppIcon.Create(false));
        foreach (var size in new[] { 16, 20, 24, 32, 48 })
        {
            using var icon = AppIcon.Load(true, new(size, size));
            Assert.Equal(size, icon.Width);
            Assert.NotEqual(0, icon.Handle);
        }
    });

    [Fact]
    public void SettingsForm_edits_saves_and_validates() => RunOnUi(() =>
    {
        var saved = new AppSettings();
        string? answer = "Hotkey is taken", problem = null;
        IconChange? change = null;
        using var form = new SettingsForm(saved, false, ["explorer", "notepad"], IconLook.Default, FoundTool, (edit, _, icon) => { edit(saved); change = icon; return answer; })
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000), ShowProblem = p => problem = p };
        try
        {
            form.Show();
            Assert.True(WaitUntil(() => form.IsHandleCreated));
            Pump(60);
            Assert.False(form.Apply.Enabled);
            for (var i = 0; i < form.Tabs.TabCount; i++) { form.Tabs.SelectedIndex = i; Pump(30); Capture(form, $"settings-{i}"); }

            Assert.Equal("Found automatically: PowerToys.AdvancedPaste.Cli.exe", form.ToolStatus.Text);
            Assert.Equal("PowerToys.AdvancedPaste.Cli.exe", form.ToolStatus.Text.Substring(form.ToolStatus.LinkArea.Start, form.ToolStatus.LinkArea.Length));
            form.CliPath.Text = "missing.exe";
            Assert.Equal(("Not found. Enter the full path.", 0), (form.ToolStatus.Text, form.ToolStatus.LinkArea.Length));
            Assert.True(form.Apply.Enabled);
            Assert.False(form.TrySave());
            Assert.Contains("not found", problem);
            form.CliPath.Text = "";

            form.WaitSeconds.Value = 60;
            form.ShowOnHighlight.Checked = false;
            form.Seconds.Value = 4;
            form.HotkeyBox.Text = "";
            form.Blocked.Items.Remove("cmd");
            form.NewApp.Text = "Game.exe";
            Assert.False(form.TrySave());
            Assert.Equal("Hotkey is taken", problem);
            Assert.True(form.Apply.Enabled);
            Assert.Null(change);

            var folder = Directory.CreateTempSubdirectory();
            try
            {
                var bad = Path.Combine(folder.FullName, "bad.png");
                File.WriteAllText(bad, "not a picture");
                form.ChoosePicture(bad);
                Assert.Contains("could not be read", problem);
                Assert.True(form.Icons["Sparkle"].Checked);
                // Few bytes, but 400 million pixels.
                var huge = Path.Combine(folder.FullName, "huge.png");
                using (var file = File.Create(huge))
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(20_000, 20_000, 96, 96, PixelFormats.BlackWhite, null, new byte[2500 * 20_000], 2500)));
                    encoder.Save(file);
                }
                Assert.True(new FileInfo(huge).Length < 1_000_000);
                form.ChoosePicture(huge);
                Assert.Contains("too many pixels", problem);
                Assert.True(form.Icons["Sparkle"].Checked);
                var settingsPath = Path.Combine(folder.FullName, "settings.json");
                IconPicture.Save(settingsPath, TestPicture());
                form.ChoosePicture(Path.Combine(folder.FullName, IconPicture.FileName));
                Assert.True(form.Icons[IconPicture.PictureStyle].Checked);
                Assert.Null(IconPicture.TryLoad(settingsPath, "missing.png"));
            }
            finally { folder.Delete(true); }

            form.Tabs.SelectedIndex = 0; Pump(30); Capture(form, "settings-0-custom");

            answer = null;
            Assert.True(form.TrySave());
            Assert.False(form.Apply.Enabled);
            // Large pictures are shrunk, and keep their proportions.
            Assert.Equal((256, 128), (change!.NewPicture!.PixelWidth, change.NewPicture.PixelHeight));
            Assert.True(saved.Paused);
            Assert.Equal((60, 4000, ""), (saved.TimeoutSeconds, saved.IconVisibleMs, saved.Hotkey));
            Assert.True(saved.IsExcluded("game"));
            Assert.False(saved.IsExcluded("cmd"));
            Assert.False(form.Colors[0].Parent!.Parent!.Enabled);
            // Saving again must not send the same picture twice.
            Assert.True(form.TrySave());
            Assert.Null(change);
            // A built-in icon can be chosen while the picture is kept for later.
            form.Icons["Wand"].Checked = true;
            Assert.True(form.Apply.Enabled);
            Assert.True(form.TrySave());
            Assert.Equal(new IconChange("Wand", null), change);

            Assert.True(form.Accent.Checked);
            Assert.Equal("", saved.IconColor);
            form.Colors.Single(c => c.AccessibleName == "Green").Checked = true;
            Assert.True(form.Apply.Enabled);
            Assert.True(form.TrySave());
            Assert.Equal("#2EA04F", saved.IconColor);
            form.ChooseColor(new(1, 2, 3));
            Assert.True(form.Custom.Checked && form.TrySave());
            Assert.Equal("#010203", saved.IconColor);
            form.ChooseColor(new(0xE0, 0x4F, 0x9A));
            Assert.False(form.Custom.Checked);
            form.Tabs.SelectedIndex = 0; Pump(30); Capture(form, "settings-0-color");
            form.Accent.Checked = true;
            Assert.True(form.TrySave());
            Assert.Equal("", saved.IconColor);
        }
        finally { form.Close(); }
    });

    [Fact]
    public void SettingsForm_chooses_actions() => RunOnUi(() =>
    {
        var saved = new AppSettings { HiddenActions = ["2", "9", "html"] };
        using var form = new SettingsForm(saved, false, [], IconLook.Default, FoundTool, (edit, _, _) => { edit(saved); return null; })
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        try
        {
            form.Show();
            Pump(60);
            // Before PowerToys answers, and when it cannot, saving keeps the hidden actions.
            Assert.True(form.TrySave());
            Assert.Equal(["2", "9", "html"], saved.HiddenActions);
            form.ShowActions(null, "It did not answer.");
            Assert.Contains("It did not answer.", form.ActionStatus.Text);
            Assert.True(form.TrySave());
            Assert.Equal(["2", "9", "html"], saved.HiddenActions);

            form.ShowActions([new(1, "Fix spelling & grammar"), new(2, "Summarize"), new(3, "Translate to French")], null);
            Assert.False(form.Apply.Enabled);
            Assert.Equal([true, false, true], Enumerable.Range(0, 3).Select(form.Actions.GetItemChecked));
            form.Tabs.SelectedIndex = 1; Pump(30); Capture(form, "settings-actions");
            form.Actions.SetItemChecked(0, false);
            Assert.True(form.Apply.Enabled);
            form.Actions.SetItemChecked(1, true);
            form.ShowPrompt.Checked = false;
            form.Formats[PasteFormat.HtmlFile].Checked = true;
            form.Formats[PasteFormat.Json].Checked = false;
            Assert.True(form.TrySave());
            // Action 9 no longer exists in PowerToys.
            Assert.Equal(["1", "prompt", "json"], saved.HiddenActions);
        }
        finally { form.Close(); }
    });

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint Send(nint window, int message, nint w, nint l);

    [Fact]
    public void History_opens_from_the_list_and_the_tray() => RunOnUi(() => WithFakeMonitor(() =>
    {
        HistoryEntry[] past = [new("Fix spelling & grammar", "Thanks for the report.\nI will look at it today.", DateTime.Today.AddHours(15)),
            new("Summarize", "The meeting moved to Friday, and the budget needs another review before then.", DateTime.Today.AddHours(9))];
        static void Click(System.Windows.Controls.Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        ActionListWindow List(IReadOnlyList<HistoryEntry>? history) => new([new(1, "One"), new(2, "Two")], "example-model", keyboard: false, history: history);

        var none = List([]);
        Assert.Null(none.History.Parent);
        none.Close();
        var app = Application.Current!;
        var previousTheme = app.ThemeMode;
        try
        {
            foreach (var theme in new[] { ThemeMode.Dark, ThemeMode.Light })
            {
                app.ThemeMode = theme;
                var (list, menu, entry) = Open();
                Save(entry, $"history-entry-{theme.Value}"); Save(menu, $"history-{theme.Value}"); Save(list, $"list-with-history-{theme.Value}");
            }

            {
                var (list, menu, entry) = Open();
                HistoryEntry? edited = null, replaced = null, copied = null;
                var cleared = false;
                list.HistoryPicked += e => edited = e;
                list.HistoryReplace += e => replaced = e;
                list.CopyHistory = e => { copied = e; return true; };
                list.HistoryCleared += () => cleared = true;
                // Opened with the mouse, none may take the focus, or the selection in the other app would be lost.
                foreach (var w in new Window[] { list, menu, entry }) Check(w, neverActivates: true);
                // All three stay on the screen, side by side, and count as one for clicks elsewhere.
                Assert.True(list.IsVisible && menu.IsVisible && entry.IsVisible);
                Native.RECT Rect(Window w) { Native.GetWindowRect(new WindowInteropHelper(w).Handle, out var r); return r; }
                Assert.True(Rect(menu).Left >= Rect(list).Right && Rect(entry).Left >= Rect(menu).Right);
                foreach (var w in new Window[] { list, menu, entry }) Assert.True(list.Contains(Rect(w).Left + 5, Rect(w).Top + 5));
                Assert.False(list.Contains(Rect(entry).Right + 5, Rect(entry).Top + 5));

                Assert.Equal(past[1].Text, ((TextBlock)((DockPanel)entry.Content).Children.OfType<ScrollViewer>().Single().Content).Text);
                var choices = ((DockPanel)entry.Content).Children.OfType<StackPanel>().Single().Children.OfType<System.Windows.Controls.Button>().ToList();
                Click(choices[1]);
                Assert.Equal((past[1], "Copied"), (copied, choices[1].Content));
                Assert.True(entry.IsVisible);
                Click(choices[0]);
                Click(choices[2]);
                Assert.Equal((past[1], past[1]), (replaced, edited));
                // Another entry takes the place of this one.
                // Only a click does that: the pointer may pass over others on its way.
                Entries(menu).First().RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
                Pump(400);
                Assert.True(entry.IsVisible);
                Click(Entries(menu).First());
                Assert.False(entry.IsVisible);
                Assert.True(menu.IsVisible && menu.Flyout is { IsVisible: true });
                var last = menu.Flyout!;
                Click(((DockPanel)menu.Content).Children.OfType<System.Windows.Controls.Button>().Single());
                Assert.True(cleared);
                Assert.False(list.IsVisible || menu.IsVisible || last.IsVisible);

                var typed = new ActionListWindow([new(1, "One")], "example-model", keyboard: true, history: past);
                typed.ShowNear(FakeWork.Left + 20, FakeWork.Top + 20, 8);
                Click(typed.History);
                Click(Entries(typed.Flyout!).First());
                foreach (var w in new Window[] { typed, typed.Flyout!, typed.Flyout!.Flyout! }) Check(w, neverActivates: false);
                typed.Close();
            }
        }
        finally { app.ThemeMode = previousTheme; }

        static IEnumerable<System.Windows.Controls.Button> Entries(FlyoutWindow menu) =>
            ((StackPanel)((DockPanel)menu.Content).Children.OfType<ScrollViewer>().Single().Content).Children.OfType<System.Windows.Controls.Button>();
        (ActionListWindow, FlyoutWindow, FlyoutWindow) Open()
        {
            var list = List(past);
            list.ShowNear(FakeWork.Left + 20, FakeWork.Top + 20, 8);
            list.History.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Assert.True(WaitUntil(() => list.Flyout is not null, 3000));
            Click(Entries(list.Flyout!).ElementAt(1));
            Pump(30);
            return (list, list.Flyout!, list.Flyout!.Flyout!);
        }

        HistoryEntry? picked = null;
        var settings = new AppSettings();
        IReadOnlyList<HistoryEntry> entries = past;
        using var tray = new Tray(() => settings, () => null, () => entries);
        tray.HistoryPicked += e => picked = e;
        tray.ClearHistory += () => entries = [];
        System.Windows.Forms.ToolStripMenuItem Menu()
        {
            // Raises Opening without showing the menu.
            typeof(System.Windows.Forms.ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(tray.Menu, [new System.ComponentModel.CancelEventArgs()]);
            return tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(i => i.Text == "History");
        }
        var trayMenu = Menu();
        Assert.Equal("Fix spelling && grammar: Thanks for the report. I will look at it today.", trayMenu.DropDownItems[0].Text);
        trayMenu.DropDownItems[0].PerformClick();
        Assert.Same(past[0], picked);
        Assert.Equal(4, Menu().DropDownItems.Count);
        Menu().DropDownItems[3].PerformClick();
        Assert.False(Menu().Enabled);
        Assert.Empty(Menu().DropDownItems);
        settings.KeepHistory = false;
        Assert.False(Menu().Available);
    }));

    [Fact]
    public void Controller_remembers_results_until_history_is_off() => RunOnUi(() => WithFakeMonitor(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "settings.json"), tool = Path.Combine(folder.FullName, "tool.cmd");
            File.WriteAllText(tool, "@if \"%2\"==\"list\" (echo []& exit /b 0)\r\n@echo {\"status\":\"success\",\"output\":\"fixed text\"}\r\n");
            new AppSettings { Paused = true, Hotkey = "", AdvancedPasteCliPath = tool }.Save(path);
            using var controller = new Controller(path, Path.Combine(folder.FullName, "work"), allowScripts: true);
            void Run()
            {
                var window = new ResultWindow("Fix spelling");
                try
                {
                    var run = controller.RunAsync(window, AdvancedPasteCli.ActionArguments(1), new(0, "my text", false));
                    Assert.True(WaitUntil(() => run.IsCompleted, 8000));
                }
                finally { window.Close(); }
            }
            Run();
            var entry = Assert.Single(controller.Past);
            Assert.Equal(("Fix spelling", "fixed text"), (entry.Title, entry.Text));
            var app = Application.Current!;
            var previousTheme = app.ThemeMode;
            try
            {
                app.ThemeMode = ThemeMode.Light;
                var past = controller.ShowPast(entry);
                Pump(60);
                Save(past, "history-result");
            }
            finally { app.ThemeMode = previousTheme; }
            // A message must not close the window of a running action, which would stop it.
            var busy = new ResultWindow("Fix spelling");
            var going = controller.RunAsync(busy, AdvancedPasteCli.ActionArguments(1), new(0, "my text", false));
            var note = controller.Message("Nothing to work on", "Test", 0, 0);
            var second = controller.Message("Nothing to work on", "Test", 0, 0);
            Assert.True(!note.IsVisible && second.IsVisible);
            Assert.True(WaitUntil(() => going.IsCompleted, 8000));
            second.Close();
            busy.Close();
            Assert.Null(controller.SaveSettings(s => s.KeepHistory = false, Tray.StartsWithWindows, null));
            Assert.Empty(controller.Past);
            Run();
            Assert.Empty(controller.Past);
            // Nothing of it on disk.
            Assert.DoesNotContain(Directory.GetFiles(folder.FullName, "*", SearchOption.AllDirectories).Where(f => f != tool), f => File.ReadAllText(f).Contains("fixed text"));
        }
        finally { folder.Delete(true); }
    }));

    [Fact]
    public void SettingsForm_saves_only_what_was_changed_in_it() => RunOnUi(() =>
    {
        var saved = new AppSettings { ExcludedApps = ["cmd", "putty"] };
        bool? startup = true;
        using var form = new SettingsForm(saved, true, ["notepad"], IconLook.Default, FoundTool, (edit, start, _) => { edit(saved); startup = start; return null; })
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        var listed = 0;
        form.ToolChanged += () => listed++;
        try
        {
            form.Show();
            Pump(60);
            // A name in the box counts as a change, so OK saves it.
            form.NewApp.Text = "notepad";
            Assert.True(form.Apply.Enabled);
            // Meanwhile, the tray menu paused the app and blocked another one.
            saved.Paused = true;
            saved.ExcludedApps.Add("game");
            form.Blocked.Items.Remove("cmd");
            Assert.True(form.TrySave());
            Assert.True(saved.Paused);
            Assert.Null(startup);
            Assert.Equal(["putty", "game", "notepad"], saved.ExcludedApps);
            form.Startup.Checked = false;
            Assert.True(form.TrySave());
            Assert.False(startup);
            Assert.Equal(0, listed);
            form.CliPath.Text = Environment.ProcessPath!;
            Assert.True(form.TrySave());
            Assert.Equal(1, listed);
        }
        finally { form.Close(); }
    });

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void KeepTheLogOfTheUserClean() => Log.FilePath = Path.Combine(Path.GetTempPath(), $"HighlightActionsTests-{Environment.ProcessId}.log");

    [Fact]
    public void A_failed_action_says_why_and_is_logged() => RunOnUi(() => WithFakeMonitor(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "settings.json"), tool = Path.Combine(folder.FullName, "tool.cmd");
            File.WriteAllText(tool, "@if \"%2\"==\"list\" (echo []& exit /b 0)\r\n@echo {\"status\":\"error\",\"code\":\"transformation_error\",\"message\":\"The transformation could not be completed.\"} 1>&2\r\n@exit /b 1\r\n");
            new AppSettings { Paused = true, Hotkey = "", AdvancedPasteCliPath = tool }.Save(path);
            var logs = Directory.CreateDirectory(Path.Combine(folder.FullName, "logs", "1.0")).FullName;
            File.WriteAllText(Path.Combine(logs, "Log_today.log"), $"[{DateTime.Now.AddSeconds(5):HH:mm:ss.fffffff}] [Error] X.cs::Y::1\n    Failed\nSystem.AggregateException (-1): Retry failed\nInner exception: \nAzure.RequestFailedException (-2): Refused SECRET. (127.0.0.1:8081)\nStack trace: \n   at X\n");
            File.SetLastWriteTimeUtc(Path.Combine(logs, "Log_today.log"), DateTime.UtcNow.AddMinutes(1));
            using var controller = new Controller(path, Path.Combine(folder.FullName, "work"), allowScripts: true, toolLogs: Path.Combine(folder.FullName, "logs"));
            var window = new ResultWindow("Make it concise");
            window.ShowNear(FakeWork.Left + 20, FakeWork.Top + 20, 8);
            var run = controller.RunAsync(window, AdvancedPasteCli.PromptArguments("my prompt"), new(0, "my text", false));
            Assert.True(WaitUntil(() => run.IsCompleted, 8000));
            Assert.Contains("127.0.0.1:8081", window.Advice.Text);
            Assert.True(window.Details.IsVisible);
            Assert.Contains("SECRET", window.Details.Text);
            window.StartWorking();
            Assert.False(window.Details.IsVisible || window.Advice.IsVisible);
            window.Close();

            var app = Application.Current;
            var before = app.ThemeMode;
            foreach (var theme in new[] { ThemeMode.Light, ThemeMode.Dark })
                {
                    app.ThemeMode = theme;
                    var drawn = new ResultWindow("Make it concise");
                    drawn.ShowFailure(Failure.Explain("", "transformation_error", "Refused (127.0.0.1:8081)"), "Error code: transformation_error\nDefault model: example-model\nStarted: 6:01:55 AM, failed after 14 s\n\nPowerToys reported:\nNo connection could be made because the target machine actively refused it. (127.0.0.1:8081)");
                    Save(drawn, $"failure-{theme}");
                }
            app.ThemeMode = before;

            var log = File.ReadAllText(Log.FilePath);
            Assert.Contains("Could not connect to the AI model.", log);
            Assert.Contains("transformation_error", log);
            foreach (var secret in new[] { "SECRET", "my prompt", "my text" }) Assert.DoesNotContain(secret, log);
        }
        finally { folder.Delete(true); }
    }));

    [Fact]
    public void New_action_is_added_to_PowerToys_and_to_the_list() => RunOnUi(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        string file = Path.Combine(folder.FullName, "settings.json"), backup = Path.Combine(folder.FullName, "backup", "old.bak");
        const string before = """{"properties":{"custom-actions":{"value":[{"id":1,"name":"Summarize","prompt":"p"}]}},"name":"AdvancedPaste","version":"1.0"}""";
        File.WriteAllText(file, before);
        var open = true;
        var powerToys = new PowerToys(() => new AppSettings(), folder.FullName) { SettingsFile = file, Backup = backup, SettingsWindowIsOpen = () => open };
        var saved = new AppSettings();
        using var form = new SettingsForm(saved, false, [], IconLook.Default, FoundTool, (edit, _, _) => { edit(saved); return null; })
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        form.CreateAction = (n, p, d) => { try { return (powerToys.AddAction(n, p, d), null); } catch (InvalidOperationException e) { return (null, e.Message); } };
        try
        {
            form.Show();
            form.Tabs.SelectedIndex = 1;
            form.ShowActions([new(1, "Summarize"), new(5, "Explain")], null);
            // A change that is not saved yet, and must survive.
            form.Actions.SetItemChecked(0, false);
            Pump(60);
            Capture(form, "settings-new-action");
            Assert.True(form.Original.Bottom <= form.Original.Parent!.ClientSize.Height && form.Original.Parent.Bottom <= form.Original.Parent.Parent!.ClientSize.Height);

            string? problem = null;
            using var dialog = form.NewActionDialog();
            dialog.Quiet = true;
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new(-32000, -32000);
            dialog.ShowProblem = p => problem = p;
            dialog.Show();
            Pump(60);
            Capture(dialog, "new-action-empty");
            var asked = 0;
            var replace = false;
            dialog.ConfirmReplace = () => { asked++; return replace; };
            dialog.Example.SelectedItem = "Draft a reply";
            dialog.Example.SelectedItem = "Make a table";
            Assert.Equal(("Make a table", 0), (dialog.ActionName.Text, asked));
            Assert.True(dialog.Add.Enabled);
            Capture(dialog, "new-action-example");
            // Text that the user typed is not lost without a question.
            dialog.Prompt.Text = "mine";
            dialog.Example.SelectedItem = "Draft a reply";
            Assert.Equal(("mine", "Make a table", 1), (dialog.Prompt.Text, dialog.Example.Text, asked));
            replace = true;
            dialog.Example.SelectedIndex = 0;
            Assert.Equal(("", 2), (dialog.Prompt.Text + dialog.ActionName.Text, asked));
            dialog.ActionName.Text = "Make it concise";
            Assert.False(dialog.Add.Enabled);
            dialog.Prompt.Text = "Shorten the text by about a third.\r\nReturn only the rewritten text.";
            dialog.Description.Text = "Shortens wordy text";
            Assert.True(dialog.Add.Enabled);
            Capture(dialog, "new-action");

            // With PowerToys Settings open, nothing changes and the text stays in the dialog.
            dialog.Add.PerformClick();
            Assert.Contains("Close the PowerToys Settings window", problem);
            Assert.True(dialog.Visible);
            Assert.Equal(before, File.ReadAllText(file));

            open = false;
            dialog.Add.PerformClick();
            Assert.False(dialog.Visible);
            Assert.Contains("Make it concise", File.ReadAllText(file));
            Assert.Equal(before, File.ReadAllText(backup));
            Assert.Equal("Summarize,Explain,Make it concise", string.Join(",", form.Actions.Items.Cast<object>()));
            Assert.Equal("Explain,Make it concise", string.Join(",", form.Actions.CheckedItems.Cast<object>()));
            Assert.True(form.TrySave());
            Assert.Equal(["1"], saved.HiddenActions);
            Assert.Empty(saved.ActionOrder);

            // Turned off in PowerToys, it stays in the list so that it can be turned on again.
            form.ShowProblem = p => problem = p;
            form.TurnAction = (id, on) => { try { powerToys.TurnAction(id, on); return null; } catch (InvalidOperationException e) { return e.Message; } };
            form.Actions.SelectedIndex = 2;
            open = true;
            problem = null;
            form.Turn.PerformClick();
            Assert.Contains("Close the PowerToys Settings window", problem);
            Assert.Equal("Turn off &in PowerToys", form.Turn.Text);
            open = false;
            form.Turn.PerformClick();
            Capture(form, "settings-action-off");
            Assert.Equal("Turn on &in PowerToys", form.Turn.Text);
            Assert.Contains("\"isShown\":false", File.ReadAllText(file));
            Assert.False(form.Apply.Enabled);
            form.Actions.SetItemChecked(2, true);
            Assert.False(form.Actions.GetItemChecked(2));
            var (all, off) = powerToys.WithOff([]);
            Assert.Equal((2, true), (all.Count, off.Contains(2)));
            form.ShowActions(all, null, off);
            Assert.Equal("Summarize (off in PowerToys),Make it concise (off in PowerToys)", string.Join(",", form.Actions.Items.Cast<object>()));
            Assert.True(form.TrySave());
            Assert.Equal(["1"], saved.HiddenActions);
            form.Actions.SelectedIndex = 1;
            form.Turn.PerformClick();
            Assert.Equal("Make it concise", string.Join(",", form.Actions.CheckedItems.Cast<object>()));
        }
        finally { form.Close(); folder.Delete(true); }
    });

    [Fact]
    public void SettingsForm_reorders_actions() => RunOnUi(() =>
    {
        var saved = new AppSettings { HiddenActions = ["2"], ActionOrder = ["3", "1"] };
        using var form = new SettingsForm(saved, false, [], IconLook.Default, FoundTool, (edit, _, _) => { edit(saved); return null; })
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        try
        {
            form.Show();
            form.Tabs.SelectedIndex = 1;
            Pump(60);
            Assert.True(form.TrySave());
            Assert.Equal(["3", "1"], saved.ActionOrder);
            form.ShowActions([new(1, "Summarize"), new(2, "Fix spelling"), new(3, "Translate"), new(4, "Explain")], null);
            var list = form.Actions;
            string Names() => string.Join(",", list.Items.Cast<object>());
            string Checked() => string.Join(",", list.CheckedItems.Cast<object>());
            Assert.Equal("Translate,Summarize,Fix spelling,Explain", Names());
            Assert.False(form.Up.Enabled || form.Down.Enabled || form.Apply.Enabled);

            list.SelectedIndex = 2;
            form.Up.PerformClick();
            Assert.Equal(("Translate,Fix spelling,Summarize,Explain", 1), (Names(), list.SelectedIndex));
            Assert.True(form.Apply.Enabled);
            form.Up.PerformClick();
            Assert.False(form.Up.Enabled);
            // The hidden one stays hidden wherever it goes.
            Assert.Equal("Translate,Summarize,Explain", Checked());
            Assert.True(form.TrySave());
            Assert.Equal(["2", "3", "1", "4"], saved.ActionOrder);
            Assert.Equal(["2"], saved.HiddenActions);
            Capture(form, "settings-order");

            // Real mouse messages, sent to this window only.
            nint At(int row, int x) { var r = list.GetItemRectangle(row); return ((r.Top + r.Height / 2) << 16) | x; }
            Send(list.Handle, 0x201, 1, At(0, 60)); Send(list.Handle, 0x200, 1, At(1, 60)); Send(list.Handle, 0x200, 1, At(2, 60)); Send(list.Handle, 0x202, 0, At(2, 60));
            Assert.Equal(("Translate,Summarize,Fix spelling,Explain", "Translate,Summarize,Explain"), (Names(), Checked()));
            Send(list.Handle, 0x201, 1, At(1, 60)); Send(list.Handle, 0x202, 0, At(1, 60));
            Assert.Equal("Translate,Summarize,Explain", Checked());
            Send(list.Handle, 0x201, 1, At(1, 7)); Send(list.Handle, 0x202, 0, At(1, 7));
            Assert.Equal(("Translate,Summarize,Fix spelling,Explain", "Translate,Explain"), (Names(), Checked()));

            // A drag that starts below the last item moves nothing.
            var empty = (list.GetItemRectangle(3).Bottom + 20) << 16 | 60;
            Send(list.Handle, 0x201, 1, empty); Send(list.Handle, 0x200, 1, At(0, 60)); Send(list.Handle, 0x202, 0, At(0, 60));
            Assert.Equal("Translate,Summarize,Fix spelling,Explain", Names());
            // Above the list, a drag goes on one step at a time.
            Send(list.Handle, 0x201, 1, At(3, 60)); Send(list.Handle, 0x200, 1, -5 << 16 | 60); Send(list.Handle, 0x202, 0, At(2, 60));
            Assert.Equal("Translate,Summarize,Explain,Fix spelling", Names());
            var lost = 0;
            list.SelectedIndexChanged += (_, _) => { if (list.SelectedIndex < 0) lost++; };
            form.Down.PerformClick();
            Assert.Equal(("Translate,Summarize,Fix spelling,Explain", 0), (Names(), lost));

            form.Sort.PerformClick();
            Assert.Equal(("Explain,Fix spelling,Summarize,Translate", "Explain,Translate"), (Names(), Checked()));
            form.Original.PerformClick();
            Assert.Equal("Summarize,Fix spelling,Translate,Explain", Names());
            Assert.True(form.TrySave());
            Assert.Empty(saved.ActionOrder);
        }
        finally { form.Close(); }
    });

    [Fact]
    public void ActionListWindow_shows_only_what_was_chosen() => RunOnUi(() =>
    {
        ActionListWindow List(IReadOnlyList<PasteAction> actions, bool prompt, params PasteFormat[] formats) =>
            new(actions, "example-model", keyboard: false, prompt: prompt, formats: formats);
        int Bars(ActionListWindow w) => ((DockPanel)w.Content).Children.OfType<Border>().Count(b => b.Child is not null);
        int Models(ActionListWindow w) => ((DockPanel)w.Content).Children.OfType<DockPanel>().Count();
        ActionListWindow all = List([new(1, "One")], true, PasteFormat.Json), formats = List([], false, PasteFormat.Json, PasteFormat.Markdown), ai = List([new(1, "One"), new(2, "Two")], false);
        Assert.Equal((1, 1), (Bars(all), Models(all)));
        Assert.Equal((1, 0), (Bars(formats), Models(formats)));
        Assert.Equal((0, 1), (Bars(ai), Models(ai)));
        all.Close();
        var app = Application.Current!;
        var previousTheme = app.ThemeMode;
        try
        {
            app.ThemeMode = ThemeMode.Light;
            Save(formats, "list-formats-only");
            Save(ai, "list-ai-only");
        }
        finally { app.ThemeMode = previousTheme; }
    });

    [Fact]
    public void SettingsForm_rejects_non_exe_cli_path() => RunOnUi(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var script = Path.Combine(folder.FullName, "tool.cmd");
            File.WriteAllText(script, "@echo off\r\n");
            string? problem = null;
            using var form = new SettingsForm(new AppSettings(), false, [], IconLook.Default, null, (_, _, _) => null)
            { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000), ShowProblem = p => problem = p };
            form.CliPath.Text = script;
            Assert.Contains(".exe", form.ToolStatus.Text);
            Assert.False(form.TrySave());
            Assert.Contains(".exe", problem);
            form.CliPath.Text = "\"\"";
            Assert.Contains("Not found. Install or update PowerToys", form.ToolStatus.Text);
            Assert.True(form.TrySave());
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public void WrapPath_preserves_unc_prefix_and_notes_disable_mnemonics() => RunOnUi(() =>
    {
        const string unc = @"\\server\share\very\long\folder\name\PowerToys.AdvancedPaste.Cli.exe";
        using var font = System.Drawing.SystemFonts.MessageBoxFont ?? System.Windows.Forms.Control.DefaultFont;
        var wrapped = SettingsForm.WrapPath(unc, font, 120);
        Assert.StartsWith(@"\\server", wrapped);
        Assert.Contains("\n", wrapped);
        Assert.Equal(unc, wrapped.Replace("\n", ""));

        using var page = SettingsForm.AboutPage(null, "https://example.com/a&b", null, () => { }, () => { });
        var notes = page.Controls[0].Controls.OfType<System.Windows.Forms.Label>().Where(l => l is not LinkLabel && l.Text.Contains("example.com")).ToList();
        Assert.All(notes, n => Assert.False(n.UseMnemonic));
    });

    [Fact]
    public void HotkeyTextBox_passes_tab_shortcuts_through() => RunOnUi(() =>
    {
        using var box = new HotkeyTextBox();
        var method = typeof(HotkeyTextBox).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var keyData in new[] { Keys.Tab, Keys.Shift | Keys.Tab, Keys.Control | Keys.Tab, Keys.Control | Keys.Shift | Keys.Tab })
        {
            var msg = new System.Windows.Forms.Message();
            object?[] args = [msg, keyData];
            var handled = (bool)method.Invoke(box, args)!;
            Assert.False(handled);
            Assert.Equal("", box.Text);
        }
    });

    [Fact]
    public void WelcomeForm_updates_status_and_handles_close() => RunOnUi(() =>
    {
        var answer = new SetupStatus(false, null, null);
        using var form = new WelcomeForm("Ctrl+Alt+Space", false, () => Task.FromResult(answer))
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        string? openedPage = null;
        var openedPowerToys = 0;
        form.OpenPageRequested += url => openedPage = url;
        form.OpenPowerToysRequested += () => openedPowerToys++;
        form.Show();
        Assert.True(WaitUntil(() => form.Tool.Text.Contains("not found")));
        Capture(form, "welcome-missing");
        Assert.True(form.Resolve.Visible && form.Again.Visible && !form.Model.Visible);
        Assert.Contains("Set up &PowerToys", form.Resolve.Text);
        form.Resolve.PerformClick();
        Assert.NotNull(openedPage);
        Assert.Contains("powertoys/install", openedPage);
        Assert.Equal(0, openedPowerToys);

        answer = new(true, null, null);
        _ = form.CheckAsync();
        Assert.True(WaitUntil(() => form.Model.Text.Contains("No AI model")));
        Capture(form, "welcome-no-model");
        Assert.True(form.Resolve.Parent!.Top > form.Model.Top);
        Assert.True(form.Resolve.Visible && form.Again.Visible && form.Model.Visible);
        Assert.Contains("Resolve in PowerToys", form.Resolve.Text);
        openedPage = null;
        form.Resolve.PerformClick();
        Assert.Equal(1, openedPowerToys);
        Assert.Null(openedPage);

        answer = new(true, "example-model", null);
        _ = form.CheckAsync();
        Assert.True(WaitUntil(() => form.Model.Text.Contains("example-model")));
        Capture(form, "welcome");
        Assert.Contains("PowerToys Advanced Paste found", form.Tool.Text);
        Assert.False(form.Resolve.Visible || form.Again.Visible);

        bool? startup = null;
        form.StartupChosen += on => startup = on;
        form.Startup.Checked = true;
        form.AcceptButton!.PerformClick();
        Assert.True(startup);
        Assert.True(form.IsDisposed);
    });

    [Fact]
    public void WelcomeForm_ignores_stale_check_results() => RunOnUi(() =>
    {
        var first = new TaskCompletionSource<SetupStatus>();
        var second = new TaskCompletionSource<SetupStatus>();
        var call = 0;
        using var form = new WelcomeForm("Ctrl+Alt+Space", false, () => Interlocked.Increment(ref call) == 1 ? first.Task : second.Task)
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        var task1 = form.CheckAsync();
        var task2 = form.CheckAsync();
        second.SetResult(new(true, "newer-model", null));
        Assert.True(WaitUntil(() => task2.IsCompleted));
        Assert.Contains("newer-model", form.Model.Text);
        first.SetResult(new(false, null, "stale-error"));
        Assert.True(WaitUntil(() => task1.IsCompleted));
        Assert.Contains("newer-model", form.Model.Text);
        Assert.DoesNotContain("stale-error", form.Model.Text);
    });

    [Fact]
    public void ColorPicker_handles_editing_and_tiny_sizes() => RunOnUi(() =>
    {
        using var form = new ColorForm(new(0x8B, 0x5C, 0xF6), "Sparkle")
        { Quiet = true, StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
        try
        {
            form.Show();
            Assert.True(WaitUntil(() => form.IsHandleCreated));
            Pump(30);
            Capture(form, "color");
            Assert.Equal("#8B5CF6", form.Hex.Text);
            form.Hex.Text = "#00FF00";
            Assert.Equal((new Rgb(0, 255, 0), 120.0), (form.Value, form.Hue.Hue));
            form.Hex.Text = "#00F";
            Assert.False(form.Ok.Enabled);
            // Grey has no hue, and must not move the bar.
            form.Hex.Text = "#808080";
            Assert.True(form.Ok.Enabled);
            Assert.Equal(120.0, form.Hue.Hue);
        }
        finally { form.Close(); }

        using var hue = new HueArea { Size = new(0, 0) };
        using var tinyHue = new HueArea { Size = new(4, 3) };
        using var tinyWideHue = new HueArea { Size = new(16, 4) };
        using var shade = new ShadeArea { Size = new(1, 1) };
        using var bmp = new System.Drawing.Bitmap(16, 4);
        using var graphics = System.Drawing.Graphics.FromImage(bmp);
        var paint = typeof(System.Windows.Forms.Control).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var mouseDown = typeof(System.Windows.Forms.Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
        paint.Invoke(hue, [new PaintEventArgs(graphics, new(0, 0, 4, 4))]);
        paint.Invoke(tinyHue, [new PaintEventArgs(graphics, new(0, 0, 4, 3))]);
        paint.Invoke(tinyWideHue, [new PaintEventArgs(graphics, new(0, 0, 16, 4))]);
        paint.Invoke(shade, [new PaintEventArgs(graphics, new(0, 0, 4, 4))]);
        mouseDown.Invoke(shade, [new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0)]);
        Assert.False(double.IsNaN(shade.Saturation));
        Assert.False(double.IsNaN(shade.Value));

        var face = (System.Windows.Shapes.Path)IconPicture.Face(new("Bolt", null, new(1, 2, 3)));
        Assert.Equal(Color.FromRgb(1, 2, 3), ((SolidColorBrush)face.Fill).Color);
        Assert.Null(IconPicture.Look("C:\\x\\settings.json", new() { IconColor = "nonsense" }).Color);
        Assert.Equal("https://example.com/", AppInfo.WebAddress("https://example.com"));
        Assert.Null(AppInfo.WebAddress("file:///C:/x.exe"));

        // This build may have no project page, so draw the tab with one as well.
        using var page = SettingsForm.AboutPage("https://example.com/", "https://example.com/project", null, () => { }, () => { });
        Assert.Equal(["Website", "Project page"], page.Controls[0].Controls.OfType<LinkLabel>().Take(2).Select(l => l.Text));
        Assert.Equal("https://highlightactions.blame-dns.dev/", AppInfo.WebsiteUrl);
        Assert.Equal(Program.ExitEventName(@"C:\App"), Program.ExitEventName(@"c:\app\"));
        Assert.NotEqual(Program.ExitEventName(@"C:\App"), Program.ExitEventName(@"C:\App2"));
    });

    [Fact]
    public void Tray_escapes_ampersand_captures_app_and_disposes_menu() => RunOnUi(() =>
    {
        var current = "Foo&Bar";
        string? toggled = null;
        var tray = new Tray(() => new AppSettings(), () => current);
        ContextMenuStrip menu;
        try
        {
            tray.ToggleApp += app => toggled = app;
            menu = tray.Menu;
            var onOpening = typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!;
            onOpening.Invoke(menu, [new CancelEventArgs()]);
            var appItem = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text?.StartsWith("Allow in ") == true);
            Assert.Equal("Allow in Foo&&Bar", appItem.Text);
            current = "SomethingElse";
            appItem.PerformClick();
            Assert.Equal("Foo&Bar", toggled);
        }
        finally { tray.Dispose(); }
        Assert.True(tray.Menu.IsDisposed);
    });

    [Fact]
    public void ActionListWindow_sets_item_tooltips() => RunOnUi(() =>
    {
        var longName = "A very long action name that gets truncated in the popup list";
        var list = new ActionListWindow([new(1, longName)], "example", keyboard: false);
        try
        {
            var scroll = ((DockPanel)list.Content).Children.OfType<ScrollViewer>().Single();
            var stack = (StackPanel)scroll.Content;
            var button = stack.Children.OfType<System.Windows.Controls.Button>().Single();
            Assert.Equal(longName, button.ToolTip);
        }
        finally { list.Close(); }
    });

    [Fact]
    public void ActionListWindow_offers_formats_even_without_a_model() => RunOnUi(() =>
    {
        foreach (var ai in new[] { true, false })
        {
            var list = new ActionListWindow([new(1, "Mine")], "footer", keyboard: false, ai);
            try
            {
                var picked = new List<PasteFormat>();
                list.FormatPicked += picked.Add;
                var panel = (DockPanel)list.Content;
                var bar = (StackPanel)panel.Children.OfType<Border>().First().Child;
                var buttons = bar.Children.OfType<Grid>().Single().Children.OfType<System.Windows.Controls.Button>().ToList();
                foreach (var button in buttons) button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Equal(PasteFormats.All, picked);
                Assert.Equal(["JSON", "Markdown", ".txt", ".html"], buttons.Select(b => b.Content));
                // Screen readers get the whole name.
                Assert.Equal(PasteFormats.All.Select(PasteFormats.Name), buttons.Select(System.Windows.Automation.AutomationProperties.GetName));
                var heading = bar.Children.OfType<DockPanel>().Single();
                Assert.Equal("Paste as", heading.Children.OfType<TextBlock>().Single().Text);
                Assert.Equal("Non-AI", heading.Children.OfType<Grid>().Single().Children.OfType<DockPanel>().Single().Children.OfType<TextBlock>().Single().Text);
                Assert.Equal(ai ? Visibility.Visible : Visibility.Collapsed, panel.Children.OfType<System.Windows.Controls.Button>().Single().Visibility);
                Assert.Equal(ai ? 1 : 0, ((StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content).Children.Count);
            }
            finally { list.Close(); }
        }
    });

    [Fact]
    public void Saved_file_is_private_replaced_and_deleted()
    {
        var work = Path.Combine(Path.GetTempPath(), "HighlightActionsTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var powerToys = new PowerToys(() => new AppSettings(), work);
            var first = powerToys.SaveFile(".txt", "café");
            Assert.Equal("café", File.ReadAllText(first));
            CheckPrivate(new DirectoryInfo(work));
            var second = powerToys.SaveFile(".html", "<p>");
            Assert.False(File.Exists(first));
            Assert.True(File.Exists(second));
            powerToys.DeleteSavedFile();
            Assert.False(File.Exists(second));
        }
        finally { AdvancedPasteCli.TryDelete(work); }
    }

    [Fact]
    public void File_list_has_the_layout_windows_expects()
    {
        var data = ClipboardStore.FileList(@"C:\a é.txt");
        Assert.Equal(20, BitConverter.ToInt32(data, 0));
        Assert.Equal(1, BitConverter.ToInt32(data, 16));
        Assert.Equal("C:\\a é.txt\0\0", System.Text.Encoding.Unicode.GetString(data, 20, data.Length - 20));
    }

    [Fact]
    public void Floating_windows_show_off_screen_without_stealing_focus() => RunOnUi(() => WithFakeMonitor(() =>
    {
        var before = Native.GetForegroundWindow();
        IconWindow? icon = null;
        ActionListWindow? list = null, keyboardList = null;
        ResultWindow? result = null, prompt = null;
        try
        {
            icon = new IconWindow();
            icon.Offer(-31900, -31900, 300);
            Check(icon, neverActivates: true);
            Assert.True(icon.Contains(-31885, -31885));
            // No wider than the badge and its shadow, with the badge where the pointer is.
            Native.GetWindowRect(new WindowInteropHelper(icon).Handle, out var box);
            Assert.Equal((52, 52), (box.Right - box.Left, box.Bottom - box.Top));
            var badge = (FrameworkElement)((Grid)icon.Content).Children[2];
            Assert.Equal(new Point(12, 12), badge.TranslatePoint(new(0, 0), icon));
            Assert.False(icon.Contains(-31840, -31885));
            Assert.True(WaitUntil(() => icon.Opacity >= 0.5, 1000));
            Assert.True(WaitUntil(() => !icon.IsVisible, 2000));
            icon.Offer(-31900, -31900, 300);
            Assert.True(icon.IsVisible);
            icon.Dismiss();
            Assert.False(icon.IsVisible);

            list = new ActionListWindow([new(1, "One")], "example", keyboard: false);
            list.ShowNear(-31900, -31900, 8);
            Check(list, neverActivates: true);

            // The hotkey version. TakeFocus is not called here, because it would take focus from the user.
            keyboardList = new ActionListWindow([new(1, "One")], "example", keyboard: true);
            keyboardList.ShowNear(-31900, -31900, 8);
            Check(keyboardList, neverActivates: false);
            Pump(30);
            keyboardList.Close();
            keyboardList = null;

            result = new ResultWindow("One");
            result.ShowNear(-31900, -31900, 8);
            Check(result, neverActivates: false);
            result.ShowResult("done");
            Pump(30);
            // The user may switch windows during the test, so only fail when focus came to this process.
            Assert.True(Native.GetForegroundWindow() == before || Native.ProcessId(Native.GetForegroundWindow()) != Environment.ProcessId);

            prompt = new ResultWindow("Custom prompt", "");
            var runs = new List<string>();
            prompt.RunRequested += p => { runs.Add(p); prompt.StartWorking(); };
            prompt.ShowNear(-31900, -31900, 8);
            prompt.RequestRun();
            Assert.Empty(runs);
            prompt.Prompt.Text = " Shorten this ";
            prompt.RequestRun();
            prompt.RequestRun();
            Assert.Equal(["Shorten this"], runs);
            prompt.ShowResult("short");
            prompt.RequestRun();
            Assert.Equal(2, runs.Count);
        }
        finally
        {
            prompt?.Close();
            result?.Close();
            keyboardList?.Close();
            list?.Close();
            icon?.Close();
        }
    }));

    [Fact]
    public void IconWindow_reoffer_during_fade_out_stays_visible() => RunOnUi(() => WithFakeMonitor(() =>
    {
        var icon = new IconWindow();
        try
        {
            icon.Offer(-31900, -31900, 80);
            // Wait until the fade-out begins (opacity drops below resting opacity).
            if (SystemParameters.ClientAreaAnimation)
            {
                Assert.True(WaitUntil(() => !icon.IsVisible || icon.Opacity < 0.99, 1000));
            }
            icon.Offer(-31900, -31900, 800);
            Assert.True(icon.IsVisible);
            Pump(400);
            Assert.True(icon.IsVisible);
            icon.Dismiss();
            Assert.False(icon.IsVisible);
        }
        finally { icon.Close(); }
    }));

    [Fact]
    public void ResultWindow_reclamps_when_content_expands() => RunOnUi(() => WithFakeMonitor(() =>
    {
        var result = new ResultWindow("Summarize");
        try
        {
            // Place near the bottom edge of FakeWork (-31000).
            result.ShowNear(-31500, FakeWork.Bottom - 20, 8);
            var handle = new WindowInteropHelper(result).Handle;
            var longText = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"Line {i}: some result text that makes the box tall."));
            result.ShowResult(longText);
            Assert.True(Native.GetWindowRect(handle, out var afterResult));
            Assert.True(afterResult.Bottom <= FakeWork.Bottom, $"Bottom {afterResult.Bottom} exceeded work area {FakeWork.Bottom}");
            Assert.True(afterResult.Top >= FakeWork.Top);
        }
        finally { result.Close(); }

        var message = new ResultWindow("Summarize");
        try
        {
            message.ShowNear(-31500, FakeWork.Bottom - 20, 8);
            var handle = new WindowInteropHelper(message).Handle;
            message.ShowMessage(string.Join(" ", Enumerable.Repeat("Long message content.", 40)));
            Assert.True(Native.GetWindowRect(handle, out var afterMessage));
            Assert.True(afterMessage.Bottom <= FakeWork.Bottom, $"Bottom {afterMessage.Bottom} exceeded work area {FakeWork.Bottom}");
            Assert.True(afterMessage.Top >= FakeWork.Top);
        }
        finally { message.Close(); }

        var prompt = new ResultWindow("Custom prompt", "");
        try
        {
            prompt.ShowNear(-31500, FakeWork.Bottom - 20, 8);
            var handle = new WindowInteropHelper(prompt).Handle;
            prompt.Prompt.Text = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"Prompt line {i}"));
            prompt.UpdateLayout();
            Pump(30);
            Assert.True(Native.GetWindowRect(handle, out var afterPrompt));
            Assert.True(afterPrompt.Bottom <= FakeWork.Bottom, $"Bottom {afterPrompt.Bottom} exceeded work area {FakeWork.Bottom}");
            Assert.True(afterPrompt.Top >= FakeWork.Top);
        }
        finally { prompt.Close(); }
    }));

    /// <summary>Paused and without a hotkey, so it cannot react to what the user is doing.</summary>
    [Fact]
    public void Controller_manages_welcome_and_icon_settings() => RunOnUi(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            new AppSettings { Paused = true, Hotkey = "" }.Save(path);
            using var controller = new Controller(path, Path.Combine(folder.FullName, "work"));
            var welcome = controller.OpenWelcome();
            Assert.Same(welcome, controller.OpenWelcome());
            try
            {
                (welcome.Quiet, welcome.StartPosition, welcome.Location) = (true, FormStartPosition.Manual, new(-32000, -32000));
                welcome.Show();
                Assert.True(WaitUntil(() => !welcome.Tool.Text.Contains("Checking"), 5000));
            }
            finally { welcome.Close(); }
            Assert.NotSame(welcome, controller.OpenWelcome());
            Assert.Null(controller.SaveSettings(s => s.IconVisibleMs = 3000, Tray.StartsWithWindows, new(IconPicture.PictureStyle, TestPicture())));
            Assert.Equal((3000, IconPicture.FileName), (AppSettings.Load(path).IconVisibleMs, AppSettings.Load(path).IconImage));
            Assert.NotNull(IconPicture.TryLoad(path, IconPicture.FileName));
            Assert.Null(controller.SaveSettings(_ => { }, Tray.StartsWithWindows, null));
            Assert.Equal(IconPicture.FileName, AppSettings.Load(path).IconImage);
            Assert.Equal(IconPicture.PictureStyle, IconPicture.Look(path, AppSettings.Load(path)).Style);
            Assert.Null(controller.SaveSettings(_ => { }, Tray.StartsWithWindows, new("Bolt", null)));
            Assert.Equal(("Bolt", IconPicture.FileName), (AppSettings.Load(path).IconStyle, AppSettings.Load(path).IconImage));
            Assert.Equal("Bolt", IconPicture.Look(path, AppSettings.Load(path)).Style);
            // Settings from before there was a choice of icons.
            Assert.Equal(IconPicture.PictureStyle, IconPicture.Look(path, new() { IconImage = IconPicture.FileName }).Style);
            Assert.Equal("Sparkle", IconPicture.Look(path, new() { IconStyle = "Picture", IconImage = "missing.png" }).Style);
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public void Controller_shows_welcome_on_reinstall_flag() => RunOnUi(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            new AppSettings { Paused = true, Hotkey = "" }.Save(path);

            using (var normal = new Controller(path, Path.Combine(folder.FullName, "work1"), showWelcome: false))
                Assert.False(normal.OpenWelcome().Visible);

            using var reinstall = new Controller(path, Path.Combine(folder.FullName, "work2"), showWelcome: true);
            var welcome = reinstall.OpenWelcome();
            try
            {
                Assert.True(welcome.Visible);
                Assert.True(WaitUntil(() => !welcome.Tool.Text.Contains("Checking"), 5000));
            }
            finally { welcome.Close(); }
        }
        finally { folder.Delete(true); }
    });

    /// <summary>Uses a stand-in for the PowerToys tool that takes a few seconds and then leaves a mark.</summary>
    [Fact]
    public void Controller_exit_stops_running_tool() => RunOnUi(() =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "settings.json"), work = Path.Combine(folder.FullName, "work");
            string tool = Path.Combine(folder.FullName, "tool.cmd"), late = Path.Combine(folder.FullName, "late.txt");
            File.WriteAllText(tool, "@if \"%2\"==\"list\" (echo []& exit /b 0)\r\n@ping -n 5 127.0.0.1 >nul\r\n@echo x>\"%~dp0late.txt\"\r\n");
            new AppSettings { Paused = true, Hotkey = "", AdvancedPasteCliPath = tool }.Save(path);
            var controller = new Controller(path, work, allowScripts: true);
            var window = new ResultWindow("One");
            try
            {
                _ = controller.RunAsync(window, AdvancedPasteCli.ActionArguments(1), new(0, "my text", false));
                Assert.True(WaitUntil(() => Directory.Exists(work) && Directory.GetDirectories(work).Length == 1, 5000));
                var running = Assert.Single(Directory.GetDirectories(work));
                Assert.Equal("my text", File.ReadAllText(Path.Combine(running, "in.txt")));
                CheckPrivate(new DirectoryInfo(work));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                controller.Dispose();
                Assert.Empty(Directory.GetDirectories(work));
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Exit took {clock.Elapsed}");
                Pump(5000);
                Assert.False(File.Exists(late));
            }
            finally
            {
                controller.Dispose();
                window.Close();
            }
        }
        finally { folder.Delete(true); }
    });

    /// <summary>A folder someone else prepared with loose permissions is locked down before use.</summary>
    [Fact]
    public void Existing_work_folder_is_locked_down()
    {
        var parent = Directory.CreateTempSubdirectory();
        try
        {
            var work = parent.CreateSubdirectory("work");
            Assert.False(work.GetAccessControl().AreAccessRulesProtected);
            PrivateFolder.Prepare(work.FullName);
            CheckPrivate(work);
        }
        finally { parent.Delete(true); }
    }

    private static void Check(Window window, bool neverActivates)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var style = (long)Native.GetWindowLongPtr(handle, -20);
        Assert.True((style & 0x80) != 0);
        Assert.Equal(neverActivates, (style & 0x08000000) != 0);
        Assert.True(Native.GetWindowRect(handle, out var r) && r.Right < -29000 && r.Right > r.Left);
    }

    private static void CheckPrivate(DirectoryInfo folder)
    {
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        var security = folder.GetAccessControl();
        var rules = security.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(new[] { user, "S-1-5-18", "S-1-5-32-544" }.Order(), rules.Select(r => r.IdentityReference.Value).Order());
    }

    private static BitmapSource TestPicture()
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.DrawEllipse(Brushes.OrangeRed, null, new Point(150, 150), 140, 140);
            d.DrawRectangle(Brushes.SeaGreen, null, new Rect(320, 20, 260, 260));
        }
        var bitmap = new RenderTargetBitmap(600, 300, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static void Capture(Form form, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "render");
        Directory.CreateDirectory(folder);
        using var bitmap = new System.Drawing.Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new(0, 0, form.Width, form.Height));
        bitmap.Save(Path.Combine(folder, name + ".png"));
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds >= timeoutMs) return false;
            Pump(20);
        }
        return true;
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Save(Window window, string name, double width = double.PositiveInfinity, double scale = 1.5)
    {
        var content = (FrameworkElement)window.Content;
        var background = window.Background;
        window.Content = null;
        var host = new Border { Background = background, Child = content, Resources = window.Resources };
        System.Windows.Documents.TextElement.SetForeground(host, (Brush)Application.Current.FindResource("TextFillColorPrimaryBrush"));
        host.Measure(new Size(width, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        Assert.True(host.ActualWidth > 20 && host.ActualHeight > 20);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var folder = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "render");
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(file);
        window.Close();
    }
}
