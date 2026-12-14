using SoloUI.Input;

namespace SoloUI;

/// <summary>A window shown with <see cref="Window.ShowDialogAsync"/> that has a default and a cancel button (section 22).</summary>
/// <remarks>
/// Enter that no control handles activates <see cref="DefaultButton"/>, whose Click handler sets
/// <see cref="Window.DialogResult"/> to close the dialog. Escape that no control handles activates
/// <see cref="CancelButton"/>, or closes the dialog with Cancel when there is none; activating the cancel button, by
/// Escape or a click, closes the dialog with Cancel once its Click handlers completed, unless one of them set another
/// result. A button acts for the dialog only while it is inside the dialog and can take input.
/// </remarks>
public class Dialog : Window
{
    private ButtonBase? _defaultButton;
    private ButtonBase? _cancelButton;

    /// <summary>Describes the dialog's normal window content and references to its command buttons.</summary>
    public static new DesignTable<Dialog> DesignInfo { get; } = DesignTable.Extend<Dialog>(Window.DesignInfo, static () => new Dialog())
        .Reference(nameof(DefaultButton), static dialog => dialog.DefaultButton, static (dialog, value) => dialog.DefaultButton = value)
        .Reference(nameof(CancelButton), static dialog => dialog.CancelButton, static (dialog, value) => dialog.CancelButton = value)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty dialog.</summary>
    public Dialog()
    {
    }

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.ContentPadding);

    /// <summary>Gets or sets the button Enter activates, or none.</summary>
    /// <exception cref="ObjectDisposedException">The dialog is disposed.</exception>
    public ButtonBase? DefaultButton
    {
        get => _defaultButton;
        set
        {
            VerifyMutable();
            value?.VerifyPartOwnerAccess();
            _defaultButton = value;
        }
    }

    /// <summary>Gets or sets the button Escape activates, which closes the dialog with Cancel, or none.</summary>
    /// <exception cref="ObjectDisposedException">The dialog is disposed.</exception>
    public ButtonBase? CancelButton
    {
        get => _cancelButton;
        set
        {
            VerifyMutable();
            value?.VerifyPartOwnerAccess();
            _cancelButton = value;
        }
    }

    /// <inheritdoc/>
    internal override bool HandleDialogKey(Key key, KeyModifiers modifiers, InvocationContext invocation)
    {
        if (modifiers == KeyModifiers.None && key is Key.Enter or Key.NumpadEnter && _defaultButton is { } defaultButton)
        {
            ActivateIfEligible(defaultButton, invocation);
            return true;
        }

        if (modifiers == KeyModifiers.None && key == Key.Escape && _cancelButton is { } cancelButton)
        {
            ActivateIfEligible(cancelButton, invocation);
            return true;
        }

        return base.HandleDialogKey(key, modifiers, invocation);
    }

    /// <inheritdoc/>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        // Edge case: a button kept elsewhere after the dialog ends never reaches it again.
        _cancelButton = null;
        _defaultButton = null;
        return base.ReleaseFrameworkState();
    }

    // A dialog key acts only for a button inside this shown dialog that its surface can deliver input to; then the usual
    // Busy rule of the button's activation applies.
    private void ActivateIfEligible(ButtonBase button, InvocationContext invocation)
    {
        if (Showing is { IsShown: true } && button.Window == this && button.Surface == OwnSurface && button.CanTakeInput)
        {
            button.Press.ActivateFromRoute(invocation);
        }
    }

    // Supplies the cancel step to an activation as it starts: only the current cancel button, inside this dialog, in its
    // current showing, gets one, bound to that button and that showing.
    internal Action? CancelStepForActivation(Control owner) =>
        _cancelButton is { } button && button == owner && button.Window == this && button.Surface == OwnSurface &&
        Showing is { IsShown: true } showing
            ? new CancelStep(this, button, showing).Run
            : null;

    // The cancel step of one activation. When its Click handlers completed, it closes the dialog with Cancel only if the
    // same button is still this dialog's cancel button inside it, the same showing still lasts and no result was set.
    private sealed class CancelStep(Dialog dialog, ButtonBase button, DialogShowing showing)
    {
        public void Run()
        {
            if (dialog._cancelButton == button && button.Window == dialog && showing.IsCurrent && showing.IsShown
                && dialog.DialogResult == DialogResult.None)
            {
                dialog.DialogResult = DialogResult.Cancel;
            }
        }
    }
}
