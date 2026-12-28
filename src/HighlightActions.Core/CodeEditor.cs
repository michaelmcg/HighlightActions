using System.Text;

namespace HighlightActions.Core;

/// <summary>What is special about Monaco, the editor inside VS Code, the apps made from it, and many websites.</summary>
public static class CodeEditor
{
    /// <summary>Where Chromium keeps the data that a web page adds to a copy.</summary>
    public const string CopyFormat = "Chromium Web Custom MIME Data Format";

    /// <summary>
    /// True for its input box. The box can hold a message in place of the text, or only the start and the end of a
    /// long selection. Ctrl+C gives the full selection.
    /// </summary>
    public static bool IsInputBox(string? className) =>
        className is not null && className.Split(' ').Any(c => c is "native-edit-context" or "inputarea");

    /// <summary>Visual Studio, and editors made with Scintilla such as Notepad++, add these when they copy a line without a selection.</summary>
    public static readonly string[] LineCopyFormats = ["VisualStudioEditorOperationsLineCutCopyClipboardTag", "MSDEVLineSelect"];

    /// <summary>True when the editor copied the whole line because nothing was selected.</summary>
    public static bool CopiedWithoutSelection(byte[]? data) =>
        data is not null && data.AsSpan().IndexOf(Encoding.Unicode.GetBytes("\"isFromEmptySelection\":true")) >= 0;
}
