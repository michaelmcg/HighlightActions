using System.Text;
using HighlightActions.Core;
namespace HighlightActions.Core.Tests;

public class PasteFormatTests
{
    [Fact]
    public void MarkdownInput_uses_highlighted_code_and_otherwise_the_formatting()
    {
        const string code = """<b>Paste</b> <i>as</i> <a href="https://example.com">Markdown</a>""";
        const string colored = """<div style="color:#ccc"><span>&lt;b&gt;</span><span>Paste</span><span>&lt;/b&gt;</span><br></div>""";
        static string Page(string body) => $"<html><body>{body}</body></html>";
        Assert.Equal(Page(code), PasteFormats.MarkdownInput(code, null));
        Assert.Equal(Page(code), PasteFormats.MarkdownInput(code, colored));
        Assert.Equal(Page("see " + code), PasteFormats.MarkdownInput("see " + code, colored));
        // An article that mentions a tag keeps its own formatting.
        const string article = "<h2>Tags</h2><p>Close it with <code>&lt;/b&gt;</code></p>";
        Assert.Equal(Page(article), PasteFormats.MarkdownInput("Tags Close it with </b>", article));
        Assert.Equal(Page("<b>Hi</b>"), PasteFormats.MarkdownInput("Hi", "<b>Hi</b>"));
        Assert.Equal(Page(code), PasteFormats.MarkdownInput(Page(code), colored));
        Assert.Null(PasteFormats.MarkdownInput("a < b", null));
        // A page about a tag can start with that tag.
        const string about = "<h1>&lt;b&gt;: The Bring Attention To element</h1><p>Close it with &lt;/b&gt;</p>";
        Assert.Equal(Page(about), PasteFormats.MarkdownInput("<b>: The Bring Attention To element Close it with </b>", about));
    }

    [Fact]
    public void HtmlFragment_keeps_the_table_of_excel_cells()
    {
        Assert.Equal("<table> <col width=64><tr><td>A</td></tr></table>", PasteFormats.HtmlFragment(ClipboardHtml(" <col width=64><tr><td>A</td></tr>")));
        Assert.Equal("<table><TR><td>A</td></TR></table>", PasteFormats.HtmlFragment(ClipboardHtml("<TR><td>A</td></TR>")));
        Assert.Equal("<table><tr></tr></table>", PasteFormats.HtmlFragment(ClipboardHtml("<table><tr></tr></table>")));
        Assert.Equal("<track>x", PasteFormats.HtmlFragment(ClipboardHtml("<track>x")));
    }

    [Fact]
    public void HtmlPage_turns_off_scripts_and_online_pictures()
    {
        var page = PasteFormats.HtmlPage("<meta http-equiv=\"refresh\" content=\"0;url=https://example.com\"><b>x</b><script>1</script>", "x");
        Assert.Contains("default-src 'none'", page);
        Assert.True(page.IndexOf("Content-Security-Policy", StringComparison.Ordinal) < page.IndexOf("<script>", StringComparison.Ordinal));
        Assert.DoesNotContain("refresh", page);
        Assert.Contains("<b>x</b>", page);
    }

    private static byte[] ClipboardHtml(string fragment, int startShift = 0, int endShift = 0)
    {
        const string before = "<html><body><!--StartFragment-->", after = "<!--EndFragment--></body></html>";
        var header = "Version:0.9\r\nStartHTML:{0:D9}\r\nEndHTML:{1:D9}\r\nStartFragment:{2:D9}\r\nEndFragment:{3:D9}\r\n";
        var length = string.Format(header, 0, 0, 0, 0).Length;
        var start = length + before.Length;
        var end = start + Encoding.UTF8.GetByteCount(fragment);
        return Encoding.UTF8.GetBytes(string.Format(header, length, end + after.Length, start + startShift, end + endShift) + before + fragment + after + "\0");
    }

    [Fact]
    public void Fragment_uses_byte_offsets() =>
        Assert.Equal("<b>café 日本</b>", PasteFormats.HtmlFragment(ClipboardHtml("<b>café 日本</b>")));

    [Fact]
    public void Invalid_fragments_are_refused()
    {
        Assert.Null(PasteFormats.HtmlFragment([]));
        Assert.Null(PasteFormats.HtmlFragment(Encoding.UTF8.GetBytes("<b>no header</b>")));
        Assert.Null(PasteFormats.HtmlFragment(Encoding.UTF8.GetBytes("StartFragment:99999999999999\r\nEndFragment:5")));
        Assert.Null(PasteFormats.HtmlFragment(Encoding.UTF8.GetBytes("StartFragment:-5\r\nEndFragment:5")));
        Assert.Null(PasteFormats.HtmlFragment(ClipboardHtml("x", endShift: 5000)));
        Assert.Null(PasteFormats.HtmlFragment(ClipboardHtml("text", startShift: 10)));
        Assert.Null(PasteFormats.HtmlFragment(ClipboardHtml("  ")));
    }

    [Fact]
    public void Page_names_its_character_set_and_escapes_plain_text()
    {
        Assert.Contains("<meta charset=\"utf-8\">", PasteFormats.HtmlPage("<b>é</b>", "é"));
        Assert.Contains("<b>é</b>", PasteFormats.HtmlPage("<b>é</b>", "é"));
        var plain = PasteFormats.HtmlPage(null, "a < b\r\n<script>");
        Assert.Contains("a &lt; b\r\n&lt;script&gt;", plain);
        Assert.DoesNotContain("<script>", plain);
    }

    [Fact]
    public void Html_source_is_told_apart_from_plain_text()
    {
        Assert.True(PasteFormats.LooksLikeHtml("<p class=\"x\">Hi</P >"));
        foreach (var plain in new[] { "just plain\ntext", "a < b and c > d", "Hello <name>", "List<int> x;" }) Assert.False(PasteFormats.LooksLikeHtml(plain));
    }

    [Fact]
    public void Every_format_has_a_name_and_only_text_formats_use_the_tool()
    {
        Assert.Equal(["Paste as JSON", "Paste as Markdown", "Paste as .txt file", "Paste as .html file"], PasteFormats.All.Select(PasteFormats.Name));
        Assert.Equal(["--action", "json"], AdvancedPasteCli.FormatArguments(PasteFormat.Json));
        Assert.Equal(["--action", "markdown"], AdvancedPasteCli.FormatArguments(PasteFormat.Markdown));
        Assert.Throws<ArgumentOutOfRangeException>(() => AdvancedPasteCli.FormatArguments(PasteFormat.TextFile));
    }
}
