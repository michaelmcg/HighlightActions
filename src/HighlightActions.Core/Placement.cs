namespace HighlightActions.Core;

public readonly record struct Area(int Left, int Top, int Right, int Bottom);

public static class Placement
{
    /// <summary>Puts a side menu to the right of its parent, or to the left when there is no room.</summary>
    /// <param name="top">Where the menu item is that opened it.</param>
    public static (int Left, int Top) Beside(int parentLeft, int parentRight, int top, int width, int height, int gap, Area work)
    {
        var left = parentRight + gap + width <= work.Right ? parentRight + gap
            : parentLeft - gap - width >= work.Left ? parentLeft - gap - width
            : work.Right - width;
        return (Math.Max(work.Left, left), Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height)));
    }

    /// <summary>Puts a window below and right of the pointer, inside the work area, and above the pointer when there is no room below.</summary>
    public static (int Left, int Top) Near(int x, int y, int width, int height, int gap, Area work)
    {
        var left = Math.Clamp(x + gap, work.Left, Math.Max(work.Left, work.Right - width));
        var top = y + gap + height <= work.Bottom ? y + gap : y - gap - height;
        return (left, Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height)));
    }
}
