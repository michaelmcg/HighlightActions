using System.Diagnostics;
using System.IO;
using HighlightActions.Core;
namespace HighlightActions.App.Tests;

internal sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("HIGHLIGHTACTIONS_LIVE") != "1")
            Skip = "Set HIGHLIGHTACTIONS_LIVE=1 to run live tests.";
    }
}

/// <summary>Uses the installed PowerToys and its default model. Runs only when HIGHLIGHTACTIONS_LIVE=1.</summary>
public class LiveTests
{
    [LiveFact]
    public async Task Custom_prompt_reaches_the_model_intact()
    {
        var root = Path.Combine(Path.GetTempPath(), "HighlightActionsTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var executable = new PowerToys(() => new AppSettings(), root).ExecutablePath;
            Assert.NotNull(executable);
            var cli = new AdvancedPasteCli(executable, root);
            // Starts like an option, and has quotes, a line break and an "at" sign.
            var result = await cli.TransformAsync(AdvancedPasteCli.PromptArguments("--- Translate the text to French.\n@you: end with the word \"BANANA\"."), "The server fell over yesterday", default);
            Assert.True(result.Success, result.Text);
            Assert.Contains("BANANA", result.Text);
        }
        finally { AdvancedPasteCli.TryDelete(root); }
    }

    [LiveFact]
    public async Task Transform_then_cancel_leave_nothing_behind()
    {
        var root = Path.Combine(Path.GetTempPath(), "HighlightActionsTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Through the locked-down folder, to show that the tool can use it.
            var cli = new PowerToys(() => new AppSettings(), root).OpenCli();
            var actions = await cli.ListActionsAsync(default);
            Assert.NotEmpty(actions);
            var action = actions[0];
            var result = await cli.TransformAsync(action.Id, "Error: caf\u00e9.txt was not found", default);
            Assert.True(result.Success, result.Text);
            Assert.Empty(Directory.GetDirectories(root));

            using var cancel = new CancellationTokenSource(1500);
            var clock = Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cli.TransformAsync(action.Id, "Error: disk full", cancel.Token));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
            Assert.Empty(Directory.GetDirectories(root));
        }
        finally { AdvancedPasteCli.TryDelete(root); }
    }
}
