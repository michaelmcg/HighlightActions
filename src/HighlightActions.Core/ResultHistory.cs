namespace HighlightActions.Core;

public sealed record HistoryEntry(string Title, string Text, DateTime When)
{
    /// <summary>The start of the text on one line.</summary>
    public string Preview(int length)
    {
        var start = string.Join(' ', Text[..Math.Min(Text.Length, length * 4)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (start.Length <= length) return start;
        // Half of an emoji would show as a box.
        return start[..(char.IsHighSurrogate(start[length - 1]) ? length - 1 : length)] + "\u2026";
    }
}

/// <summary>The latest results, newest first. They are only in memory, so closing the app deletes them.</summary>
public sealed class ResultHistory
{
    public const int MaxEntries = 20, MaxCharacters = 5_000_000;
    private readonly List<HistoryEntry> _entries = [];

    public IReadOnlyList<HistoryEntry> Entries => [.. _entries];

    public void Add(string title, string text, DateTime when)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxCharacters) return;
        _entries.RemoveAll(e => e.Title == title && e.Text == text);
        _entries.Insert(0, new(title, text, when));
        while (_entries.Count > MaxEntries || _entries.Sum(e => (long)e.Text.Length) > MaxCharacters) _entries.RemoveAt(_entries.Count - 1);
    }

    public void Clear() => _entries.Clear();
}
