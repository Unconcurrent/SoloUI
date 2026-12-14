using System.Drawing;
using SoloUI.Platform;

namespace SoloUI.Input;

/// <summary>Provides native text input for the composed control that currently receives keyboard input.</summary>
public abstract class TextInputPart : ControlPart
{
    /// <summary>Gets the current caret and surrounding text for the native input method.</summary>
    /// <returns>The state to publish, with bounds in the control's local coordinates.</returns>
    protected abstract TextInputRequest GetTextInputRequest();

    /// <summary>Applies a native text change synchronously to the current document.</summary>
    /// <param name="edit">The change, whose text spans are valid for this call.</param>
    protected abstract void ApplyTextInput(in TextInputEdit edit);

    /// <summary>Ends transient composition when this input context is retired.</summary>
    protected virtual void OnInputContextEnded()
    {
    }

    /// <summary>Publishes current input state, optionally retiring the previous context first.</summary>
    /// <param name="restart">True when external edits invalidate prior native composition offsets.</param>
    protected void RefreshTextInput(bool restart) => RefreshTextInput(restart, null);

    internal void RefreshTextInput(bool restart, TextInputDeliverySequence? cause)
    {
        if (Owner is { } owner)
        {
            owner.VerifyPartOwnerAccess();
            owner.Surface?.RefreshTextInput(this, restart, cause);
        }
    }

    internal TextInputRequest ReadRequest() => GetTextInputRequest();

    internal void Apply(in TextInputEdit edit) => ApplyTextInput(edit);

    internal virtual bool ApplySequenced(in TextInputEdit edit, TextInputDeliverySequence sequence)
    {
        ApplyTextInput(edit);
        return true;
    }

    internal virtual void StartContext() { }

    internal virtual bool AcceptsTextInput => true;

    internal virtual bool TryGetInputBounds(TextInputRange requested, ReadOnlySpan<char> marked,
        out TextInputRange covered, out RectangleF bounds)
    {
        covered = default;
        bounds = default;
        return false;
    }

    internal virtual bool TryGetInputIndex(PointF point, ReadOnlySpan<char> marked, out int index)
    {
        index = default;
        return false;
    }

    internal void EndContext() => OnInputContextEnded();

    internal override void Released() => Owner?.Surface?.ReleaseTextInput(this);
}

/// <summary>A text input snapshot requested by an editable control.</summary>
/// <param name="CaretBounds">The caret rectangle in the control's coordinates.</param>
/// <param name="SurroundingText">Committed text around the caret, excluding composition.</param>
/// <param name="Caret">The caret offset within the surrounding text.</param>
/// <param name="SelectionAnchor">The selection anchor offset within the surrounding text.</param>
/// <param name="IsPassword">Whether to keep the text private from the input method.</param>
public readonly record struct TextInputRequest(
    RectangleF CaretBounds, string SurroundingText, int Caret, int SelectionAnchor, bool IsPassword)
{
    internal Text.TextSource? BorrowedSource { get; init; }
    internal int BorrowedStart { get; init; }
    internal int BorrowedLength { get; init; }
    internal TextInputSelection? DocumentSelection { get; init; }
}

/// <summary>A borrowed native text edit, with UTF-16 offsets.</summary>
public readonly ref struct TextInputEdit
{
    internal TextInputEdit(int deleteBefore, int deleteAfter, int cursorStart, int cursorEnd,
        ReadOnlySpan<char> committed, ReadOnlySpan<char> composition, TextInputReplacement? replacement = null,
        bool keyboardFallback = false)
    {
        DeleteBefore = deleteBefore;
        DeleteAfter = deleteAfter;
        CompositionCursorStart = cursorStart;
        CompositionCursorEnd = cursorEnd;
        Committed = committed;
        Composition = composition;
        Replacement = replacement;
        KeyboardFallback = keyboardFallback;
    }

    /// <summary>Gets how many code units to delete before the selection or caret.</summary>
    public int DeleteBefore { get; }

    /// <summary>Gets how many code units to delete after the selection or caret.</summary>
    public int DeleteAfter { get; }

    /// <summary>Gets the start of the native cursor or highlight within composition.</summary>
    public int CompositionCursorStart { get; }

    /// <summary>Gets the end of the native cursor or highlight within composition.</summary>
    public int CompositionCursorEnd { get; }

    /// <summary>Gets the text committed by this edit.</summary>
    public ReadOnlySpan<char> Committed { get; }

    /// <summary>Gets the new, uncommitted composition.</summary>
    public ReadOnlySpan<char> Composition { get; }

    internal TextInputReplacement? Replacement { get; }
    internal bool KeyboardFallback { get; }
}
