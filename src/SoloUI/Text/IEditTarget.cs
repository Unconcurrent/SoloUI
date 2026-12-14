namespace SoloUI.Text;

/// <summary>A presentation that can offer its current selection to the application clipboard.</summary>
public interface ICopyTarget
{
    /// <summary>Gets whether the current selection can be copied.</summary>
    bool CanCopy { get; }

    /// <summary>Offers selected text to the clipboard.</summary>
    /// <returns>True when the offer was accepted, false when declined, or the original error.</returns>
    ValueTask<Result<bool, Exception>> CopyAsync();

    /// <summary>Selects all content in the target's current selection scope.</summary>
    /// <returns>Whether the target accepted the command.</returns>
    bool SelectAll();
}

/// <summary>An editable selection and its document operations.</summary>
public interface IEditTarget : ICopyTarget
{
    /// <summary>Gets whether the current selection can be cut.</summary>
    bool CanCut { get; }

    /// <summary>Gets whether the target can accept pasted text.</summary>
    bool CanPaste { get; }

    /// <summary>Gets whether an edit can be undone.</summary>
    bool CanUndo { get; }

    /// <summary>Gets whether an undone edit can be redone.</summary>
    bool CanRedo { get; }

    /// <summary>Offers selected text and deletes it only when the offer is accepted.</summary>
    ValueTask<Result<bool, Exception>> CutAsync();

    /// <summary>Reads the clipboard and inserts the result if the target is still current.</summary>
    ValueTask<Result<bool, Exception>> PasteAsync(CancellationToken cancellationToken = default);

    /// <summary>Undoes one committed edit group.</summary>
    ValueTask<Result<bool, Exception>> UndoAsync();

    /// <summary>Redoes one undone edit group.</summary>
    ValueTask<Result<bool, Exception>> RedoAsync();
}
