using System.Text.Encodings.Web;
using System.Text.Json;

namespace HighlightActions.Core;

public sealed class AppSettings
{
    public bool Paused { get; set; }
    /// <summary>Empty turns the hotkey off.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+Space";
    /// <summary>Also offer the icon after Ctrl+A.</summary>
    public bool ShowAfterSelectAll { get; set; } = true;
    /// <summary>Sparkle, Wand, Pencil, Bolt or Picture. Empty means Picture when there is one, otherwise Sparkle.</summary>
    public string IconStyle { get; set; } = "";
    /// <summary>The user's own picture: a file name next to this file, or a full path.</summary>
    public string IconImage { get; set; } = "";
    /// <summary>"#RRGGBB" for the built-in icons. Empty follows the Windows accent color.</summary>
    public string IconColor { get; set; } = "";
    /// <summary>Remember the latest results until the app closes. They are never written to disk.</summary>
    public bool KeepHistory { get; set; } = true;
    public int IconVisibleMs { get; set; } = 2500;
    public int TimeoutSeconds { get; set; } = 300;
    public int MaxCharacters { get; set; } = 100_000;
    /// <summary>Only for a PowerToys install that is not found automatically. May contain environment variables.</summary>
    public string AdvancedPasteCliPath { get; set; } = "";
    /// <summary>Process names without ".exe". Terminals are here because Ctrl+C can stop a running command.</summary>
    public List<string> ExcludedApps { get; set; } =
    [
        "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "wezterm-gui", "alacritty", "mintty",
        "putty", "kitty", "tabby", "hyper", "ConEmu", "ConEmu64", "mstsc", "msrdc", "vmconnect", "vmware", "vmware-vmx",
        "VirtualBoxVM",
    ];

    /// <summary>What the list leaves out: IDs of PowerToys actions, "prompt", "json", "markdown", "txt" or "html". Anything new is shown.</summary>
    public List<string> HiddenActions { get; set; } = [];

    /// <summary>The IDs of PowerToys actions in the user's order. Empty follows PowerToys.</summary>
    public List<string> ActionOrder { get; set; } = [];

    /// <summary>Puts the actions in the user's order. Actions without a place, such as new ones, come last.</summary>
    public IReadOnlyList<PasteAction> Arrange(IReadOnlyList<PasteAction> actions) =>
        [.. actions.OrderBy(a => ActionOrder.IndexOf(Key(a)) is var place and >= 0 ? place : int.MaxValue)];

    public const string PromptKey = "prompt";
    public static string Key(PasteAction action) => action.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public bool IsHidden(string key) => HiddenActions.Contains(key, StringComparer.OrdinalIgnoreCase);

    public bool IsExcluded(string processName) => ExcludedApps.Any(a =>
    {
        if (string.IsNullOrWhiteSpace(a)) return false;
        var trimmed = a.Trim();
        var name = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
        return string.Equals(name, processName, StringComparison.OrdinalIgnoreCase);
    });

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load(string path) => Load(path, out _);

    /// <param name="mustRead">Throws when the file is there but cannot be read, so that defaults are not saved over it.</param>
    public static AppSettings Load(string path, out bool invalid, bool mustRead = false)
    {
        invalid = false;
        if (!File.Exists(path)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new();
            s.IconVisibleMs = Math.Clamp(s.IconVisibleMs, 500, 30_000);
            s.TimeoutSeconds = Math.Clamp(s.TimeoutSeconds, 5, 3600);
            s.MaxCharacters = Math.Clamp(s.MaxCharacters, 100, 16_000_000);
            // A file edited by hand can hold null for any of these.
            s.Hotkey ??= "";
            s.IconStyle ??= "";
            s.IconImage ??= "";
            s.IconColor ??= "";
            s.AdvancedPasteCliPath ??= "";
            // Preserve default exclusions when JSON explicitly contains "ExcludedApps": null; [] clears them.
            s.ExcludedApps = s.ExcludedApps is null
                ? new AppSettings().ExcludedApps
                : [.. s.ExcludedApps.Where(a => !string.IsNullOrWhiteSpace(a))];
            s.ActionOrder = [.. (s.ActionOrder ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())];
            s.HiddenActions = [.. (s.HiddenActions ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())];
            return s;
        }
        catch (JsonException)
        {
            // Keep the file the user was editing instead of overwriting it with defaults later.
            try { File.Copy(path, path + ".invalid", true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            invalid = true;
            return new();
        }
        catch (Exception e) when (!mustRead && (e is IOException or UnauthorizedAccessException))
        {
            return new();
        }
    }

    public void Save(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir)
            Directory.CreateDirectory(dir);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, path, true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
