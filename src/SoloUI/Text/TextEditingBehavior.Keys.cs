using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Text;

internal sealed partial class TextEditingBehavior
{
    internal void OnKey(bool down, KeyEventArgs e)
    {
        _ = Context;
        Synchronize();
        if (!down || e.Handled || !_owner.IsFocused || !_client.TextSelectable) { return; }
        KeyModifiers primary = Shortcut.PrimaryModifier;
        if (e.Modifiers == primary && e.Key == Key.A) { e.Handled = SelectAll(); return; }
        if (e.Modifiers == primary && e.Key == Key.C && CanCopy) { _ = Copy(); e.Handled = true; return; }
        if (!_active || (e.Modifiers & ~(KeyModifiers.Shift | primary)) != 0) { return; }
        bool extend = (e.Modifiers & KeyModifiers.Shift) != 0;
        bool word = (e.Modifiers & primary) != 0;
        bool changed;
        if (e.Key is Key.Left or Key.Right)
        {
            int direction = e.Key == Key.Left ? -1 : 1;
            changed = word ? _state.MoveWord(direction, extend) : _state.MoveGrapheme(direction, extend);
            _preferredX = null;
        }
        else if (e.Key is Key.Home or Key.End or Key.Up or Key.Down)
        {
            changed = MoveLine(e.Key, extend, word);
        }
        else { return; }
        e.Handled = true;
        EndSelectionGesture();
        Changed(changed);
    }

    private bool MoveLine(Key key, bool extend, bool document)
    {
        using var lease = Acquire();
        TextLayoutBuffer layout = lease.Value;
        TextGeometry geometry = layout.Geometry;
        RectangleF caret = geometry.GetCaretBounds(_state.Caret, _state.CaretAffinity);
        int lineIndex = geometry.HitTest(new(caret.X, caret.Y + (caret.Height / 2))).LineIndex;
        int index;
        TextAffinity affinity;
        if (key is Key.Home or Key.End)
        {
            bool end = key == Key.End;
            BufferLine line = layout.Lines[lineIndex];
            index = document ? (end ? _state.Text.Length : 0) : line.Start + (end ? line.Length : 0);
            affinity = end ? TextAffinity.Backward : TextAffinity.Forward;
            _preferredX = null;
        }
        else
        {
            _preferredX ??= caret.X;
            int next = Math.Clamp(lineIndex + (key == Key.Up ? -1 : 1), 0, layout.Count - 1);
            BufferLine line = layout.Lines[next];
            TextHitTest hit = geometry.HitTest(new(_preferredX.Value, (float)(line.Y + (line.Height / 2))));
            index = hit.Index;
            affinity = hit.Affinity;
        }

        return extend ? _state.Extend(index, affinity) : _state.Collapse(index, affinity);
    }
}
