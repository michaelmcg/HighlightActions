using System.Drawing;
using System.Windows.Forms;
using HighlightActions.Core;
using static HighlightActions.App.SettingsForm;

namespace HighlightActions.App;

/// <summary>Asks for the name and the prompt of a new Advanced Paste action.</summary>
internal sealed class NewActionForm : Form
{
    private const int Wide = 420;
    private readonly Font? _ownedFont = SystemFonts.MessageBoxFont;
    private readonly Func<string, string, string, string?> _add;
    internal readonly TextBox ActionName = new() { Width = Wide, MaxLength = 100, Margin = new(0, 0, 0, 10) };
    internal readonly TextBox Prompt = new() { Width = Wide, Height = 130, MaxLength = 20000, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Margin = Padding.Empty };
    internal readonly TextBox Description = new() { Width = Wide, MaxLength = 300, Margin = Padding.Empty };
    internal readonly ComboBox Example = new() { Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 12, Margin = new(0, 0, 0, 10) };
    private int _example;
    internal Func<bool> ConfirmReplace { get; set; }
    internal readonly Button Add = Push("Add");
    internal Action<string> ShowProblem { get; set; }
    internal bool Quiet { get; set; }
    protected override bool ShowWithoutActivation => Quiet;

    /// <param name="add">Gets the name, the prompt and the description. Returns a problem to show, or null when all is well.</param>
    public NewActionForm(Func<string, string, string, string?> add)
    {
        _add = add;
        ShowProblem = text => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        ConfirmReplace = () => MessageBox.Show(this, "Replace what you typed with this example?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        Example.Items.Add("None");
        foreach (var example in ExampleActions.All) Example.Items.Add(example.Name);
        Example.SelectedIndex = 0;
        Example.SelectedIndexChanged += (_, _) => UseExample();
        SuspendLayout();
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = _ownedFont ?? DefaultFont;
        Text = "New action";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var cancel = Push("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Margin = new(8, 0, 0, 0);
        Add.Enabled = false;
        Add.Click += (_, _) => Save();
        ActionName.TextChanged += (_, _) => EnableAdd();
        Prompt.TextChanged += (_, _) => EnableAdd();
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new(0, 16, 0, 0) };
        buttons.Controls.AddRange([Add, cancel]);

        var root = Stack([Words("Start from an &example:"), Example, Words("&Name:"), ActionName, Words("&Prompt:"), Prompt,
            Note("Say what to do with the highlighted text. End with \"Return only the rewritten text.\" so that the model does not add an introduction."),
            Words("&Description (optional):", 10), Description,
            Note("This adds the action to PowerToys Advanced Paste. You can change or delete it there."), buttons]);
        root.Dock = DockStyle.None;
        root.Padding = new(12, 10, 12, 12);
        Controls.Add(root);
        AcceptButton = Add;
        CancelButton = cancel;
        ResumeLayout(true);
    }

    private static ExampleAction At(int index) => index > 0 ? ExampleActions.All[index - 1] : new("", "", "");

    private void UseExample()
    {
        if (Example.SelectedIndex == _example) return;
        var (last, next) = (At(_example), At(Example.SelectedIndex));
        var typed = ActionName.Text + Prompt.Text + Description.Text;
        if (typed.Length > 0 && typed != last.Name + last.Prompt + last.Description && !ConfirmReplace()) { Example.SelectedIndex = _example; return; }
        _example = Example.SelectedIndex;
        (ActionName.Text, Prompt.Text, Description.Text) = (next.Name, next.Prompt, next.Description);
    }

    private void EnableAdd() => Add.Enabled = !string.IsNullOrWhiteSpace(ActionName.Text) && !string.IsNullOrWhiteSpace(Prompt.Text);

    private void Save()
    {
        if (_add(ActionName.Text, Prompt.Text, Description.Text) is { } problem) { ShowProblem(problem); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    private static Label Words(string text, int above = 0) => new() { Text = text, AutoSize = true, Margin = new(0, above, 0, 4) };
    private static Label Note(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new(Wide, 0), ForeColor = SystemColors.GrayText, Margin = new(0, 6, 0, 0) };

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _ownedFont?.Dispose();
    }
}
