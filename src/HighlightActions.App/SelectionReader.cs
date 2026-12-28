using System.Text;
using System.Windows.Automation;

namespace HighlightActions.App;

/// <summary>Asks the focused app what is selected, through the Windows accessibility API.</summary>
internal static class SelectionReader
{
    private sealed class Lane(int softLimit, int hardLimit, long cooldownMs)
    {
        private readonly Lock _gate = new();
        private readonly List<Task> _inFlight = [];
        private long _cooldownUntil;

        public async Task<SelectionReading> ReadAsync(int maxCharacters, int timeoutMs)
        {
            Task<SelectionReading> read;
            lock (_gate)
            {
                _inFlight.RemoveAll(t => t.IsCompleted);
                if (_inFlight.Count >= hardLimit) return default;
                // When an app does not answer, new calls stop for a short time and then start again.
                if (_inFlight.Count >= softLimit && Environment.TickCount64 < _cooldownUntil) return default;
                read = Task.Run(() => Read(maxCharacters));
                _inFlight.Add(read);
            }
            try { return await read.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)); }
            catch (TimeoutException)
            {
                lock (_gate)
                {
                    _inFlight.RemoveAll(t => t.IsCompleted);
                    if (_inFlight.Count >= softLimit) _cooldownUntil = Environment.TickCount64 + cooldownMs;
                }
                return default;
            }
        }
    }

    private static readonly Lane Background = new(softLimit: 1, hardLimit: 4, cooldownMs: 5_000);
    private static readonly Lane Foreground = new(softLimit: 2, hardLimit: 6, cooldownMs: 2_000);

    public static Task<SelectionReading> ReadAsync(int maxCharacters, int timeoutMs, bool background = false) =>
        (background ? Background : Foreground).ReadAsync(maxCharacters, timeoutMs);

    private static SelectionReading Read(int maxCharacters)
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null) return default;
            if (element.Current.IsPassword) return new(SelectionState.Protected);
            // Check this before reading the text. Replacing a selection that was read only in part would delete the rest.
            if (CodeEditor.IsInputBox(element.Current.ClassName)) return default;
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
            {
                var type = element.Current.ControlType;
                return type == ControlType.ListItem || type == ControlType.List || type == ControlType.TreeItem || type == ControlType.Tree
                    || type == ControlType.DataItem || type == ControlType.DataGrid ? new(SelectionState.NotText) : default;
            }
            var text = (TextPattern)pattern;
            // One more than the limit lets the caller see that the text is too long.
            var limit = maxCharacters + 1;
            var sb = new StringBuilder();
            foreach (var range in text.GetSelection())
            {
                var remaining = limit - sb.Length;
                if (remaining <= 0) break;
                var chunk = range.GetText(remaining);
                if (!string.IsNullOrEmpty(chunk)) sb.Append(chunk);
            }
            var selected = sb.ToString();
            if (!string.IsNullOrWhiteSpace(selected)) return new(SelectionState.Selected, selected);
            // Some editors expose an empty stand-in text box. Only trust "nothing selected" when the box has text.
            return text.DocumentRange.GetText(1).Length > 0 ? new(SelectionState.Empty) : default;
        }
        catch (Exception)
        {
            // Accessibility providers live in other apps and fail in many ways. All of them mean "unknown".
            return default;
        }
    }
}
