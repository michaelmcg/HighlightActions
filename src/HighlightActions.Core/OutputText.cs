namespace HighlightActions.Core;

/// <summary>Makes model output fit where the original text came from.</summary>
public static class OutputText
{
    public static string MatchLineEndings(string original, string output)
    {
        var lf = output.Replace("\r\n", "\n").Replace('\r', '\n');
        var unixStyle = original.Contains('\n') && !original.Contains('\r');
        return unixStyle ? lf : lf.Replace("\n", "\r\n");
    }

    /// <summary>For replacing in place: also keeps the whitespace around the selection, which models tend to drop.</summary>
    public static string ForReplacement(string original, string output)
    {
        var body = original.Trim();
        if (body.Length == 0) return MatchLineEndings(original, output);
        var start = original.IndexOf(body, StringComparison.Ordinal);
        return original[..start] + MatchLineEndings(original, output.Trim()) + original[(start + body.Length)..];
    }

    public static bool SameText(string a, string b) => Canonical(a) == Canonical(b);

    private static string Canonical(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
}
