using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HighlightActions.Core;

public sealed record PasteAction(int Id, string Name);
public sealed record PasteProvider(string Name, string ServiceType, bool IsDefault);
/// <param name="Code">The error code of the tool, or null.</param>
public sealed record TransformResult(bool Success, string Text, string? Code = null);

/// <summary>Runs saved Advanced Paste actions through the command-line tool that ships with PowerToys.</summary>
public sealed class AdvancedPasteCli(string executable, string tempRoot)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>For the lists, which need no AI model. The app waits for them before it shows anything.</summary>
    public TimeSpan ListTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Only for tests that substitute a script for the PowerToys executable.</summary>
    public bool AllowScripts { get; init; }

    private sealed record ActionRow(string? Name, string? Kind, int? Id);
    private sealed record ProviderRow(string? Name, string? ServiceType, bool IsDefault);
    private sealed record Envelope(string? Status, string? Output, string? Message, string? Code);

    public static IReadOnlyList<PasteAction> ParseActions(string json)
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<ActionRow?[]>(json, Json) ?? [])
                .Where(a => a is { Kind: "custom", Id: not null })
                .Select(a => new PasteAction(a!.Id!.Value, a.Name ?? ""))];
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException("Advanced Paste returned invalid JSON for actions.", e);
        }
    }

    public static IReadOnlyList<PasteProvider> ParseProviders(string json)
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<ProviderRow?[]>(json, Json) ?? [])
                .Where(p => p is not null)
                .Select(p => new PasteProvider(p!.Name ?? "", p.ServiceType ?? "", p.IsDefault))];
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException("Advanced Paste returned invalid JSON for providers.", e);
        }
    }

    public static TransformResult ParseResult(int exitCode, string stdout, string stderr)
    {
        Envelope? envelope = null;
        foreach (var candidate in new[] { stdout, stderr })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                envelope = JsonSerializer.Deserialize<Envelope>(candidate, Json);
                if (envelope is not null) break;
            }
            catch (JsonException) { }
        }

        if (exitCode == 0 && envelope is { Status: "success", Output: { } output })
            return string.IsNullOrWhiteSpace(output)
                ? new(false, "The model returned an empty answer.", "empty_answer")
                : new(true, output);
        return new(false, string.IsNullOrWhiteSpace(envelope?.Message)
            ? $"Advanced Paste failed (exit code {exitCode})."
            : envelope.Message, envelope?.Code ?? $"exit_code_{exitCode}");
    }

    public async Task<IReadOnlyList<PasteAction>> ListActionsAsync(CancellationToken ct) =>
        ParseActions(await ListAsync("actions", ct));

    public async Task<IReadOnlyList<PasteProvider>> ListProvidersAsync(CancellationToken ct) =>
        ParseProviders(await ListAsync("providers", ct));

    public static string[] ActionArguments(int actionId) =>
        ["--custom-action", actionId.ToString(System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>One "--prompt=..." argument: a separate one that starts with "-" or "@" would be read as an option or a file.</summary>
    public static string[] PromptArguments(string prompt) => ["--action", "paste-with-ai", "--prompt=" + prompt];

    public static string[] FormatArguments(PasteFormat format) => ["--action", format switch
    {
        PasteFormat.Json => "json",
        PasteFormat.Markdown => "markdown",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    }];

    public Task<TransformResult> TransformAsync(int actionId, string text, CancellationToken ct) =>
        TransformAsync(ActionArguments(actionId), text, ct);

    public async Task<TransformResult> TransformAsync(string[] what, string text, CancellationToken ct)
    {
        var folder = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "in.txt");
            await File.WriteAllTextAsync(input, text, new UTF8Encoding(false), ct);
            // Name both input and output: the tool uses the clipboard for whichever one is left out.
            var (code, stdout, stderr) = await RunAsync(
                ["transform", .. what, "--input", input, "--output", Path.Combine(folder, "out.txt"), "--json"], ct);
            return ParseResult(code, stdout, stderr);
        }
        finally
        {
            // These files hold the user's text.
            TryDelete(folder);
        }
    }

    public static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task<string> ListAsync(string what, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ListTimeout);
        int code; string stdout, stderr;
        try { (code, stdout, stderr) = await RunAsync([what, "list", "--json"], limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new TimeoutException($"PowerToys Advanced Paste did not answer within {ListTimeout.TotalSeconds:0} seconds. Try again, or restart PowerToys."); }
        return code == 0 ? stdout : throw new InvalidOperationException(ParseResult(code, stdout, stderr).Text);
    }

    private async Task<(int, string, string)> RunAsync(string[] args, CancellationToken ct)
    {
        if (!AllowScripts && !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The Advanced Paste tool must be an .exe executable.");
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable, args)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start Advanced Paste.");
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct);
            // Another program that the tool started can keep these open after the tool ends.
            await Task.WhenAll(stdout, stderr).WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            // Wait, so the temporary files are free to delete.
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            // Observe any faults on abandoned pipe reads after process disposal.
            _ = stdout.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            _ = stderr.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }
        return (process.ExitCode, await stdout, await stderr);
    }
}
