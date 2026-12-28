namespace HighlightActions.Core;

public enum SelectionState
{
    /// <summary>The app does not say. Judge by the gesture instead.</summary>
    Unknown,
    /// <summary>The focus is on a list, tree or grid item, such as a file.</summary>
    NotText,
    Empty,
    Selected,
    /// <summary>A password field. Never read it.</summary>
    Protected,
}

public readonly record struct SelectionReading(SelectionState State, string? Content = null)
{
    /// <summary>Never null, also for a default reading.</summary>
    public string Text => Content ?? "";
}

public static class SelectionPolicy
{
    /// <summary>
    /// Whether to offer the icon. Without a text cursor, only a selection that just changed counts: the old one is still
    /// there when the user drags a scroll bar or a title bar.
    /// </summary>
    public static bool ShouldOffer(SelectionState state, bool textCursor, bool changed) => state switch
    {
        SelectionState.Selected => textCursor || changed,
        SelectionState.Unknown or SelectionState.NotText => textCursor,
        _ => false,
    };

    /// <summary>Ctrl+A is deliberate, so an app that does not report its selection still gets the icon. Selecting all files does not.</summary>
    public static bool ShouldOfferAfterSelectAll(SelectionState state) => state is SelectionState.Selected or SelectionState.Unknown;
}
