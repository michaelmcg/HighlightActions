using System.Reflection;

namespace HighlightActions.App;

/// <summary>What the About tab shows. The version, the website and the project page are set in Directory.Build.props.</summary>
internal static class AppInfo
{
    public const string Name = "Highlight Actions";
    public static string Version => typeof(AppInfo).Assembly.GetName().Version!.ToString(3);

    public static string Publisher => typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";

    /// <summary>Null when the build has no website, or when it is not a web address.</summary>
    public static string? WebsiteUrl { get; } = WebAddress(Metadata("WebsiteUrl"));

    /// <summary>Null when the build has no project page, or when it is not a web address.</summary>
    public static string? ProjectUrl { get; } = WebAddress(Metadata("ProjectUrl"));

    private static string? Metadata(string key) =>
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    internal static string? WebAddress(string? text) => Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;
}
