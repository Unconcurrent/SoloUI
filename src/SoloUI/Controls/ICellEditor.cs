namespace SoloUI.Controls;

/// <summary>Edits and validates a local draft before the caller saves the typed value.</summary>
/// <typeparam name="T">The type of the validated value.</typeparam>
public interface ICellEditor<T>
{
    /// <summary>Gets the last locally accepted value or initializes a new explicit draft.</summary>
    /// <remarks>
    /// An explicit draft remains active across focus changes and successful local validation.
    /// The caller owns saving the accepted value and can retain the draft for a retry if the save fails.
    /// </remarks>
    T Value { get; set; }

    /// <summary>Gets or sets the error shown for the current draft.</summary>
    string ErrorText { get; set; }

    /// <summary>Gets whether this editor is finishing work on its current draft.</summary>
    bool IsBusy { get; }

    /// <summary>Validates the current draft and returns its value when accepted.</summary>
    ValueTask<Result<T, Exception>> CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Cancels this draft without undoing a save that the caller already started.</summary>
    void Cancel();
}

/// <summary>Pairs the control displayed by a cell with its typed draft editor.</summary>
/// <typeparam name="T">The type of the validated value.</typeparam>
public sealed class CellEditorBinding<T>
{
    /// <summary>Creates a binding for an actual control and the editor it presents.</summary>
    public CellEditorBinding(Control control, ICellEditor<T> editor)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(editor);
        Control = control;
        Editor = editor;
    }

    /// <summary>Gets the control the caller will display.</summary>
    public Control Control { get; }

    /// <summary>Gets the typed contract for this draft.</summary>
    public ICellEditor<T> Editor { get; }
}
