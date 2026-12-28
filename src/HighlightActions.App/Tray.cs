using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HighlightActions.App;

internal sealed class Tray : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "HighlightActions";
    private readonly NotifyIcon _icon = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly Icon _on = AppIcon.Load(true, SystemInformation.SmallIconSize), _off = AppIcon.Load(false, SystemInformation.SmallIconSize);
    private string? _menuApp;
    internal ContextMenuStrip Menu => _menu;

    public event Action? TogglePause, OpenSettings, Exit;
    public event Action<string>? ToggleApp;
    public event Action<HistoryEntry>? HistoryPicked;
    public event Action? ClearHistory;

    public Tray(Func<AppSettings> settings, Func<string?> lastApp, Func<IReadOnlyList<HistoryEntry>>? history = null)
    {
        var past = new ToolStripMenuItem("History");
        var pause = new ToolStripMenuItem("Show icon when I highlight text", null, (_, _) => TogglePause?.Invoke());
        var app = new ToolStripMenuItem("", null, (_, _) => { if (_menuApp is { } a) ToggleApp?.Invoke(a); });
        var startup = new ToolStripMenuItem("Start with Windows", null, (_, _) =>
        {
            try { StartsWithWindows = !StartsWithWindows; }
            catch (Exception e) { Log.Error("Start with Windows", e); Notify($"Could not update startup setting: {e.Message}"); }
        });
        _menu.Items.AddRange([pause, app, new ToolStripSeparator(), past, startup,
            new ToolStripMenuItem("Settings…", null, (_, _) => OpenSettings?.Invoke()),
            new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => Exit?.Invoke())]);
        _menu.Opening += (_, _) =>
        {
            _menuApp = lastApp();
            past.Visible = history is not null && settings().KeepHistory;
            FillHistory(past, history?.Invoke() ?? []);
            pause.Checked = !settings().Paused;
            startup.Checked = StartsWithWindows;
            app.Visible = _menuApp is not null;
            app.Text = _menuApp is null ? "" : $"Allow in {_menuApp.Replace("&", "&&")}";
            app.Checked = _menuApp is { } a && !settings().IsExcluded(a);
        };
        _icon.ContextMenuStrip = _menu;
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) TogglePause?.Invoke(); };
        Update(settings().Paused);
        _icon.Visible = true;
    }

    private void FillHistory(ToolStripMenuItem menu, IReadOnlyList<HistoryEntry> entries)
    {
        foreach (var old in menu.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        menu.Enabled = entries.Count > 0;
        if (entries.Count == 0) return;
        foreach (var entry in entries)
            menu.DropDownItems.Add(new ToolStripMenuItem($"{entry.Title}: {entry.Preview(50)}".Replace("&", "&&"), null, (_, _) => HistoryPicked?.Invoke(entry))
            { ShortcutKeyDisplayString = entry.When.ToString("t") });
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("Clear history", null, (_, _) => ClearHistory?.Invoke()));
    }

    public void Update(bool paused)
    {
        _icon.Icon = paused ? _off : _on;
        _icon.Text = paused ? "Highlight Actions: paused (click to resume)" : "Highlight Actions: on (click to pause)";
    }

    public void Notify(string message) => _icon.ShowBalloonTip(5000, "Highlight Actions", message, ToolTipIcon.Info);

    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>False when the entry starts another copy of the app, so that turning it on here replaces that entry.</summary>
    internal static bool StartsWithWindows
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return string.Equals(key?.GetValue(RunName) as string, Command, StringComparison.OrdinalIgnoreCase); }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, Command);
            else key.DeleteValue(RunName, false);
        }
    }

    public void Dispose() { _icon.Visible = false; _icon.ContextMenuStrip = null; _icon.Dispose(); _menu.Dispose(); _on.Dispose(); _off.Dispose(); }
}
