using HighlightActions.Core;

namespace HighlightActions.Core.Tests;

public class FailureTests
{
    private const string General = "The transformation could not be completed.";

    // Written by PowerToys 0.103 when the model's server was not running.
    private const string Log = """
        [06:01:44.5331355] [Warning] Program.cs::WriteError::614
            Advanced Paste CLI error: invalid_action.
        [06:02:09.0911102] [Error] CustomActionTransformService.cs::TransformAsync::118
            CustomActionTransformService.TransformAsync failed
        System.AggregateException (-2146233088): Retry failed after 4 tries. (No connection could be made. (127.0.0.1:8081))
        Inner exception: 
        Azure.RequestFailedException (-2146233088): No connection could be made because the target machine actively refused it. (127.0.0.1:8081)
        Stack trace: 
           at Azure.Core.Pipeline.RetryPolicy.ProcessAsync(HttpMessage message)
        [06:02:09.0967168] [Error] Program.cs::RunAsync::487
            Advanced Paste transformation failed.
        AdvancedPaste.Models.PasteActionException (-2146233088): An error occurred during the paste operation
        Stack trace: 
           at X
        """;

    [Fact]
    public void Log_gives_the_innermost_error_of_this_run()
    {
        var reason = PowerToysLog.Find(Log, new(6, 1, 50));
        Assert.Equal(("Azure.RequestFailedException", "No connection could be made because the target machine actively refused it. (127.0.0.1:8081)"), reason);
        Assert.Equal("AdvancedPaste.Models.PasteActionException", PowerToysLog.Find(Log, new(0, 6, 2, 9, 95))?.Type);
        Assert.Null(PowerToysLog.Find(Log, new(6, 3, 0)));
        Assert.Null(PowerToysLog.Find("something else", default));
        Assert.Null(PowerToysLog.Reason(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), DateTime.Now));
    }

    [Theory]
    [InlineData("Es konnte keine Verbindung hergestellt werden. (localhost:11434)", "Could not connect", "localhost:11434")]
    [InlineData("Refused ([::1]:8081)", "Could not connect", "[::1]:8081")]
    [InlineData("Service request failed.\nStatus: 401 (Unauthorized)", "refused access", "API key")]
    [InlineData("HTTP 404 (not_found: x)\n\nmodel", "did not find the model", "model name")]
    [InlineData("Response status code does not indicate success: 429 (Too Many Requests).", "limit", "quota")]
    [InlineData("Response status code does not indicate success: 400 (Bad Request).", "did not accept", "API key")]
    [InlineData("Status: 413 (Content Too Large)", "too long", "less text")]
    [InlineData("Status: 503 (Service Unavailable)", "error 503", "loading")]
    public void Explain_says_what_to_check(string reason, string message, string advice)
    {
        var why = Failure.Explain(General, "transformation_error", reason);
        Assert.Contains(message, why.Message);
        Assert.Contains(advice, why.Advice);
    }

    [Fact]
    public void Explain_keeps_the_message_when_the_reason_is_not_known()
    {
        Assert.Equal(General, Failure.Explain(General, "transformation_error", null).Message);
        Assert.Equal(General, Failure.Explain(General, "transformation_error", "Something (else) at 10:30").Message);
        Assert.Equal(new("Too long.", null), Failure.Explain("Too long.", "input_too_large", null));
    }
}
