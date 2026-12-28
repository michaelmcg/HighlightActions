using System.Diagnostics;
using HighlightActions.Core;
namespace HighlightActions.Core.Tests;

/// <summary>Uses small scripts in place of the PowerToys tool.</summary>
public sealed class ToolTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("HighlightActionsTest-").FullName;

    private AdvancedPasteCli Tool(string script, double listSeconds = 20, bool allowScripts = true)
    {
        var path = Path.Combine(_folder, "tool.cmd");
        File.WriteAllText(path, "@echo off\r\n" + script);
        return new(path, _folder) { ListTimeout = TimeSpan.FromSeconds(listSeconds), AllowScripts = allowScripts };
    }

    [Fact]
    public async Task Rejects_script_by_default()
    {
        var cli = Tool("echo []", allowScripts: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cli.ListActionsAsync(default));
    }

    [Fact]
    public async Task Pre_canceled_tool_does_not_start_process()
    {
        var marker = Path.Combine(_folder, "ran.txt");
        var cli = Tool($"echo ran>\"{marker}\"\r\necho []");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cli.ListActionsAsync(new CancellationToken(true)));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task List_gives_up_on_a_stuck_tool()
    {
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => Tool("ping -n 12 127.0.0.1 >nul\r\necho []", listSeconds: 1).ListActionsAsync(default));
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.9, 8);
    }

    [Fact]
    public async Task List_still_works_and_reports_a_cancel_as_a_cancel()
    {
        Assert.Empty(await Tool("echo []").ListActionsAsync(default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Tool("echo []").ListActionsAsync(new CancellationToken(true)));
    }

    [Fact]
    public async Task Action_keeps_its_time_limit_when_the_tool_leaves_a_program_running()
    {
        var clock = Stopwatch.StartNew();
        using var limit = new CancellationTokenSource(1500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Tool("start /b ping -n 12 127.0.0.1\r\necho {}").TransformAsync(1, "x", limit.Token));
        Assert.InRange(clock.Elapsed.TotalSeconds, 1, 8);
    }

    [Fact]
    public void Settings_with_null_values_load()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """{"Hotkey":null,"IconStyle":null,"IconImage":null,"IconColor":null,"AdvancedPasteCliPath":null,"ExcludedApps":[null,"","cmd"]}""");
        var s = AppSettings.Load(path, out var invalid);
        Assert.False(invalid);
        Assert.Equal(("", "", "", "", ""), (s.Hotkey, s.IconStyle, s.IconImage, s.IconColor, s.AdvancedPasteCliPath));
        Assert.Equal(["cmd"], s.ExcludedApps);
        Assert.False(s.IsExcluded("notepad"));
    }

    public void Dispose() => AdvancedPasteCli.TryDelete(_folder);
}
