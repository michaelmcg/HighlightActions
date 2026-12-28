namespace HighlightActions.Core;

public static class PowerToysLocator
{
    public const string RelativePath = @"WinUI3Apps\PowerToys.AdvancedPaste.Cli.exe";

    /// <summary>Finds the Advanced Paste tool. A path set by the user wins, and is not silently replaced when it is wrong.</summary>
    public static string? Find(string? overridePath, IEnumerable<string?> installFolders, Func<string, bool> exists)
    {
        var cleanedOverride = ExpandAndTrim(overridePath);
        if (cleanedOverride.Length > 0)
            return Path.IsPathFullyQualified(cleanedOverride)
                && cleanedOverride.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && exists(cleanedOverride) ? cleanedOverride : null;
        return installFolders.Select(FullPath).OfType<string>()
            .Select(f => Path.Combine(f, RelativePath)).FirstOrDefault(exists);
    }

    /// <summary>Expands a typed path. Null unless it is complete: a relative one could start a different file depending on the current folder.</summary>
    public static string? FullPath(string? text)
    {
        var path = ExpandAndTrim(text);
        return Path.IsPathFullyQualified(path) ? path : null;
    }

    private static string ExpandAndTrim(string? text)
    {
        var s = Environment.ExpandEnvironmentVariables(text ?? "");
        int start = 0, end = s.Length;
        while (start < end && (char.IsWhiteSpace(s[start]) || s[start] == '"')) start++;
        while (end > start && (char.IsWhiteSpace(s[end - 1]) || s[end - 1] == '"')) end--;
        return s[start..end];
    }
}
