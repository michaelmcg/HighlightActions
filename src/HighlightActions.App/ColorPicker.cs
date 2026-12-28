using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace HighlightActions.App;

/// <summary>A round colour button. Works like a radio button, so the arrow keys move between colours.</summary>
internal sealed class Swatch : RadioButton
{
    private Rgb _value;
    public Rgb Value { get => _value; set { _value = value; Invalidate(); } }

    public Swatch() { Size = new(26, 26); Margin = new(0, 2, 3, 4); AutoSize = false; }

    protected override void OnPaint(PaintEventArgs e)
    {
        InvokePaintBackground(this, e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float unit = Width / 26f;
        RectangleF Circle(float inset) => new(inset * unit, inset * unit, Width - 2 * inset * unit, Height - 2 * inset * unit);
        using var fill = new SolidBrush(Color.FromArgb(Enabled ? 255 : 90, _value.R, _value.G, _value.B));
        g.FillEllipse(fill, Circle(5));
        if (Checked && Enabled) { using var ring = new Pen(SystemColors.ControlText, 1.6f * unit); g.DrawEllipse(ring, Circle(2)); }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}

/// <summary>Shared mouse, keyboard and focus handling for the two parts of the picker.</summary>
internal abstract class PickerArea : Control
{
    public event Action? Picked;

    protected PickerArea()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Cross;
    }

    /// <summary>Both from 0 to 1, from the top left.</summary>
    protected abstract void Pick(double x, double y);
    protected abstract void Step(int x, int y);

    private void Point(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || Width <= 1 || Height <= 1) return;
        Pick(Math.Clamp(e.X / (double)(Width - 1), 0, 1), Math.Clamp(e.Y / (double)(Height - 1), 0, 1));
        Changed();
    }

    private void Changed() { Invalidate(); Picked?.Invoke(); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); Point(e); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Point(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override bool IsInputKey(Keys key) => (key & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var size = e.Shift ? 10 : 1;
        var (x, y) = e.KeyCode switch { Keys.Left => (-size, 0), Keys.Right => (size, 0), Keys.Up => (0, -size), Keys.Down => (0, size), _ => (0, 0) };
        if ((x, y) == (0, 0)) return;
        e.Handled = true;
        Step(x, y);
        Changed();
    }

    protected void DrawFrame(Graphics g)
    {
        using var pen = new Pen(Focused ? SystemColors.Highlight : SystemColors.ControlDark);
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected static Color Of(Rgb c) => Color.FromArgb(c.R, c.G, c.B);
}

/// <summary>Saturation from left to right, brightness from bottom to top.</summary>
internal sealed class ShadeArea : PickerArea
{
    public double Hue, Saturation, Value;

    protected override void Pick(double x, double y) => (Saturation, Value) = (x, 1 - y);
    protected override void Step(int x, int y) => (Saturation, Value) = (Math.Clamp(Saturation + x / 100.0, 0, 1), Math.Clamp(Value - y / 100.0, 0, 1));

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var g = e.Graphics;
        // Slightly larger than the control: GDI+ repeats the gradient at its edges.
        var area = new Rectangle(-1, -1, Width + 2, Height + 2);
        using (var hue = new SolidBrush(Of(Rgb.FromHsv(Hue, 1, 1)))) g.FillRectangle(hue, area);
        using (var white = new LinearGradientBrush(area, Color.White, Color.FromArgb(0, Color.White), LinearGradientMode.Horizontal)) g.FillRectangle(white, ClientRectangle);
        using (var black = new LinearGradientBrush(area, Color.FromArgb(0, Color.Black), Color.Black, LinearGradientMode.Vertical)) g.FillRectangle(black, ClientRectangle);
        DrawFrame(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float r = 6 * DeviceDpi / 96f, x = (float)(Saturation * (Width - 1)), y = (float)((1 - Value) * (Height - 1));
        using var fill = new SolidBrush(Of(Rgb.FromHsv(Hue, Saturation, Value)));
        using var outer = new Pen(Color.Black, 3.5f);
        using var inner = new Pen(Color.White, 2);
        g.FillEllipse(fill, x - r, y - r, 2 * r, 2 * r);
        g.DrawEllipse(outer, x - r, y - r, 2 * r, 2 * r);
        g.DrawEllipse(inner, x - r, y - r, 2 * r, 2 * r);
    }
}

internal sealed class HueArea : PickerArea
{
    public double Hue;

    protected override void Pick(double x, double y) => Hue = y * 359.9;
    protected override void Step(int x, int y) => Hue = Math.Clamp(Hue + x + y, 0, 359.9);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var g = e.Graphics;
        using (var rainbow = new LinearGradientBrush(new Rectangle(0, -1, Width, Height + 2), Color.Red, Color.Red, LinearGradientMode.Vertical))
        {
            rainbow.InterpolationColors = new ColorBlend { Colors = [.. Enumerable.Range(0, 7).Select(i => Of(Rgb.FromHsv(i * 60 % 360, 1, 1)))], Positions = [.. Enumerable.Range(0, 7).Select(i => i / 6f)] };
            g.FillRectangle(rainbow, ClientRectangle);
        }
        DrawFrame(g);
        float half = 3 * DeviceDpi / 96f, maxY = Height - 1 - half;
        var y = maxY <= half ? (Height - 1) / 2f : Math.Clamp((float)(Hue / 360 * (Height - 1)), half, maxY);
        if (Width <= 5) return;
        using var outer = new Pen(Color.Black, 3.5f);
        using var inner = new Pen(Color.White, 2);
        g.DrawRectangle(outer, 2, y - half, Width - 5, 2 * half);
        g.DrawRectangle(inner, 2, y - half, Width - 5, 2 * half);
    }
}

/// <summary>Lets the user pick any colour, with a live preview of the highlight icon.</summary>
internal sealed class ColorForm : Form
{
    internal readonly ShadeArea Shade = new() { Size = new(260, 190), Margin = new(0, 0, 10, 0), AccessibleName = "Saturation and brightness" };
    internal readonly HueArea Hue = new() { Size = new(24, 190), Margin = new(0, 0, 16, 0), AccessibleName = "Hue" };
    internal readonly TextBox Hex = new() { Width = 90, MaxLength = 7, CharacterCasing = CharacterCasing.Upper, Margin = new(0, 2, 0, 0), AccessibleName = "Color code" };
    internal readonly Button Ok = new() { Text = "OK", Size = new(80, 26), DialogResult = DialogResult.OK, Margin = new(0, 0, 8, 0) };
    private readonly PictureBox _preview = new() { Size = new(90, 74), SizeMode = PictureBoxSizeMode.CenterImage, Margin = new(0, 0, 0, 14) };
    private readonly Font? _ownedFont = SystemFonts.MessageBoxFont;
    private readonly string _style;
    private bool _updating;
    internal bool Quiet { get; init; }
    protected override bool ShowWithoutActivation => Quiet;

    public Rgb Value { get; private set; }

    public ColorForm(Rgb start, string style)
    {
        _style = style;
        SuspendLayout();
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _ownedFont ?? DefaultFont;
        Text = "Choose a Color";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var cancel = new Button { Text = "Cancel", Size = new(80, 26), DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = Padding.Empty };
        side.Controls.AddRange([_preview, new Label { Text = "Color &code:", AutoSize = true, Margin = Padding.Empty }, Hex]);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new(0, 14, 0, 0) };
        buttons.Controls.AddRange([Ok, cancel]);
        var root = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Padding = new(12) };
        root.Controls.Add(Shade, 0, 0); root.Controls.Add(Hue, 1, 0); root.Controls.Add(side, 2, 0);
        root.Controls.Add(buttons, 0, 1);
        root.SetColumnSpan(buttons, 3);
        Controls.Add(root);
        AcceptButton = Ok;
        CancelButton = cancel;

        Shade.Picked += FromAreas;
        Hue.Picked += FromAreas;
        Hex.TextChanged += (_, _) => { if (!_updating) { var typed = Rgb.Parse(Hex.Text); Ok.Enabled = typed is not null; if (typed is { } c) Show(c); } };
        Hex.Text = start.ToString();
        ResumeLayout(true);
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); DrawPreview(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); DrawPreview(); }

    private void FromAreas()
    {
        Shade.Hue = Hue.Hue;
        Shade.Invalidate();
        Value = Rgb.FromHsv(Hue.Hue, Shade.Saturation, Shade.Value);
        _updating = true;
        Hex.Text = Value.ToString();
        _updating = false;
        Ok.Enabled = true;
        DrawPreview();
    }

    private void Show(Rgb color)
    {
        Value = color;
        var (hue, saturation, value) = color.ToHsv();
        // Greys have no hue, so keep the one that was chosen.
        if (saturation > 0) Hue.Hue = Shade.Hue = hue;
        (Shade.Saturation, Shade.Value) = (saturation, value);
        Hue.Invalidate();
        Shade.Invalidate();
        DrawPreview();
    }

    private void DrawPreview()
    {
        var old = _preview.Image;
        _preview.Image = IconPicture.RenderBadge(new(_style, null, Value), 2 * DeviceDpi / 96.0);
        old?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _preview.Image?.Dispose();
        base.Dispose(disposing);
        if (disposing) _ownedFont?.Dispose();
    }
}
