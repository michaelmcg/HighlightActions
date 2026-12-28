using System.Windows.Forms;

namespace HighlightActions.App;

/// <summary>
/// A list of checkboxes that can be put in order by dragging, or with Alt+Up and Alt+Down.
/// Only a click on the box itself checks it, so choosing or dragging an item does not.
/// </summary>
internal sealed class ActionCheckList : CheckedListBox
{
    private bool _onText, _dragging, _inClick, _moving;

    public event Action? Moved;

    public ActionCheckList() => CheckOnClick = true;

    /// <summary>Moves an item. It stays selected and keeps its check mark.</summary>
    public void MoveItem(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= Items.Count || to >= Items.Count) return;
        var (item, on) = (Items[from], GetItemChecked(from));
        _moving = true;
        try
        {
            Items.RemoveAt(from);
            Items.Insert(to, item);
            SetItemChecked(to, on);
            SelectedIndex = to;
        }
        finally { _moving = false; }
        Moved?.Invoke();
    }

    // Moving removes the item for a moment. If the list reported that, the button in use would turn off.
    protected override void OnSelectedIndexChanged(EventArgs e) { if (!_moving) base.OnSelectedIndexChanged(e); }

    private bool OnItem(System.Drawing.Point at)
    {
        for (var i = TopIndex; i < Items.Count; i++)
        {
            var row = GetItemRectangle(i);
            if (row.Contains(at)) return true;
            if (row.Top > at.Y) break;
        }
        return false;
    }

    protected override void OnItemCheck(ItemCheckEventArgs e)
    {
        if (_onText && _inClick && !_moving) { e.NewValue = e.CurrentValue; return; }
        if (!_moving) base.OnItemCheck(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Alt && e.KeyCode is (Keys.Up or Keys.Down))
        {
            MoveItem(SelectedIndex, SelectedIndex + (e.KeyCode == Keys.Up ? -1 : 1));
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int MouseMove = 0x200, LeftDown = 0x201, LeftUp = 0x202, LeftDouble = 0x203, Timer = 0x113;
        var at = new System.Drawing.Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16)));
        switch (m.Msg)
        {
            // The box is as wide as the row is high.
            case LeftDown or LeftDouble: _onText = at.X > ItemHeight; _dragging = _onText && OnItem(at); break;
            case MouseMove when _dragging && ((long)m.WParam & 1) != 0:
                // Above or below the list, each mouse move shifts the item by one row, and the list scrolls.
                var to = at.Y < 0 ? SelectedIndex - 1 : at.Y >= ClientSize.Height ? SelectedIndex + 1 : IndexFromPoint(at);
                MoveItem(SelectedIndex, to);
                // Windows would choose the item under the pointer instead.
                return;
            // Windows uses this timer to scroll and select while the button is down.
            case Timer when _dragging: return;
        }
        var outer = _inClick;
        // Windows reports the click in a second message, inside this one.
        _inClick |= m.Msg is LeftDown or LeftUp or LeftDouble;
        try { base.WndProc(ref m); }
        finally { _inClick = outer; }
        if (m.Msg == LeftUp) _onText = _dragging = false;
    }
}
