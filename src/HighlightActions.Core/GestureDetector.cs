namespace HighlightActions.Core;

public enum MouseKind { LeftDown, LeftUp, OtherDown, Wheel }

public readonly record struct MouseInput(MouseKind Kind, int X, int Y, uint Time);

/// <summary>Reports Ctrl+A once per press, from repeated readings of just those keys.</summary>
public sealed class SelectAllDetector
{
    public const int FastMs = 30, IdleMs = 100;
    private bool _wasDown;

    /// <summary>How long to wait between readings. Slower after a minute without input, but still quick enough for a normal key press.</summary>
    public static int IntervalMs(uint sinceLastInputMs) => sinceLastInputMs > 60_000 ? IdleMs : FastMs;

    public bool Process(bool ctrl, bool a, bool otherModifier)
    {
        var down = ctrl && a && !otherModifier;
        var pressed = down && !_wasDown;
        // Stay "down" until A is released, so letting go of Shift/Alt/Win, pressing Ctrl after A, or pressing Ctrl again is not a trigger.
        _wasDown = a;
        return pressed;
    }
}

/// <summary>Recognises the mouse gestures that usually select text: a drag, or a double or triple click.</summary>
public sealed class GestureDetector(int dragThreshold, uint doubleClickMs, int clickSlop)
{
    private MouseInput? _down;
    private MouseInput? _previousDown;
    private bool _multiClick;

    /// <summary>Returns true when this input completes a gesture that may have selected text.</summary>
    public bool Process(MouseInput input)
    {
        switch (input.Kind)
        {
            case MouseKind.LeftDown:
                // Unsigned subtraction stays correct when the system tick count wraps.
                _multiClick = _previousDown is { } p
                    && unchecked(input.Time - p.Time) <= doubleClickMs
                    && Within(p, input, clickSlop);
                _down = _previousDown = input;
                return false;
            case MouseKind.LeftUp when _down is { } d:
                _down = null;
                var dragged = !Within(d, input, dragThreshold);
                if (dragged) _previousDown = null;
                return _multiClick || dragged;
            case MouseKind.OtherDown:
                _down = _previousDown = null;
                return false;
            case MouseKind.Wheel:
                _previousDown = null;
                return false;
            default:
                return false;
        }
    }

    private static bool Within(MouseInput a, MouseInput b, int distance) =>
        Math.Abs(a.X - b.X) <= distance && Math.Abs(a.Y - b.Y) <= distance;
}
