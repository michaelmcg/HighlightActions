using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HighlightActions.Core;

/// <summary>Explains why an action failed. The PowerToys tool often says only that it could not be completed.</summary>
/// <param name="Message">What went wrong, in one sentence.</param>
/// <param name="Advice">What the user can check, or null.</param>
public sealed partial record Failure(string Message, string? Advice)
{
    private const string InPowerToys = "PowerToys Settings > Advanced Paste";

    // An address in the message means that there was no connection. The words around it are in the language of Windows.
    [GeneratedRegex(@"\((?<at>[\w.\-]+:\d{1,5}|\[[0-9a-fA-F:.%]+\]:\d{1,5})\)", RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    [GeneratedRegex(@"\b(?:Status|HTTP|Status code|StatusCode)\b\D{0,60}(?<code>[45]\d\d)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpStatus();

    /// <param name="message">The message of the PowerToys tool.</param>
    /// <param name="code">The error code of the tool, such as "transformation_error".</param>
    /// <param name="reason">What PowerToys wrote in its log, or null.</param>
    public static Failure Explain(string message, string? code, string? reason)
    {
        if (reason is not null && HttpStatus().Match(reason) is { Success: true } http)
            return int.Parse(http.Groups["code"].Value, CultureInfo.InvariantCulture) switch
            {
                401 or 403 => new("The AI service refused access.", $"Check the API key of the model in {InPowerToys}."),
                404 => new("The AI service did not find the model.", $"Check the model name and the address in {InPowerToys}."),
                429 => new("The AI service has reached a limit.", "You may have sent too many requests or used up your quota. Wait a moment and try again."),
                413 => new("The text is too long for the AI service.", "Try less text."),
                // Some services also answer 400 to a wrong API key or an unknown model.
                400 or 422 => new("The AI service did not accept the request.", $"Check the API key and the model name in {InPowerToys}. If other actions work, try less text."),
                var status and >= 500 => new($"The AI service has a problem (error {status}).", "The model may still be loading. Wait a moment and try again."),
                var status => new($"The AI service gave error {status}.", $"Check the model in {InPowerToys}."),
            };
        if (reason is not null && Address().Match(reason) is { Success: true } address)
            return new("Could not connect to the AI model.", $"Nothing answers at {address.Groups["at"].Value}. Check that the model's server is running, and that the address in {InPowerToys} is right.");
        if (code == "empty_answer") return new(message, "Try again, or try another model. Some models use up their limit before they answer.");
        if (code == "action_unavailable") return new(message, $"Check the model in {InPowerToys}.");
        return new(message, code == "transformation_error" ? $"Check that the model works in {InPowerToys}." : null);
    }

    public static Failure NoAnswer(int seconds) =>
        new($"No answer after {seconds} seconds.", "The model may be busy or still loading. You can allow more time in Settings > Advanced.");
}

/// <summary>Reads why an action failed from the log of the PowerToys tool.</summary>
public static partial class PowerToysLog
{
    private const int MaxBytes = 256 * 1024;

    [GeneratedRegex(@"^\[(?<time>\d\d:\d\d:\d\d(?:\.\d{1,7})?)\] \[(?<level>\w+)\]", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Entry();

    [GeneratedRegex(@"^(?<type>[A-Za-z_][\w.+`]*) \(-?\d+\): (?<message>.*?)(?=^Inner exception:|^Stack trace:|\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Error();

    /// <summary>The first error since <paramref name="started"/>, or null when there is none or the log looks different.</summary>
    public static (string Type, string Message)? Reason(string folder, DateTime started)
    {
        try
        {
            var file = new DirectoryInfo(folder).EnumerateFiles("*.log", SearchOption.AllDirectories).MaxBy(f => f.LastWriteTimeUtc);
            // The time of the last write can lag a little.
            if (file is null || file.LastWriteTimeUtc < started.ToUniversalTime().AddSeconds(-2)) return null;
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(-Math.Min(MaxBytes, stream.Length), SeekOrigin.End);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return Find(reader.ReadToEnd(), started.TimeOfDay);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static (string Type, string Message)? Find(string log, TimeSpan started)
    {
        var entries = Entry().Matches(log);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Groups["level"].Value != "Error") continue;
            if (!TimeSpan.TryParse(entries[i].Groups["time"].Value, CultureInfo.InvariantCulture, out var time) || time < started) continue;
            var end = i + 1 < entries.Count ? entries[i + 1].Index : log.Length;
            // The innermost error comes last, and says the most.
            if (Error().Matches(log[entries[i].Index..end].ReplaceLineEndings("\n")).LastOrDefault() is { } error)
                return (error.Groups["type"].Value, error.Groups["message"].Value.Trim());
        }
        return null;
    }
}
