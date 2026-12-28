using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HighlightActions.App;

/// <summary>A small borderless window placed in physical pixels near the pointer.</summary>
internal abstract class FloatingWindow : Window
{
    private readonly bool _neverActivate;

    /// <summary>For a window smaller than the 136 pixels that Windows reports as the minimum width, and WPF then uses.</summary>
    protected virtual double? ExactSize => null;

    /// <summary>Replaced by tests, to keep windows off the screen.</summary>
    internal static Func<int, int, (Native.RECT Work, double Scale)> MonitorAt = Native.MonitorAt;

    protected FloatingWindow(bool neverActivate)
    {
        _neverActivate = neverActivate;
        // Without this, holding Enter would open each side menu in turn and then press Replace.
        PreviewKeyDown += (_, e) => { if (e is { IsRepeat: true, Key: Key.Enter } && e.OriginalSource is Button) e.Handled = true; };
        _hover.Tick += (_, _) => { _hover.Stop(); _hovered?.Invoke(); };
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        // Tool window: stays out of Alt+Tab. No-activate: a click here leaves the selection in the other app alone.
        var style = Native.GetWindowLongPtr(handle, -20) | 0x80 | (_neverActivate ? 0x08000000 : 0);
        Native.SetWindowLongPtr(handle, -20, style);
        var round = 2;
        if (!AllowsTransparency) Native.DwmSetWindowAttribute(handle, 33, ref round, 4);
    }

    public void ShowNear(int x, int y, int offset) =>
        ShowAt(x, y, offset, (width, height, gap, area) => Placement.Near(x, y, width, height, gap, area));

    /// <summary>Shows this as a side menu of another window, next to the item that opened it.</summary>
    protected void ShowBeside(FloatingWindow parent, FrameworkElement item)
    {
        var top = (int)item.PointToScreen(new(0, 0)).Y;
        Native.GetWindowRect(new WindowInteropHelper(parent).Handle, out var p);
        Owner = parent;
        // Starts a little higher, so the first item is level with the one that opened it.
        ShowAt(p.Left, top, 2, (width, height, gap, area) => Placement.Beside(p.Left, p.Right, top - 2 * gap, width, height, gap, area));
    }

    private FlyoutWindow? _flyout;
    private Button? _flyoutItem;
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Action? _hovered;

    internal FlyoutWindow? Flyout => _flyout;

    /// <summary>Lets an item open a side menu when it is clicked or with the Right key.</summary>
    /// <param name="onHover">Also when the pointer rests on it.</param>
    protected void OpensFlyout(Button item, Func<FlyoutWindow> create, bool onHover)
    {
        item.Click += (_, _) => OpenFlyout(item, create, takeFocus: IsActive);
        if (onHover) item.MouseEnter += (_, _) => { _hover.Stop(); _hovered = () => OpenFlyout(item, create, takeFocus: false); _hover.Start(); };
        item.MouseLeave += (_, _) => _hover.Stop();
        item.PreviewKeyDown += (_, e) => { if (e.Key == Key.Right) { e.Handled = true; OpenFlyout(item, create, takeFocus: true); } };
    }

    private void OpenFlyout(Button item, Func<FlyoutWindow> create, bool takeFocus)
    {
        _hover.Stop();
        if (!IsVisible) return;
        if (_flyout is null || _flyoutItem != item)
        {
            _flyout?.Close();
            var flyout = create();
            (_flyout, _flyoutItem) = (flyout, item);
            // Shows which item the side menu belongs to.
            item.SetResourceReference(BackgroundProperty, "SubtleFillColorSecondaryBrush");
            flyout.Closed += (_, _) => { item.Background = Brushes.Transparent; if (_flyout == flyout) (_flyout, _flyoutItem) = (null, null); };
            flyout.OpenBeside(this, item);
        }
        if (takeFocus) _flyout.TakeFocus();
    }

    protected override void OnClosed(EventArgs e) { _hover.Stop(); base.OnClosed(e); }

    private void ShowAt(int x, int y, int offset, Func<int, int, int, Area, (int Left, int Top)> place)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var (work, scale) = MonitorAt(x, y);
        var area = new Area(work.Left, work.Top, work.Right, work.Bottom);
        var gap = (int)(offset * scale);
        var cloak = 1;
        if (!AllowsTransparency) Native.DwmSetWindowAttribute(handle, 13, ref cloak, 4);
        try
        {
            // Clamp the initial position inside the target work area so WPF measures at its DPI and never flashes at raw (x, y).
            var estWidth = ExactSize is { } ex ? (int)Math.Ceiling(ex * scale) : Math.Min((int)Math.Ceiling((double.IsNaN(Width) ? 300 : Width) * scale), Math.Max(0, work.Right - work.Left));
            var estHeight = ExactSize is { } ey ? (int)Math.Ceiling(ey * scale) : Math.Min((int)Math.Ceiling((double.IsNaN(Height) ? 200 : Height) * scale), Math.Max(0, work.Bottom - work.Top));
            var (initLeft, initTop) = place(estWidth, estHeight, gap, area);
            Native.SetWindowPos(handle, -1, initLeft, initTop, 0, 0, 0x11);
            Show();
            UpdateLayout();
            if (ExactSize is { } exact)
            {
                var pixels = (int)Math.Ceiling(exact * scale);
                Native.SetWindowPos(handle, -1, 0, 0, pixels, pixels, 0x12);
            }
            Native.GetWindowRect(handle, out var r);
            var (left, top) = place(r.Right - r.Left, r.Bottom - r.Top, gap, area);
            Native.SetWindowPos(handle, -1, left, top, 0, 0, 0x11);
            // If crossing to the final position changed DPI, re-measure and re-clamp.
            UpdateLayout();
            if (Native.GetWindowRect(handle, out var after) && (after.Right - after.Left != r.Right - r.Left || after.Bottom - after.Top != r.Bottom - r.Top))
            {
                (left, top) = place(after.Right - after.Left, after.Bottom - after.Top, gap, area);
                Native.SetWindowPos(handle, -1, left, top, 0, 0, 0x11);
            }
        }
        finally
        {
            if (!AllowsTransparency) { cloak = 0; Native.DwmSetWindowAttribute(handle, 13, ref cloak, 4); }
        }
    }

    /// <summary>Re-clamps the window into its monitor's work area after dynamic content changes its size.</summary>
    protected void KeepOnScreen()
    {
        if (!IsVisible) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        UpdateLayout();
        if (!Native.GetWindowRect(handle, out var r)) return;
        var (work, _) = MonitorAt(r.Left, r.Top);
        var width = r.Right - r.Left;
        var height = r.Bottom - r.Top;
        var left = Math.Clamp(r.Left, work.Left, Math.Max(work.Left, work.Right - width));
        var top = Math.Clamp(r.Top, work.Top, Math.Max(work.Top, work.Bottom - height));
        if (left != r.Left || top != r.Top)
            Native.SetWindowPos(handle, -1, left, top, 0, 0, 0x11);
    }

    /// <summary>True for a point in this window or in one of its side menus.</summary>
    public bool Contains(int x, int y) =>
        IsVisible && Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var r)
        && x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom || _flyout?.Contains(x, y) == true;

    protected static TextBlock Caption(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    internal static Path Glyph(string shape, Rgb? color = null)
    {
        // No stretching: the shapes are made for exactly this size.
        var path = new Path { Data = Geometry.Parse(shape), Width = 16, Height = 16, Stretch = Stretch.None, SnapsToDevicePixels = true };
        if (color is { } c) path.Fill = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        else path.SetResourceReference(Shape.FillProperty, "AccentTextFillColorPrimaryBrush");
        return path;
    }
}

internal sealed class IconWindow : FloatingWindow
{
    private readonly DispatcherTimer _timer = new();
    private readonly Grid _circle;
    private int _fadeVersion;
    private bool _dismissing;
    // Solid: text showing through makes the edge look dirty. Its size and the fade keep it quiet.
    private const double RestingOpacity = 1;
    // Room for the shadows.
    private const double Border = 12, Whole = IconPicture.BadgeSize + 2 * Border;
    protected override double? ExactSize => Whole;
    public event Action? Clicked;

    public IconLook Look { set => IconPicture.SetLook(_circle, value); }

    public IconWindow() : base(neverActivate: true)
    {
        AllowsTransparency = true;
        // Otherwise WPF sets the size again after ShowNear.
        SizeToContent = SizeToContent.Manual;
        Width = Height = Whole;
        Background = Brushes.Transparent;
        _circle = IconPicture.Badge(IconLook.Default);
        _circle.Margin = new(Border);
        _circle.Cursor = Cursors.Hand;
        _circle.ToolTip = "Show Advanced Paste actions";
        AutomationProperties.SetName(_circle, "Show Advanced Paste actions");
        // Separate shapes cast the shadows: an effect on the badge itself would blur the icon.
        var layers = new Grid { UseLayoutRounding = true, Width = Whole, Height = Whole, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        layers.Children.Add(Shadow(blur: 12, depth: 3, opacity: 0.28));
        layers.Children.Add(Shadow(blur: 3, depth: 0.5, opacity: 0.30));
        layers.Children.Add(_circle);
        Content = layers;
        _circle.MouseLeftButtonUp += (_, _) => { Dismiss(); Clicked?.Invoke(); };
        MouseEnter += (_, _) => { _timer.Stop(); Fade(1, 80); };
        MouseLeave += (_, _) => { if (!IsVisible || _dismissing) return; Fade(RestingOpacity, 120); _timer.Start(); };
        _timer.Tick += (_, _) => { _timer.Stop(); Fade(0, 250, Hide); };
    }

    private static Ellipse Shadow(double blur, double depth, double opacity) => new()
    {
        // Slightly smaller than the badge, so none of the black shows at its edge.
        Width = IconPicture.BadgeSize - 2, Height = IconPicture.BadgeSize - 2, Fill = Brushes.Black, IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity },
    };

    public void Offer(int x, int y, int visibleMs)
    {
        _fadeVersion++;
        _timer.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        ShowNear(x, y, 0);
        Fade(RestingOpacity, 140);
        _timer.Interval = TimeSpan.FromMilliseconds(visibleMs);
        if (!IsMouseOver) _timer.Start();
    }

    public void Dismiss()
    {
        _fadeVersion++;
        _timer.Stop();
        BeginAnimation(OpacityProperty, null);
        _dismissing = true;
        try { if (IsVisible) Hide(); }
        finally { _dismissing = false; }
    }

    private void Fade(double to, int ms, Action? then = null)
    {
        var version = ++_fadeVersion;
        // Follows the Windows "animation effects" setting.
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 0));
        // Hovering or re-offering during a fade-out replaces the animation, but its Completed event still fires.
        if (then is not null) animation.Completed += (_, _) => { if (version == _fadeVersion && Opacity <= 0.01) then(); };
        BeginAnimation(OpacityProperty, animation);
    }
}

internal sealed class ActionListWindow : FloatingWindow
{
    public event Action<PasteAction>? Picked;
    public event Action? PromptPicked;
    public event Action<PasteFormat>? FormatPicked;
    /// <summary>An earlier result should open in its own window, to edit it.</summary>
    public event Action<HistoryEntry>? HistoryPicked;
    public event Action<HistoryEntry>? HistoryReplace;
    /// <summary>Copies an earlier result. False when the clipboard is in use.</summary>
    public Func<HistoryEntry, bool>? CopyHistory { get; set; }
    private readonly bool _keyboard;
    public event Action? HistoryCleared;
    internal readonly Button History = Item("History");
    private readonly StackPanel _list = new();
    private readonly Button _prompt = Item("Custom prompt…");

    private readonly Grid _formats = new();

    /// <param name="footer">The name of the default model, or what to do when there is none.</param>
    /// <param name="ai">False when no AI model is set up. Then only the formats can be used.</param>
    /// <param name="footerTip">More about the model, shown when the pointer is on it.</param>
    /// <param name="formats">The formats to offer, or null for all.</param>
    /// <param name="history">Earlier results. Without any, the list has no History item.</param>
    public ActionListWindow(IReadOnlyList<PasteAction> actions, string footer, bool keyboard, bool ai = true, string? footerTip = null, bool prompt = true, IReadOnlyList<PasteFormat>? formats = null, IReadOnlyList<HistoryEntry>? history = null) : base(neverActivate: !keyboard)
    {
        _keyboard = keyboard;
        CloseWhenLeft(this);
        if (!ai) (actions, prompt) = ([], false);
        formats ??= PasteFormats.All;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        foreach (var action in actions)
        {
            var button = Item(action.Name);
            button.Click += (_, _) => Picked?.Invoke(action);
            _list.Children.Add(button);
        }
        _prompt.Click += (_, _) => PromptPicked?.Invoke();
        _prompt.Visibility = prompt ? Visibility.Visible : Visibility.Collapsed;
        _prompt.Margin = new(4, 0, 4, 0);

        var panel = new DockPanel { Width = 280 };
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        // Outside the scrolling part, so they are always in view. The first one is the lowest.
        var rows = new List<UIElement>();
        if (formats.Count > 0) rows.Add(FormatBar(formats));
        if (history is { Count: > 0 })
        {
            WithArrow(History, new TextBlock { Text = "History" });
            History.ToolTip = null;
            History.Margin = new(4, 0, 4, 4);
            OpensFlyout(History, () => HistoryMenu(history), onHover: true);
            rows.Add(History);
            rows.Add(Line(true));
        }
        // The model matters only next to something that uses it.
        if (!ai || prompt || actions.Count > 0) rows.Add(Model(footer, footerTip, ai));
        rows.Add(_prompt);
        rows.Add(Line(prompt && actions.Count > 0));
        foreach (var e in rows) { DockPanel.SetDock(e, Dock.Bottom); panel.Children.Add(e); }
        panel.Children.Add(new ScrollViewer { Content = _list, MaxHeight = 390, Margin = new(4, prompt || actions.Count > 0 ? 4 : 0, 4, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = panel;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>After the hotkey, closes the menus when the user goes to another app, for example with Alt+Tab.</summary>
    private void CloseWhenLeft(Window window)
    {
        if (!_keyboard) return;
        // Check later, because moving to a side menu also deactivates this window.
        window.Deactivated += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && Native.GetForegroundWindow() is var front && front != 0 && Native.ProcessId(front) != Environment.ProcessId) Close();
        }, DispatcherPriority.Background);
    }

    /// <summary>Lists the earlier results. Each one opens another side menu with all of its text.</summary>
    private FlyoutWindow HistoryMenu(IReadOnlyList<HistoryEntry> history)
    {
        var list = new StackPanel();
        var menu = new FlyoutWindow(neverActivate: !_keyboard);
        CloseWhenLeft(menu);
        foreach (var entry in history)
        {
            var about = Caption($"{entry.Title}, {entry.When:t}");
            about.FontSize = 11;
            about.TextWrapping = TextWrapping.NoWrap;
            about.TextTrimming = TextTrimming.CharacterEllipsis;
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = entry.Preview(60), TextTrimming = TextTrimming.CharacterEllipsis });
            lines.Children.Add(about);
            var button = Item("");
            button.ToolTip = null;
            WithArrow(button, lines);
            AutomationProperties.SetName(button, $"{entry.Title}, {entry.When:t}: {entry.Preview(60)}");
            menu.Opens(button, () => EntryMenu(entry));
            list.Children.Add(button);
        }
        var clear = Item("Clear history");
        clear.Margin = new(4, 0, 4, 4);
        clear.Click += (_, _) => { HistoryCleared?.Invoke(); Close(); };
        var line = Line(true);
        var panel = new DockPanel { Width = 280 };
        KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Cycle);
        DockPanel.SetDock(clear, Dock.Bottom);
        DockPanel.SetDock(line, Dock.Bottom);
        panel.Children.Add(clear);
        panel.Children.Add(line);
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 390, Margin = new(4, 4, 4, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        menu.Content = panel;
        menu.First = (Button)list.Children[0];
        return menu;
    }

    /// <summary>One earlier result, with what can be done with it.</summary>
    private FlyoutWindow EntryMenu(HistoryEntry entry)
    {
        const int shown = 20_000;
        var text = new TextBlock { Text = entry.Text.Length > shown ? entry.Text[..shown] + "…" : entry.Text, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        var replace = SmallButton("Replace", "Replace the highlighted text");
        replace.SetResourceReference(StyleProperty, "AccentButtonStyle");
        replace.Click += (_, _) => HistoryReplace?.Invoke(entry);
        var copy = SmallButton("Copy", "Copy");
        copy.Click += (_, _) =>
        {
            var copied = CopyHistory?.Invoke(entry) == true;
            copy.Content = copied ? "Copied" : "Try again";
            AutomationProperties.SetName(copy, copied ? "Copied" : "The clipboard is in use. Try again.");
        };
        var edit = SmallButton("Edit", "Edit it first");
        edit.Click += (_, _) => HistoryPicked?.Invoke(entry);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(12, 8, 12, 12) };
        foreach (var button in new[] { replace, copy, edit }) { button.Margin = new(6, 0, 0, 0); buttons.Children.Add(button); }

        var panel = new DockPanel { Width = 300 };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = text, MaxHeight = 300, Padding = new(14, 12, 14, 4), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var menu = new FlyoutWindow(neverActivate: !_keyboard) { Content = panel, First = replace };
        CloseWhenLeft(menu);
        return menu;
    }

    private static Button SmallButton(string text, string name)
    {
        var button = new Button { Content = text, FontSize = 12, Padding = new(10, 3, 10, 4) };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static void WithArrow(Button button, UIElement content)
    {
        var arrow = Caption("›");
        arrow.VerticalAlignment = VerticalAlignment.Center;
        arrow.Margin = new(8, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(arrow);
        row.Children.Add(content);
        button.Content = row;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    private static DockPanel Model(string text, string? tip, bool ai)
    {
        var row = new DockPanel { Margin = new(14, ai ? 4 : 12, 14, 10), ToolTip = tip, Background = Brushes.Transparent };
        if (!ai) { row.Children.Add(Caption(text)); return row; }
        var label = Caption("Default model");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new(0, 0, 10, 0);
        row.Children.Add(label);
        row.Children.Add(Badge(text, accent: true));
        return row;
    }

    /// <summary>A small pill at the right edge. The accent color and the sparkle mark AI.</summary>
    private static Grid Badge(string text, bool accent)
    {
        var color = accent ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush";
        // A separate layer, so only the color behind the text is faint.
        var fill = new Border { CornerRadius = new(10), Opacity = accent ? 0.14 : 0.10 };
        fill.SetResourceReference(Border.BackgroundProperty, color);
        // One line. A long name is cut off, and the tooltip has all of it.
        var label = new TextBlock { Text = text, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        var content = new DockPanel { Margin = new(accent ? 7 : 9, 0, 9, 1) };
        if (accent) content.Children.Add(new Viewbox { Child = Glyph(Glyphs.Sparkle), Width = 12, Height = 12, Margin = new(0, 1, 4, 0) });
        content.Children.Add(label);
        var badge = new Grid { Height = 20, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        badge.Children.Add(fill);
        badge.Children.Add(content);
        return badge;
    }

    /// <summary>A shaded footer, to keep the formats apart from the actions that use AI.</summary>
    private Border FormatBar(IReadOnlyList<PasteFormat> formats)
    {
        var title = Caption("Paste as");
        title.FontWeight = FontWeights.SemiBold;
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        title.VerticalAlignment = VerticalAlignment.Center;
        var heading = new DockPanel { Margin = new(4, 0, 4, 8) };
        heading.Children.Add(title);
        heading.Children.Add(Badge("Non-AI", accent: false));
        foreach (var format in formats)
        {
            var name = PasteFormats.Name(format);
            var button = new Button
            {
                Content = PasteFormats.ShortName(format), ToolTip = name, FontSize = 12, Padding = new(0, 5, 0, 6),
                Margin = new(_formats.Children.Count == 0 ? 0 : 6, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => FormatPicked?.Invoke(format);
            // Markdown is the longest name.
            _formats.ColumnDefinitions.Add(new() { Width = new(format == PasteFormat.Markdown ? 1.5 : 1, GridUnitType.Star) });
            Grid.SetColumn(button, _formats.Children.Count);
            _formats.Children.Add(button);
        }
        var stack = new StackPanel();
        stack.Children.Add(heading);
        stack.Children.Add(_formats);
        var bar = new Border { Child = stack, Padding = new(10, 10, 10, 12), BorderThickness = new(0, 1, 0, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        return bar;
    }

    /// <summary>For the hotkey: lets the arrow keys, Enter and Escape work. Call after the window is shown.</summary>
    public void TakeFocus()
    {
        Activate();
        (_list.Children.OfType<Button>().FirstOrDefault() ?? (_prompt.Visibility == Visibility.Visible ? _prompt : _formats.Children.OfType<Button>().First())).Focus();
    }

    private static Border Line(bool visible)
    {
        var line = new Border { Height = 1, Margin = new(6, 4, 6, 4), Visibility = visible ? Visibility.Visible : Visibility.Collapsed };
        line.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        return line;
    }

    private static Button Item(string text)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
            ToolTip = text,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new(10, 6, 10, 6), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
        };
        AutomationProperties.SetName(button, text);
        return button;
    }
}

/// <summary>A side menu. It closes together with the window it belongs to.</summary>
internal sealed class FlyoutWindow : FloatingWindow
{
    /// <summary>Gets the focus when the menu is opened from the keyboard.</summary>
    public Button? First { get; set; }

    public FlyoutWindow(bool neverActivate) : base(neverActivate)
    {
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        PreviewKeyDown += (_, e) =>
        {
            // Among buttons in a row, Left moves between them.
            if (e.Key != Key.Escape && (e.Key != Key.Left || Keyboard.FocusedElement != First && First?.Parent is StackPanel { Orientation: Orientation.Horizontal })) return;
            e.Handled = true;
            var parent = Owner;
            Close();
            parent?.Activate();
        };
    }

    public void Opens(Button item, Func<FlyoutWindow> create) => OpensFlyout(item, create, onHover: false);
    public void OpenBeside(FloatingWindow parent, FrameworkElement item) => ShowBeside(parent, item);
    public void TakeFocus() { Activate(); First?.Focus(); }
}

internal sealed class ResultWindow : FloatingWindow
{
    private readonly TextBlock _status = Caption("");
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Margin = new(0, 10, 0, 4) };
    private readonly TextBox _text = new()
    {
        TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 300, Margin = new(0, 8, 0, 0),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
    };
    private readonly Button _replace = new() { Content = "Replace", Margin = new(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _copy = new() { Content = "Copy", Margin = new(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _close = new() { Content = "Cancel", Margin = new(8, 0, 0, 0) };
    // Only shown when something went wrong.
    internal readonly TextBlock Advice = Caption("");
    internal readonly TextBox Details = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 180, Margin = new(0, 10, 0, 0), FontSize = 12,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _started;
    private bool _working;

    // Only used for a custom prompt.
    internal readonly TextBox Prompt = new()
    {
        TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 58, MaxHeight = 140, MaxLength = 8000, Margin = new(0, 4, 0, 8),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly Button _run = new() { Content = "Run" };

    public event Action<string>? RunRequested;

    public event Action<string>? ReplaceRequested;
    public event Action<string>? CopyRequested;

    /// <param name="prompt">Text to start a custom prompt with, or null for a saved action.</param>
    public ResultWindow(string title, string? prompt = null) : base(neverActivate: false)
    {
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        Title = title;
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(8, 0, 0, 0) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var header = new DockPanel { Background = Brushes.Transparent, Margin = new(0, 0, 0, 4) };
        header.Children.Add(Glyph(Glyphs.Sparkle));
        header.Children.Add(heading);
        header.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
        if (prompt is not null) buttons.Children.Add(_run);
        buttons.Children.Add(_replace); buttons.Children.Add(_copy); buttons.Children.Add(_close);
        Advice.Visibility = Visibility.Collapsed;
        Advice.Margin = new(0, 4, 0, 0);
        AutomationProperties.SetName(Details, "Details");
        _replace.SetResourceReference(StyleProperty, "AccentButtonStyle");
        AutomationProperties.SetName(_text, "Result");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var panel = new StackPanel { Margin = new(14), Width = 420 };
        panel.Children.Add(header);
        if (prompt is not null) panel.Children.Add(Prompt);
        foreach (UIElement e in new UIElement[] { _status, Advice, _progress, _text, Details, buttons }) panel.Children.Add(e);
        Content = panel;
        _replace.Click += (_, _) => ReplaceRequested?.Invoke(_text.Text);
        _copy.Click += (_, _) => CopyRequested?.Invoke(_text.Text);
        _close.Click += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _clock.Tick += (_, _) => Tick();
        Closed += (_, _) => _clock.Stop();
        if (prompt is null) { StartWorking(); return; }

        AutomationProperties.SetName(Prompt, "Your prompt");
        _run.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _run.Click += (_, _) => RequestRun();
        Prompt.TextChanged += (_, _) => UpdateRun();
        Prompt.SizeChanged += (_, _) => KeepOnScreen();
        Prompt.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers == ModifierKeys.Shift) return;
            e.Handled = true;
            RequestRun();
        };
        Prompt.Text = prompt;
        _progress.Visibility = Visibility.Collapsed;
        _status.Text = "What should happen to the text? Enter runs, Shift+Enter adds a line.";
        UpdateRun();
    }

    /// <summary>Puts the cursor in the prompt. Call after the window is shown.</summary>
    public void TakeFocus() { Activate(); Prompt.Focus(); Prompt.SelectAll(); }

    /// <summary>After the hotkey, lets Escape, Tab and Enter work here. Call after the window is shown.</summary>
    public void TakeKeyboard() { Activate(); Focus(); }

    /// <summary>For a window that already shows its result.</summary>
    public void FocusResult() { Activate(); (_replace.Visibility == Visibility.Visible ? _replace : _copy).Focus(); }

    /// <summary>Puts the cursor in the result, so that typing does not go to the other app and replace its selection.</summary>
    public void FocusText() { Activate(); _text.Focus(); _text.CaretIndex = _text.Text.Length; }

    internal void RequestReplace() => ReplaceRequested?.Invoke(_text.Text);

    internal void RequestRun() { if (_run.IsEnabled) RunRequested?.Invoke(Prompt.Text.Trim()); }

    private void UpdateRun() => _run.IsEnabled = !_working && !string.IsNullOrWhiteSpace(Prompt.Text);

    public void StartWorking()
    {
        _working = true;
        _started = DateTime.UtcNow;
        _text.Visibility = _replace.Visibility = _copy.Visibility = Visibility.Collapsed;
        HideFailure();
        _progress.Visibility = Visibility.Visible;
        _close.Content = "Cancel";
        UpdateRun();
        Tick();
        _clock.Start();
    }

    private void Tick() => _status.Text = $"Working… {(int)(DateTime.UtcNow - _started).TotalSeconds}s";

    /// <param name="canReplace">False when no text is selected, as for a result from the tray.</param>
    public void ShowResult(string text, bool canReplace = true)
    {
        Finish("Check the result. You can edit it before you use it.");
        _text.Text = text;
        _text.Visibility = _copy.Visibility = Visibility.Visible;
        _replace.Visibility = canReplace ? Visibility.Visible : Visibility.Collapsed;
        // Replace is the main button now.
        _run.ClearValue(StyleProperty);
        _run.Content = "Run again";
        KeepOnScreen();
        // Do not move the focus while the user types a prompt.
        if (IsActive && !Prompt.IsKeyboardFocusWithin) FocusResult();
    }

    public void ShowMessage(string message)
    {
        Finish(message);
        KeepOnScreen();
    }

    /// <summary>Says what went wrong and what to check, with the technical details below.</summary>
    public void ShowFailure(Failure why, string details)
    {
        Finish(why.Message);
        _status.FontSize = 14;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Advice.Text = why.Advice ?? "";
        Advice.Visibility = why.Advice is null ? Visibility.Collapsed : Visibility.Visible;
        Details.Text = details;
        Details.Visibility = Visibility.Visible;
        KeepOnScreen();
    }

    private void HideFailure()
    {
        _status.FontSize = 12;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Advice.Visibility = Details.Visibility = Visibility.Collapsed;
    }

    private void Finish(string status)
    {
        _working = false;
        UpdateRun();
        _clock.Stop();
        _progress.Visibility = Visibility.Collapsed;
        _status.Text = status;
        _close.Content = "Close";
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(_status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
