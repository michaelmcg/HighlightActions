using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace HighlightActions.Core;

/// <summary>The Advanced Paste conversions that need no AI model.</summary>
public enum PasteFormat { Json, Markdown, TextFile, HtmlFile }

public static partial class PasteFormats
{
    public static readonly IReadOnlyList<PasteFormat> All = Enum.GetValues<PasteFormat>();

    public static string Name(PasteFormat format) => format switch
    {
        PasteFormat.Json => "Paste as JSON",
        PasteFormat.Markdown => "Paste as Markdown",
        PasteFormat.TextFile => "Paste as .txt file",
        _ => "Paste as .html file",
    };

    /// <summary>The name in the settings file.</summary>
    public static string Key(PasteFormat format) => format switch
    {
        PasteFormat.Json => "json",
        PasteFormat.Markdown => "markdown",
        PasteFormat.TextFile => "txt",
        _ => "html",
    };

    /// <summary>For a row of buttons under "Paste as".</summary>
    public static string ShortName(PasteFormat format) => format switch
    {
        PasteFormat.Json => "JSON",
        PasteFormat.Markdown => "Markdown",
        PasteFormat.TextFile => ".txt",
        _ => ".html",
    };

    /// <summary>These start from the formatted text, which only a copy in the source app gives.</summary>
    public static bool NeedsHtml(PasteFormat format) => format is PasteFormat.Markdown or PasteFormat.HtmlFile;

    /// <summary>The selected part of the clipboard's "HTML Format", which is UTF-8 with byte offsets in a header. Null when it is not valid.</summary>
    public static string? HtmlFragment(byte[] data)
    {
        var header = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 1024));
        if (Offset(header, "StartFragment:") is not { } start || Offset(header, "EndFragment:") is not { } end) return null;
        if (start <= 0 || end <= start || end > data.Length) return null;
        var html = Encoding.UTF8.GetString(data, start, end - start).Trim('\0');
        if (string.IsNullOrWhiteSpace(html)) return null;
        // Excel starts the fragment inside the table. Without the table, the cells would run together.
        return TablePart().IsMatch(html) ? $"<table>{html}</table>" : html;
    }

    [GeneratedRegex(@"^\s*(<!--.*?-->\s*)*<(col|colgroup|thead|tbody|tfoot|tr|td|th)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex TablePart();

    private static int? Offset(string header, string name)
    {
        var at = header.IndexOf(name, StringComparison.Ordinal);
        if (at < 0) return null;
        at += name.Length;
        var end = at;
        while (end < header.Length && char.IsAsciiDigit(header[end])) end++;
        return int.TryParse(header.AsSpan(at, end - at), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>True for HTML source code, for example from a text editor.</summary>
    public static bool LooksLikeHtml(string text) => HtmlElement().IsMatch(text);

    // Not every tag: "a < b" and "<name>" are common in plain text.
    [GeneratedRegex(@"</(html|body|div|p|span|a|b|i|strong|em|h[1-6]|ul|ol|li|table|tr|td|th|pre|code|blockquote)\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlElement();

    // Code editors and code samples on web pages color their text with these alone.
    [GeneratedRegex(@"<(?!/|!|(html|head|body|meta|style|div|span|p|br|pre|code|font)\b)[a-z]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Formatting();

    [GeneratedRegex(@"<(h[1-6]|ul|ol|a)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Structure();

    /// <summary>
    /// The HTML to turn into Markdown, or null when there is only plain text. Highlighted HTML code is used as it is,
    /// because its formatted version only shows the code in color, with the tags as text.
    /// </summary>
    public static string? MarkdownInput(string text, string? html)
    {
        var isCode = LooksLikeHtml(text) && (html is null || !Formatting().IsMatch(html) || text.TrimStart().StartsWith('<') && !Structure().IsMatch(html));
        if ((isCode ? text : html) is not { } input) return null;
        return input.Contains("<html", StringComparison.OrdinalIgnoreCase) ? input : $"<html><body>{input}</body></html>";
    }

    // A copied page can contain scripts, and online pictures that tell their owner when someone opens the file. This turns both off.
    private const string Policy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'";

    // A meta tag could still send the reader to another page.
    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Meta();

    /// <summary>A page that names its character set, because browsers may otherwise misread accented letters.</summary>
    /// <param name="html">The formatted selection, or null when the app gave only plain text.</param>
    public static string HtmlPage(string? html, string text)
    {
        var body = html is not null ? Meta().Replace(html, "") : $"<p style=\"white-space: pre-wrap\">{WebUtility.HtmlEncode(text)}</p>";
        return $"<!DOCTYPE html>\r\n<html>\r\n<head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"{Policy}\"><title>Highlighted text</title></head>\r\n<body>\r\n{body}\r\n</body>\r\n</html>\r\n";
    }
}
