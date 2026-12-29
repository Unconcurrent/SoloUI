using SoloUI.Input;

namespace SoloUI.Text;

/// <summary>Translates a navigation or deletion key with its modifiers to the editing step of the platform.</summary>
internal static class TextKeyMap
{
    /// <summary>Resolves a key pressed with <paramref name="modifiers"/>, which exclude Shift.</summary>
    /// <param name="mac">Whether Option selects words and Command selects the ends of the line and the text.</param>
    /// <param name="key">The key, replaced by Home or End where the platform assigns that step to an arrow.</param>
    /// <param name="modifiers">The pressed modifiers without Shift.</param>
    /// <param name="reach">How far the step goes.</param>
    /// <returns>Whether text editing uses this combination.</returns>
    internal static bool TryResolve(bool mac, ref Key key, KeyModifiers modifiers, out TextReach reach)
    {
        reach = TextReach.Character;
        if (modifiers == KeyModifiers.None) { return true; }
        if (!mac)
        {
            reach = TextReach.Word;
            return modifiers == KeyModifiers.Control;
        }
        if (modifiers == KeyModifiers.Alt)
        {
            reach = TextReach.Word;
            return key is Key.Left or Key.Right or Key.Backspace or Key.Delete;
        }
        if (modifiers != KeyModifiers.Meta) { return false; }
        switch (key)
        {
            case Key.Left: key = Key.Home; return true;
            case Key.Right: key = Key.End; return true;
            case Key.Up: key = Key.Home; reach = TextReach.Word; return true;
            case Key.Down: key = Key.End; reach = TextReach.Word; return true;
            case Key.Home or Key.End: reach = TextReach.Word; return true;
            case Key.Backspace or Key.Delete: reach = TextReach.Line; return true;
            default: return false;
        }
    }
}

/// <summary>How far one editing step goes. Home and End with <see cref="Word"/> go to the ends of the text.</summary>
internal enum TextReach
{
    Character,
    Word,
    Line,
}
