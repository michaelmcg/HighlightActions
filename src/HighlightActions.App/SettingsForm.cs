using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace HighlightActions.App;

/// <summary>Applies an edit and returns a problem to show, or null when all is well.</summary>
/// <param name="startWithWindows">Null when the user did not change it.</param>
internal delegate string? SaveHandler(Action<AppSettings> edit, bool? startWithWindows, IconChange? icon);

/// <summary>A classic tabbed settings dialog made of standard Windows controls.</summary>
internal sealed class SettingsForm : Form
{
    private const int TextWidth = 410;

    private readonly SaveHandler _save;
    private readonly string? _foundTool;
    private readonly Font? _ownedFont = SystemFonts.MessageBoxFont;
    private readonly ToolTip _tips = new();
    internal readonly LinkLabel ToolStatus = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new(TextWidth, 0), ForeColor = SystemColors.GrayText, Margin = new(0, 6, 0, 2) };
    private string? _shownTool;
    private Label? _logPathLabel;
    private BitmapSource? _picture, _newPicture;
    private Rgb? _color;
    private bool _iconChanged;
    private bool _loading = true;

    internal readonly TabControl Tabs = new() { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 8) };
    internal readonly CheckBox ShowOnHighlight = Check("&Show the icon when I highlight text");
    internal readonly CheckBox SelectAll = Check("Show the icon after &Ctrl+A");
    internal readonly CheckBox KeepHistory = Check($"&Keep the last {ResultHistory.MaxEntries} results until the app closes");
    internal readonly CheckBox Startup = Check("&Start with Windows");
    internal readonly NumericUpDown Seconds = new() { Minimum = 0.5m, Maximum = 30, Increment = 0.5m, DecimalPlaces = 1, Width = 80, Anchor = AnchorStyles.Left };
    internal readonly NumericUpDown WaitSeconds = new() { Minimum = 5, Maximum = 3600, Increment = 10, ThousandsSeparator = true, Width = 110, Anchor = AnchorStyles.Left };
    internal readonly NumericUpDown MaxCharacters = new() { Minimum = 100, Maximum = 16_000_000, Increment = 1000, ThousandsSeparator = true, Width = 110, Anchor = AnchorStyles.Left };
    internal readonly HotkeyTextBox HotkeyBox = new() { Dock = DockStyle.Fill, AccessibleName = "Hotkey" };
    internal readonly ListBox Blocked = new() { Dock = DockStyle.Fill, IntegralHeight = false, Sorted = true, SelectionMode = SelectionMode.MultiExtended, AccessibleName = "Blocked apps" };
    internal readonly ComboBox NewApp = new() { Dock = DockStyle.Fill, AccessibleName = "App to block", AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    internal readonly TextBox CliPath = new() { Dock = DockStyle.Fill, AccessibleName = "Advanced Paste tool" };
    internal readonly ActionCheckList Actions = new() { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "PowerToys actions to show" };
    internal readonly CheckBox ShowPrompt = Check("Custom &prompt");
    internal readonly Dictionary<PasteFormat, CheckBox> Formats = PasteFormats.All.ToDictionary(f => f, f => Check(PasteFormats.ShortName(f)));
    internal readonly Label ActionStatus = Note("Loading your PowerToys actions…");
    private readonly Button _showAll = Push("&Show all"), _hideAll = Push("&Hide all");
    internal readonly Button Up = Push("Move &up"), Down = Push("Move &down"), Sort = Push("Sort A to &Z"), Original = Push("PowerToys &order"), NewAction = Push("&New action…"), Turn = Push(TurnOff);
    private const string TurnOff = "Turn off &in PowerToys", TurnOn = "Turn on &in PowerToys";
    private List<string> _powerToysOrder = [];
    private AppSettings _settings;
    // What the dialog showed when it opened or after the last save. The tray menu can change these too, so the dialog saves only what the user changed in it.
    private (bool Show, bool Startup, List<string> Blocked, string Tool) _shown;
    private readonly TabPage _advanced;
    private bool _actionsKnown;

    private sealed record ActionItem(int Id, string Name, bool Off)
    {
        public string Key { get; } = AppSettings.Key(new(Id, Name));
        public override string ToString() => Off ? $"{Name} (off in PowerToys)" : Name;
    }

    internal readonly Button Apply = Push("&Apply");
    private readonly Button _remove = Push("&Remove"), _add = Push("A&dd"), _ok = Push("OK");

    /// <summary>One button per icon, by style name.</summary>
    internal readonly Dictionary<string, RadioButton> Icons = [];

    /// <summary>Colors that stay visible on the light and the dark badge.</summary>
    private static readonly (string Name, Rgb Color)[] Presets =
    [
        ("Blue", new(0x3B, 0x82, 0xF6)), ("Teal", new(0x0D, 0xA5, 0x98)), ("Green", new(0x2E, 0xA0, 0x4F)), ("Orange", new(0xF0, 0x82, 0x0F)),
        ("Red", new(0xE5, 0x48, 0x4D)), ("Pink", new(0xE0, 0x4F, 0x9A)), ("Purple", new(0x8B, 0x5C, 0xF6)),
    ];
    internal readonly Swatch Accent = new() { AccessibleName = "Windows accent color" }, Custom = new() { AccessibleName = "Your color", Visible = false };
    internal readonly List<Swatch> Colors = [];
    private readonly TableLayoutPanel _colorRow = Grid(2);

    /// <summary>Shows a problem to the user. Replaced by tests.</summary>
    internal Action<string> ShowProblem { get; set; }
    internal bool Quiet { get; init; }
    protected override bool ShowWithoutActivation => Quiet;

    public event Action? OpenFileRequested, OpenLogRequested, WelcomeRequested;
    public event Action<string>? OpenProjectRequested;
    /// <summary>Another PowerToys tool was saved, so its actions must be listed again.</summary>
    public event Action? ToolChanged;
    /// <summary>Shows a file in its folder.</summary>
    public event Action<string>? ShowFileRequested;
    /// <summary>Adds an action to PowerToys from its name, prompt and description. Returns it, or a problem to show.</summary>
    internal Func<string, string, string, (PasteAction? Action, string? Problem)>? CreateAction { get; set; }
    /// <summary>Turns the action with this ID on or off in PowerToys. Returns a problem to show, or null when all is well.</summary>
    internal Func<int, bool, string?>? TurnAction { get; set; }

    public SettingsForm(AppSettings settings, bool startWithWindows, IEnumerable<string> runningApps, IconLook look, string? foundTool, SaveHandler save)
    {
        _save = save;
        _settings = settings;
        _foundTool = foundTool;
        _picture = look.Picture;
        _color = look.Color;
        ShowProblem = text => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        SuspendLayout();
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _ownedFont ?? DefaultFont;
        Text = $"{AppInfo.Name} Settings";
        Icon = AppIcon.Load(true, SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new(470, 514);

        Tabs.TabPages.AddRange([IconPage(), ActionsPage(), GeneralPage(), BlockedPage(), _advanced = AdvancedPage(), AboutPage(AppInfo.WebsiteUrl, AppInfo.ProjectUrl)]);

        var cancel = Push("Cancel");
        _ok.Click += (_, _) => { if (!Apply.Enabled || TrySave()) Close(); };
        cancel.Click += (_, _) => Close();
        Apply.Click += (_, _) => TrySave();
        AcceptButton = _ok;
        CancelButton = cancel;
        var buttons = new TableLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, ColumnCount = 3, Margin = Padding.Empty };
        cancel.Margin = Apply.Margin = new(8, 0, 0, 0);
        buttons.Controls.Add(_ok, 0, 0); buttons.Controls.Add(cancel, 1, 0); buttons.Controls.Add(Apply, 2, 0);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(10), ColumnCount = 1, RowCount = 2 };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.Controls.Add(Tabs, 0, 0);
        root.Controls.Add(buttons, 0, 1);
        Controls.Add(root);

        ShowOnHighlight.Checked = !settings.Paused;
        SelectAll.Checked = settings.ShowAfterSelectAll;
        Startup.Checked = startWithWindows;
        KeepHistory.Checked = settings.KeepHistory;
        ShowPrompt.Checked = !settings.IsHidden(AppSettings.PromptKey);
        foreach (var (format, box) in Formats) box.Checked = !settings.IsHidden(PasteFormats.Key(format));
        Seconds.Value = Math.Clamp(settings.IconVisibleMs / 1000m, Seconds.Minimum, Seconds.Maximum);
        WaitSeconds.Value = Math.Clamp(settings.TimeoutSeconds, (int)WaitSeconds.Minimum, (int)WaitSeconds.Maximum);
        MaxCharacters.Value = Math.Clamp(settings.MaxCharacters, (int)MaxCharacters.Minimum, (int)MaxCharacters.Maximum);
        HotkeyBox.Text = settings.Hotkey;
        CliPath.Text = settings.AdvancedPasteCliPath;
        Blocked.Items.AddRange([.. settings.ExcludedApps]);
        NewApp.Items.AddRange([.. runningApps]);
        Icons[look.Style].Checked = true;
        ShowColor();
        UpdateToolStatus();
        _shown = Current();
        TrackChanges();
        ResumeLayout(true);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        DrawIcons();
        UpdateToolStatus();
        UpdateLogPath();
        Apply.Enabled = false;
        _loading = false;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        DrawIcons();
        UpdateToolStatus();
        UpdateLogPath();
    }

    private TabPage IconPage()
    {
        var delay = Grid(3);
        delay.Margin = new(0, 6, 0, 0);
        delay.Controls.Add(Caption("&Keep the icon visible for"), 0, 0);
        delay.Controls.Add(Seconds, 1, 0);
        delay.Controls.Add(Caption("seconds"), 2, 0);
        Seconds.AccessibleName = "Seconds the icon stays visible";

        var choose = Push("Choose &picture…");
        choose.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" };
            if (dialog.ShowDialog(this) == DialogResult.OK) ChoosePicture(dialog.FileName);
        };
        // Radio buttons drawn as push buttons: the arrow keys move between them.
        var icons = Grid(IconPicture.BuiltIn.Count + 1);
        foreach (var (style, name) in IconPicture.BuiltIn.Select(b => (b.Style, b.Name)).Append((IconPicture.PictureStyle, "Your picture")))
        {
            var button = new RadioButton
            {
                Appearance = Appearance.Button, Size = new(44, 40), Margin = new(0, 2, 6, 8), AccessibleName = name,
                ImageAlign = ContentAlignment.MiddleCenter, UseVisualStyleBackColor = true,
            };
            _tips.SetToolTip(button, name);
            Icons.Add(style, button);
            icons.Controls.Add(button);
        }
        Icons[IconPicture.PictureStyle].Visible = _picture is not null;

        return Page("Highlight Icon",
            Group("Show", ShowOnHighlight, SelectAll, delay),
            Group("Icon", Side(icons, choose), Note("For your own picture, a square one with a transparent background works best."),
                Caption("Color:"), ColorRow(), Note("The first color follows your Windows accent color.")));
    }

    private TableLayoutPanel ColorRow()
    {
        Accent.Value = IconPicture.AccentColor;
        Accent.Margin = new(0, 2, 12, 4);
        Colors.Add(Accent);
        Colors.AddRange(Presets.Select(p => new Swatch { AccessibleName = p.Name, Value = p.Color }));
        Colors.Add(Custom);
        var swatches = Grid(Colors.Count);
        foreach (var swatch in Colors)
        {
            _tips.SetToolTip(swatch, swatch.AccessibleName);
            swatches.Controls.Add(swatch);
            swatch.CheckedChanged += (_, _) =>
            {
                if (_loading || !swatch.Checked) return;
                _color = swatch == Accent ? null : swatch.Value;
                DrawIcons();
                Changed();
            };
        }
        var more = Push("&More colors…");
        more.Click += (_, _) =>
        {
            using var dialog = new ColorForm(_color ?? Accent.Value, SelectedStyle);
            if (dialog.ShowDialog(this) == DialogResult.OK) ChooseColor(dialog.Value);
        };
        _colorRow.Controls.Add(swatches, 0, 0);
        _colorRow.Controls.Add(more, 1, 0);
        more.Margin = new(8, 0, 0, 0);
        return _colorRow;
    }

    internal void ChooseColor(Rgb color)
    {
        _color = color;
        ShowColor();
        DrawIcons();
        Changed();
    }

    /// <summary>Marks the swatch of the current color. A color that is not in the row gets its own.</summary>
    private void ShowColor()
    {
        var match = _color is not { } color ? Accent : Colors.FirstOrDefault(s => s != Accent && s != Custom && s.Value == color);
        if (match is null) { Custom.Value = _color!.Value; Custom.Visible = true; match = Custom; }
        match.Checked = true;
    }

    internal static TabPage AboutPage(string? websiteUrl, string? projectUrl, Action<string>? openPage, Action openLog, Action openWelcome)
        => BuildAboutPage(websiteUrl, projectUrl, openPage, openLog, openWelcome, null, out _);

    private static TabPage BuildAboutPage(string? websiteUrl, string? projectUrl, Action<string>? openPage, Action openLog, Action openWelcome, Font? baseFont, out Label logPathLabel)
    {
        using var ownedFont = baseFont is null ? SystemFonts.MessageBoxFont : null;
        var font = baseFont ?? ownedFont ?? DefaultFont;
        var picture = new PictureBox { Size = new(48, 48), Margin = new(0, 4, 14, 0), SizeMode = PictureBoxSizeMode.Zoom };
        // Drawn larger than needed, so it stays sharp on scaled screens.
        using (var icon = AppIcon.Load(true, new(128, 128))) picture.Image = icon.ToBitmap();
        picture.Disposed += (_, _) => picture.Image?.Dispose();
        var name = Caption(AppInfo.Name);
        Font headingFont;
        using (var family = font.FontFamily) headingFont = new(family, 14);
        name.Font = headingFont;
        name.Disposed += (_, _) => headingFont.Dispose();
        name.Margin = new(0, 0, 0, 0);
        var version = Caption($"Version {AppInfo.Version}, by {AppInfo.Publisher}");
        version.Margin = new(2, 0, 0, 0);
        var title = Stack([name, version]);
        title.Dock = DockStyle.None;
        var head = Side(picture, title);
        head.Margin = new(0, 0, 0, 8);

        var rows = new List<Control> { head, Caption("Runs your PowerToys Advanced Paste actions on the text you highlight.") };
        void AddPage(string text, string? url)
        {
            if (url is null) return;
            rows.Add(Link(text, () => openPage?.Invoke(url)));
            rows.Add(Note(url.TrimEnd('/')));
        }
        AddPage("Website", websiteUrl);
        AddPage(projectUrl is not null && new Uri(projectUrl).Host == "github.com" ? "GitHub page" : "Project page", projectUrl);
        rows.Add(Link("Show the welcome message", openWelcome));
        rows.Add(Link("Open the log file", openLog));
        logPathLabel = Note(WrapPath(Log.FilePath, font, TextWidth));
        rows.Add(logPathLabel);
        rows.Add(Note("The log lists problems only, such as actions that failed. It never contains your text."));
        rows.Add(Note("An independent project, not made or endorsed by Microsoft."));
        rows[^1].Margin = new(0, 18, 0, 0);
        return Page("About", [.. rows]);
    }

    private TabPage AboutPage(string? websiteUrl, string? projectUrl) => BuildAboutPage(websiteUrl, projectUrl, url => OpenProjectRequested?.Invoke(url), () =>
    {
        if (File.Exists(Log.FilePath)) OpenLogRequested?.Invoke();
        else ShowProblem("There is no log file, because no problems have been recorded.");
    }, () => WelcomeRequested?.Invoke(), Font, out _logPathLabel);

    internal static LinkLabel Link(string text, Action open)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Margin = new(0, 14, 0, 0) };
        link.LinkClicked += (_, _) => open();
        return link;
    }

    private TabPage ActionsPage()
    {
        _showAll.Click += (_, _) => CheckActions(true);
        _hideAll.Click += (_, _) => CheckActions(false);
        // At the end of the list the button turns off, and the focus would go to the next button.
        Up.Click += (_, _) => { Actions.MoveItem(Actions.SelectedIndex, Actions.SelectedIndex - 1); if (!Up.Enabled) Actions.Focus(); };
        Down.Click += (_, _) => { Actions.MoveItem(Actions.SelectedIndex, Actions.SelectedIndex + 1); if (!Down.Enabled) Actions.Focus(); };
        Sort.Click += (_, _) => Reorder(items => items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase));
        Original.Click += (_, _) => Reorder(items => items.OrderBy(i => _powerToysOrder.IndexOf(i.Key)));
        Actions.SelectedIndexChanged += (_, _) => EnableMoves();
        Actions.Moved += () => { EnableMoves(); Changed(); };
        NewAction.Click += (_, _) => { using var dialog = NewActionDialog(); dialog.ShowDialog(this); };
        Turn.Click += (_, _) => TurnSelected();
        NewAction.Margin = Turn.Margin = new(0, 6, 8, 0);
        var below = Grid(2);
        below.Controls.AddRange([NewAction, Turn]);
        var side = new[] { _showAll, _hideAll, Up, Down, Sort, Original };
        foreach (var button in side)
        {
            button.Enabled = false;
            button.MinimumSize = new(110, 26);
            button.Margin = new(0, button == _showAll ? 0 : button == Up ? 16 : 5, 0, 0);
        }
        var buttons = Grid(1);
        buttons.Controls.AddRange(side);
        buttons.Margin = new(8, 0, 0, 0);
        Actions.ItemCheck += (_, e) =>
        {
            // The menu cannot show an action that is off.
            if (((ActionItem)Actions.Items[e.Index]).Off) e.NewValue = CheckState.Unchecked;
            else Changed();
        };

        var formats = Grid(Formats.Count);
        foreach (var (format, box) in Formats)
        {
            box.AccessibleName = PasteFormats.Name(format);
            box.Margin = new(3, 3, 14, 3);
            formats.Controls.Add(box);
        }
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(10), ColumnCount = 1, RowCount = 7 };
        grid.ColumnStyles.Add(new(SizeType.Percent, 100));
        var rows = new Control[] { Caption("Show these PowerToys actions in the menu:"), Row(Actions, buttons), below, ActionStatus, ShowPrompt, Caption("Paste as (non-AI):"), formats };
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowStyles.Add(i == 1 ? new(SizeType.Percent, 100) : new(SizeType.AutoSize));
            grid.Controls.Add(rows[i], 0, i);
        }
        buttons.Anchor = AnchorStyles.Top;
        ShowPrompt.Margin = new(3, 10, 3, 3);
        rows[5].Margin = new(0, 8, 0, 0);
        var page = new TabPage("Actions") { UseVisualStyleBackColor = true };
        page.Controls.Add(grid);
        return page;
    }

    internal NewActionForm NewActionDialog() => new((name, prompt, description) =>
    {
        if (CreateAction is null) return "Actions cannot be added now.";
        var (action, problem) = CreateAction(name, prompt, description);
        if (action is not null) ShowNew(action);
        return problem;
    });

    // Added to the list by itself, because filling the list again would undo changes that are not saved yet.
    private void ShowNew(PasteAction action)
    {
        if (!_actionsKnown) return;
        var loading = _loading;
        _loading = true;
        try { Actions.SelectedIndex = Actions.Items.Add(new ActionItem(action.Id, action.Name, false), true); }
        finally { _loading = loading; }
        _powerToysOrder.Add(AppSettings.Key(action));
        EnableActions();
    }

    private void TurnSelected()
    {
        if (TurnAction is null || Actions.SelectedItem is not ActionItem item) return;
        if (TurnAction(item.Id, item.Off) is { } problem) { ShowProblem(problem); return; }
        var at = Actions.SelectedIndex;
        var loading = _loading;
        _loading = true;
        try
        {
            var turned = item with { Off = !item.Off };
            Actions.Items[at] = turned;
            Actions.SetItemChecked(at, !turned.Off && !_settings.IsHidden(turned.Key));
            Actions.SelectedIndex = at;
        }
        finally { _loading = loading; }
        EnableMoves();
    }

    private void EnableActions()
    {
        Actions.Enabled = _showAll.Enabled = _hideAll.Enabled = Sort.Enabled = Original.Enabled = Actions.Items.Count > 0;
        EnableMoves();
        ActionStatus.Text = Actions.Items.Count == 0 ? "You have no custom actions. Click New action to add one." : "Clear a box to hide an action in this app only. Drag an action to move it.";
    }

    private void CheckActions(bool on) { for (var i = 0; i < Actions.Items.Count; i++) Actions.SetItemChecked(i, on); }

    private void EnableMoves()
    {
        Turn.Enabled = Actions.SelectedIndex >= 0;
        Turn.Text = Actions.SelectedItem is ActionItem { Off: true } ? TurnOn : TurnOff;
        Up.Enabled = Actions.SelectedIndex > 0;
        Down.Enabled = Actions.SelectedIndex >= 0 && Actions.SelectedIndex < Actions.Items.Count - 1;
    }

    private void Reorder(Func<IEnumerable<ActionItem>, IEnumerable<ActionItem>> order)
    {
        var sorted = order(Actions.Items.Cast<ActionItem>()).ToList();
        for (var i = 0; i < sorted.Count; i++) Actions.MoveItem(Actions.Items.IndexOf(sorted[i]), i);
        if (sorted.Count > 0) Actions.SelectedIndex = 0;
    }

    private List<string> Order(List<string> before)
    {
        if (!_actionsKnown) return before;
        var order = Actions.Items.Cast<ActionItem>().Select(i => i.Key).ToList();
        return order.SequenceEqual(_powerToysOrder) ? [] : order;
    }

    /// <summary>Fills the list when PowerToys has answered. The actions are null when PowerToys gave an error.</summary>
    internal void ShowActions(IReadOnlyList<PasteAction>? actions, string? problem, IReadOnlySet<int>? off = null)
    {
        var loading = _loading;
        _loading = true;
        try
        {
            Actions.Items.Clear();
            foreach (var action in _settings.Arrange(actions ?? [])) 
            {
                var isOff = off?.Contains(action.Id) == true;
                Actions.Items.Add(new ActionItem(action.Id, action.Name, isOff), !isOff && !_settings.IsHidden(AppSettings.Key(action)));
            }
        }
        finally { _loading = loading; }
        _actionsKnown = actions is not null;
        _powerToysOrder = [.. (actions ?? []).Select(AppSettings.Key)];
        EnableActions();
        if (actions is null) ActionStatus.Text = $"Could not list your actions. {problem}";
    }

    private List<string> Hidden(List<string> before)
    {
        var hidden = new List<string>();
        // Without the list from PowerToys, keep what was hidden. With it, this also forgets deleted actions.
        if (!_actionsKnown) hidden.AddRange(before.Where(k => int.TryParse(k, out _)));
        for (var i = 0; i < Actions.Items.Count; i++) 
        {
            var item = (ActionItem)Actions.Items[i];
            // An action that is off has no check mark. It is hidden only if it was before.
            if (item.Off ? before.Contains(item.Key) : !Actions.GetItemChecked(i)) hidden.Add(item.Key);
        }
        if (!ShowPrompt.Checked) hidden.Add(AppSettings.PromptKey);
        hidden.AddRange(Formats.Where(f => !f.Value.Checked).Select(f => PasteFormats.Key(f.Key)));
        return hidden;
    }

    private TabPage GeneralPage()
    {
        var off = Push("&Turn off");
        off.Margin = new(8, 0, 0, 0);
        off.Click += (_, _) => HotkeyBox.Text = "";
        return Page("General",
            Group("Startup", Startup),
            Group("Hotkey", Caption("&Open the actions for the selected text:"), Row(HotkeyBox, off),
                Note("Click the box and press the keys. Use Ctrl, Alt or Win with a letter, a number, a function key or Space.")),
            Group("History", KeepHistory, Note("History is in the action list and in the tray menu. It is never saved to disk. Turning it off also clears it.")));
    }

    private TabPage BlockedPage()
    {
        _add.Click += (_, _) => { AddApp(); NewApp.Focus(); };
        _remove.Click += (_, _) => RemoveSelected();
        _add.Margin = new(8, 0, 0, 0);
        _remove.Margin = new(8, 0, 0, 0);
        _remove.Anchor = AnchorStyles.Top;
        _remove.Enabled = _add.Enabled = false;
        Blocked.SelectedIndexChanged += (_, _) => _remove.Enabled = Blocked.SelectedItems.Count > 0;
        Blocked.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; } };
        NewApp.TextChanged += (_, _) =>
        {
            _add.Enabled = NewApp.Text.Trim().Length > 0;
            // Saving adds a name that is still in the box.
            if (_add.Enabled) Changed();
        };
        // While a name is typed, Enter adds it instead of closing the dialog.
        NewApp.Enter += (_, _) => AcceptButton = _add;
        NewApp.Leave += (_, _) => AcceptButton = _ok;

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(10), ColumnCount = 2 };
        grid.ColumnStyles.Add(new(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new(SizeType.AutoSize));
        void Add(Control c, int column, SizeType size = SizeType.AutoSize, bool wide = false)
        {
            if (column == 0) { grid.RowStyles.Add(new(size, 100)); grid.RowCount = grid.RowStyles.Count; }
            grid.Controls.Add(c, column, grid.RowCount - 1);
            if (wide) grid.SetColumnSpan(c, 2);
        }
        Add(Caption("Do &nothing in these apps:"), 0, wide: true);
        Add(Blocked, 0, SizeType.Percent); Add(_remove, 1);
        Blocked.Margin = Padding.Empty;
        var caption = Caption("&Block another app (pick a running app or type its process name):");
        caption.Margin = new(0, 12, 0, 4);
        Add(caption, 0, wide: true);
        Add(NewApp, 0); Add(_add, 1);
        NewApp.Margin = new(0, 1, 0, 0);
        Add(Note("Terminals, remote desktops and virtual machines are blocked by default: Ctrl+C can stop a running command there."), 0, wide: true);
        var page = new TabPage("Blocked Apps") { UseVisualStyleBackColor = true };
        page.Controls.Add(grid);
        return page;
    }

    private TabPage AdvancedPage()
    {
        var limits = Grid(3);
        limits.Controls.Add(Caption("Stop &waiting for an answer after"), 0, 0);
        limits.Controls.Add(WaitSeconds, 1, 0);
        limits.Controls.Add(Caption("seconds"), 2, 0);
        limits.Controls.Add(Caption("&Longest text to send"), 0, 1);
        limits.Controls.Add(MaxCharacters, 1, 1);
        limits.Controls.Add(Caption("characters"), 2, 1);
        WaitSeconds.AccessibleName = "Seconds to wait for an answer";
        MaxCharacters.AccessibleName = "Longest text to send, in characters";

        var browse = Push("&Browse…");
        browse.Margin = new(8, 0, 0, 0);
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Title = "Find the Advanced Paste tool", Filter = "Advanced Paste tool|PowerToys.AdvancedPaste.Cli.exe|Programs|*.exe" };
            if (dialog.ShowDialog(this) == DialogResult.OK) CliPath.Text = dialog.FileName;
        };
        ToolStatus.LinkClicked += (_, _) => { if (_shownTool is not null) ShowFileRequested?.Invoke(_shownTool); };
        CliPath.TextChanged += (_, _) => UpdateToolStatus();
        var file = new LinkLabel { Text = "Open the settings file", AutoSize = true, Margin = new(3, 4, 0, 0) };
        file.LinkClicked += (_, _) => { OpenFileRequested?.Invoke(); Close(); };
        return Page("Advanced",
            Group("AI requests", limits, Note("Manage actions and AI models in PowerToys, under Advanced Paste. To choose which actions show, use the Actions tab.")),
            Group("PowerToys Advanced Paste", Caption("Command-line &tool (leave empty to find it automatically):"), Row(CliPath, browse), ToolStatus),
            file);
    }

    private (bool, bool, List<string>, string) Current() => (ShowOnHighlight.Checked, Startup.Checked, [.. Blocked.Items.Cast<string>()], CliPath.Text);

    internal bool TrySave()
    {
        // A name typed but not added would otherwise be lost without a word.
        AddApp();
        var raw = CliPath.Text.Trim().Trim('"');
        var path = CleanCliPath(CliPath.Text);
        if (path.Length > 0)
        {
            var full = PowerToysLocator.FullPath(path);
            if (!IsExe(full ?? path))
            {
                Tabs.SelectedTab = _advanced;
                CliPath.Focus();
                ShowProblem("Select PowerToys.AdvancedPaste.Cli.exe (.exe file).");
                return false;
            }
            if (full is null || !File.Exists(full))
            {
                Tabs.SelectedTab = _advanced;
                CliPath.Focus();
                ShowProblem("The Advanced Paste tool was not found. Enter its full path, or use Browse.");
                return false;
            }
        }

        var saved = _settings;
        var blocked = Blocked.Items.Cast<string>().ToList();
        var problem = _save(s =>
        {
            saved = s;
            if (ShowOnHighlight.Checked != _shown.Show) s.Paused = !ShowOnHighlight.Checked;
            s.ShowAfterSelectAll = SelectAll.Checked;
            s.IconVisibleMs = (int)(Seconds.Value * 1000);
            s.IconColor = _color?.ToString() ?? "";
            s.Hotkey = HotkeyBox.Text;
            s.KeepHistory = KeepHistory.Checked;
            s.ActionOrder = Order(s.ActionOrder);
            s.HiddenActions = Hidden(s.HiddenActions);
            s.ExcludedApps.RemoveAll(a => _shown.Blocked.Contains(a) && !blocked.Contains(a));
            s.ExcludedApps.AddRange(blocked.Where(a => !_shown.Blocked.Contains(a) && !s.ExcludedApps.Contains(a, StringComparer.OrdinalIgnoreCase)));
            s.TimeoutSeconds = (int)WaitSeconds.Value;
            s.MaxCharacters = (int)MaxCharacters.Value;
            s.AdvancedPasteCliPath = path.Length == 0 ? "" : raw;
        }, Startup.Checked != _shown.Startup ? Startup.Checked : null, _iconChanged ? new(SelectedStyle, _newPicture) : null);
        if (problem is not null) { ShowProblem(problem); return false; }
        _iconChanged = false;
        _newPicture = null;
        _settings = saved;
        var toolChanged = CliPath.Text != _shown.Tool;
        _shown = Current();
        Apply.Enabled = false;
        if (toolChanged) ToolChanged?.Invoke();
        return true;
    }

    internal void AddApp()
    {
        var name = NewApp.Text.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0) return;
        var known = Blocked.Items.Cast<string>().FirstOrDefault(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        if (known is null) { Blocked.Items.Add(name); Changed(); }
        Blocked.ClearSelected();
        Blocked.SelectedItem = known ?? name;
        NewApp.SelectedIndex = -1;
        NewApp.Text = "";
    }

    private void RemoveSelected()
    {
        if (Blocked.SelectedIndex < 0) return;
        var next = Blocked.SelectedIndex;
        foreach (var item in Blocked.SelectedItems.Cast<object>().ToList()) Blocked.Items.Remove(item);
        if (Blocked.Items.Count > 0) Blocked.SelectedIndex = Math.Min(next, Blocked.Items.Count - 1);
        Changed();
    }

    private string SelectedStyle => Icons.First(i => i.Value.Checked).Key;

    internal void ChoosePicture(string path)
    {
        try
        {
            _picture = _newPicture = IconPicture.Load(path);
            var button = Icons[IconPicture.PictureStyle];
            button.Visible = button.Checked = true;
            DrawIcons();
            // Also when this button was already chosen and only the picture is new.
            _iconChanged = true;
            Changed();
        }
        catch (Exception e)
        {
            Log.Error("Choose icon picture", e);
            ShowProblem(e is InvalidDataException ? e.Message : "That file could not be read as a picture.");
        }
    }

    private void DrawIcons()
    {
        foreach (var (style, button) in Icons)
        {
            var old = button.Image;
            button.Image = IconPicture.RenderBadge(new(style, _picture, _color), DeviceDpi / 96.0);
            old?.Dispose();
        }
    }

    private static bool IsExe(string path) => string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    private static string CleanCliPath(string? text)
    {
        var s = Environment.ExpandEnvironmentVariables(text ?? "");
        int start = 0, end = s.Length;
        while (start < end && (char.IsWhiteSpace(s[start]) || s[start] == '"')) start++;
        while (end > start && (char.IsWhiteSpace(s[end - 1]) || s[end - 1] == '"')) end--;
        return s[start..end];
    }

    private void UpdateToolStatus()
    {
        var path = CleanCliPath(CliPath.Text);
        string text;
        if (path.Length > 0)
        {
            var full = PowerToysLocator.FullPath(path);
            _shownTool = IsExe(full ?? path) && File.Exists(full) ? full : null;
            text = !IsExe(full ?? path) ? "Select PowerToys.AdvancedPaste.Cli.exe (.exe file)."
                : _shownTool is not null ? "Found: " : "Not found. Enter the full path.";
        }
        else
        {
            _shownTool = _foundTool;
            text = _foundTool is null ? "Not found. Install or update PowerToys, or choose the tool here." : "Found automatically: ";
        }
        // Only the name, because a full path can be too long for the window. The tooltip has all of it.
        var name = Path.GetFileName(_shownTool) ?? "";
        ToolStatus.Text = text + name;
        ToolStatus.LinkArea = new(name.Length > 0 ? text.Length : 0, name.Length);
        _tips.SetToolTip(ToolStatus, _shownTool is null ? null : $"{_shownTool}\nClick to show it in its folder.");
    }

    private void UpdateLogPath()
    {
        if (_logPathLabel is not null)
            _logPathLabel.Text = WrapPath(Log.FilePath, _logPathLabel.Font, _logPathLabel.MaximumSize.Width);
    }

    /// <summary>Labels only wrap at spaces, so a long path would be cut off. This starts a new line after a folder.</summary>
    internal static string WrapPath(string path, Font font, int width)
    {
        var prefix = path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\" : path.StartsWith('\\') ? @"\" : "";
        var rest = path[prefix.Length..];
        string text = "", line = "";
        foreach (var part in rest.Split('\\'))
        {
            var next = line.Length == 0 && text.Length == 0 ? prefix + part : line + "\\" + part;
            if (line.Length > 0 && TextRenderer.MeasureText(next, font).Width > width) { text += line + "\\\n"; next = part; }
            line = next;
        }
        return text + line;
    }

    private void TrackChanges()
    {
        foreach (var box in new[] { ShowOnHighlight, SelectAll, Startup, KeepHistory, ShowPrompt }.Concat(Formats.Values)) box.CheckedChanged += (_, _) => Changed();
        foreach (var button in Icons.Values) button.CheckedChanged += (_, _) => { _iconChanged = true; EnableColors(); Changed(); };
        EnableColors();
        // TextChanged also covers a number that is still being typed.
        foreach (var box in new Control[] { Seconds, WaitSeconds, MaxCharacters, HotkeyBox, CliPath }) box.TextChanged += (_, _) => Changed();
    }

    // A picture keeps its own colors.
    private void EnableColors() => _colorRow.Enabled = !Icons[IconPicture.PictureStyle].Checked;

    private void Changed() { if (!_loading) Apply.Enabled = true; }

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new(3, 3, 3, 3) };
    internal static Button Push(string text) => new() { Text = text, AutoSize = true, MinimumSize = new(80, 26), Padding = new(4, 0, 4, 0), Margin = Padding.Empty, UseVisualStyleBackColor = true, Anchor = AnchorStyles.Left };
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(0, 4, 4, 4) };
    private static Label Note(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new(TextWidth, 0), ForeColor = SystemColors.GrayText, Margin = new(0, 6, 0, 2) };

    private static TableLayoutPanel Grid(int columns) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, Margin = Padding.Empty,
    };

    private static TableLayoutPanel Side(Control left, Control right)
    {
        var pair = Grid(2);
        pair.Controls.Add(left, 0, 0);
        pair.Controls.Add(right, 1, 0);
        return pair;
    }

    private static TableLayoutPanel Row(Control main, Control side)
    {
        var row = Grid(2);
        row.Dock = DockStyle.Fill;
        row.ColumnStyles.Add(new(SizeType.Percent, 100));
        row.ColumnStyles.Add(new(SizeType.AutoSize));
        main.Margin = new(0, 1, 0, 0);
        row.Controls.Add(main, 0, 0);
        row.Controls.Add(side, 1, 0);
        return row;
    }

    private static GroupBox Group(string title, params Control[] rows)
    {
        var stack = Stack(rows);
        var group = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new(12, 8, 12, 10), Margin = new(0, 0, 0, 10) };
        group.Controls.Add(stack);
        return group;
    }

    private static TabPage Page(string title, params Control[] rows)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true, Padding = new(10) };
        page.Controls.Add(Stack(rows));
        return page;
    }

    internal static TableLayoutPanel Stack(Control[] rows)
    {
        var stack = Grid(1);
        stack.Dock = DockStyle.Top;
        stack.RowCount = rows.Length;
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var i = 0; i < rows.Length; i++) { stack.RowStyles.Add(new(SizeType.AutoSize)); stack.Controls.Add(rows[i], 0, i); }
        return stack;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { foreach (var button in Icons.Values) button.Image?.Dispose(); _tips.Dispose(); Icon?.Dispose(); }
        base.Dispose(disposing);
        if (disposing) _ownedFont?.Dispose();
    }
}

/// <summary>Shows the pressed key combination instead of typing it.</summary>
internal sealed class HotkeyTextBox : TextBox
{
    public HotkeyTextBox() { ReadOnly = true; BackColor = SystemColors.Window; }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        // Leave Tab (including Ctrl+Tab / Ctrl+Shift+Tab) and Enter/Escape alone so the dialog stays usable from the keyboard.
        if (key == Keys.Tab && (keyData & Keys.Alt) == 0) return base.ProcessCmdKey(ref message, keyData);
        if ((keyData & (Keys.Control | Keys.Alt)) == 0 && key is Keys.Enter or Keys.Escape) return base.ProcessCmdKey(ref message, keyData);
        if (keyData == (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref message, keyData);
        uint modifiers = ((keyData & Keys.Alt) != 0 ? 1u : 0) | ((keyData & Keys.Control) != 0 ? 2u : 0) | ((keyData & Keys.Shift) != 0 ? 4u : 0)
            | (Native.GetAsyncKeyState(0x5B) < 0 || Native.GetAsyncKeyState(0x5C) < 0 ? 8u : 0);
        if (new Hotkey(modifiers, (uint)key).Format() is { } text) Text = text;
        return true;
    }
}
