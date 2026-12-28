using System.Drawing;
using System.Windows.Forms;
using static HighlightActions.App.SettingsForm;

namespace HighlightActions.App;

/// <param name="Model">The default model, or null when none is set up.</param>
/// <param name="Problem">What stopped the check, or null.</param>
internal sealed record SetupStatus(bool ToolFound, string? Model, string? Problem);

/// <summary>Shown the first time the app runs, and from the About tab. Says how to use it and what is still missing.</summary>
internal sealed class WelcomeForm : Form
{
    private const string InstallPage = "https://learn.microsoft.com/windows/powertoys/install";
    private const int Wide = 400;

    private readonly Func<Task<SetupStatus>> _check;
    private readonly Font? _ownedFont = SystemFonts.MessageBoxFont;
    private readonly Font _titleFont;
    private int _checkVersion;
    private bool _toolFound;
    internal readonly Label Tool = Line(), Model = Line();
    internal readonly Button Resolve;
    internal readonly LinkLabel Again;
    private readonly FlowLayoutPanel _actions;
    internal readonly CheckBox Startup = new() { Text = "Start with &Windows", AutoSize = true, Margin = new(3, 14, 0, 0) };
    private readonly Button _done = Push("Got it"), _settings = Push("&Settings…");
    internal bool Quiet { get; set; }
    protected override bool ShowWithoutActivation => Quiet;

    public event Action? SettingsRequested;
    public event Action<bool>? StartupChosen;
    public event Action<string>? OpenPageRequested;
    public event Action? OpenPowerToysRequested;

    public WelcomeForm(string hotkey, bool startWithWindows, Func<Task<SetupStatus>> check)
    {
        _check = check;
        SuspendLayout();
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _ownedFont ?? DefaultFont;
        Text = $"Welcome to {AppInfo.Name}";
        Icon = AppIcon.Load(true, SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        Resolve = Push("Set up &PowerToys");
        Resolve.AutoSize = true;
        Resolve.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Resolve.Margin = new(0, 0, 12, 0);
        Resolve.Click += (_, _) =>
        {
            if (_toolFound) OpenPowerToysRequested?.Invoke();
            else OpenPageRequested?.Invoke(InstallPage);
        };
        Again = Link("Check again", () => _ = CheckAsync());
        Again.Anchor = AnchorStyles.Left;
        Again.Margin = new(0);
        _actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(18, 8, 0, 0) };
        _actions.Controls.AddRange([Resolve, Again]);
        Startup.Checked = startWithWindows;

        var title = Words($"{AppInfo.Name} is running", 0);
        using (var family = Font.FontFamily) _titleFont = new(family, 14);
        title.Font = _titleFont;
        var use = hotkey.Length > 0 ? $"Highlight some text and click the small icon that appears, or press {hotkey}." : "Highlight some text and click the small icon that appears.";
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new(0, 14, 0, 0) };
        _settings.Margin = new(0, 0, 8, 0);
        buttons.Controls.AddRange([_settings, _done]);
        var root = Stack([title, Words(use, 8), Words("The app stays in the notification area, next to the clock. Right-click it there to pause it or change settings.", 8),
            Words("Your text is sent to the AI model you set up in PowerToys Advanced Paste, which may be an online service.", 8),
            Tool, Model, _actions, Startup, buttons]);
        root.Dock = DockStyle.None;
        root.Padding = new(16, 14, 16, 14);
        Controls.Add(root);
        AcceptButton = _done;

        _done.Click += (_, _) => { StartupChosen?.Invoke(Startup.Checked); Close(); };
        _settings.Click += (_, _) => { StartupChosen?.Invoke(Startup.Checked); Close(); SettingsRequested?.Invoke(); };
        ShowStatus(null);
        ResumeLayout(true);
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); _ = CheckAsync(); }

    protected override bool ProcessDialogKey(Keys key)
    {
        if (key != Keys.Escape) return base.ProcessDialogKey(key);
        Close();
        return true;
    }

    internal async Task CheckAsync()
    {
        var run = ++_checkVersion;
        ShowStatus(null);
        SetupStatus status;
        try { status = await _check(); }
        catch (Exception e)
        {
            Log.Error("Check PowerToys setup", e);
            status = new(false, null, "Could not check PowerToys Advanced Paste.");
        }
        if (run == _checkVersion && !IsDisposed && !Disposing) ShowStatus(status);
    }

    private void ShowStatus(SetupStatus? status)
    {
        SuspendLayout();
        if (status is null) { Set(Tool, "Checking PowerToys Advanced Paste…", null); Model.Visible = _actions.Visible = Resolve.Visible = Again.Visible = false; }
        else
        {
            _toolFound = status.ToolFound;
            var needsHelp = !status.ToolFound || status.Model is null || status.Problem is not null;
            Set(Tool, status.ToolFound ? "PowerToys Advanced Paste found" : "PowerToys Advanced Paste was not found. Install or update PowerToys.", status.ToolFound);
            Set(Model, status.Problem ?? (status.Model is { } name ? $"AI model: {name}" : "No AI model is set up. Add one in PowerToys Settings > Advanced Paste."), status.Problem is null && status.Model is not null);
            Model.Visible = status.ToolFound;
            Resolve.Text = status.ToolFound ? "&Resolve in PowerToys" : "Set up &PowerToys";
            Resolve.Visible = Again.Visible = _actions.Visible = needsHelp;
        }
        ResumeLayout(true);
    }

    private static void Set(Label label, string text, bool? good)
    {
        label.Text = good switch { true => "✓  ", false => "✕  ", null => "" } + text;
        label.ForeColor = SystemInformation.HighContrast || good is null ? SystemColors.ControlText : good.Value ? Color.FromArgb(0x0F, 0x7B, 0x0F) : Color.FromArgb(0xB4, 0x23, 0x18);
    }

    private static Label Line() => Words("", 10);
    private static Label Words(string text, int above) => new() { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new(Wide, 0), Margin = new(0, above, 0, 0) };

    protected override void Dispose(bool disposing)
    {
        if (disposing) Icon?.Dispose();
        base.Dispose(disposing);
        if (disposing) { _titleFont.Dispose(); _ownedFont?.Dispose(); }
    }
}
