using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <content>
/// Showing a window as a modal dialog of an owner (sections 5 and 22): the owner and its popups take no input until the
/// dialog closes, on every path, and the dialog completes with how it ended.
/// </content>
public partial class Window
{
    private readonly List<DialogShowing> _dialogs = [];
    private DialogShowing? _showing;
    private DialogResult _dialogResult;

    /// <summary>Gets or sets how the window ended as a dialog.</summary>
    /// <remarks>
    /// Setting a value other than <see cref="SoloUI.DialogResult.None"/> on a window shown as a dialog closes it through
    /// <see cref="CloseAsync"/>, so <see cref="Closing"/> may still keep it open, which leaves the result
    /// <see cref="SoloUI.DialogResult.None"/>. On any other window it only stores the value.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined result.</exception>
    /// <exception cref="ObjectDisposedException">The window is disposed.</exception>
    public DialogResult DialogResult
    {
        get => _dialogResult;
        set
        {
            VerifyMutable();
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The value is not a defined dialog result.");
            }

            _dialogResult = value;
            if (value != DialogResult.None && _showing is { IsShown: true } showing)
            {
                SetterEvents.Raise(showing, static current => current.CloseForResultAsync());
            }
        }
    }

    /// <summary>Gets the showing the window is in now, from its reservation until it completes, or none.</summary>
    internal DialogShowing? Showing => _showing;

    /// <summary>
    /// Shows the window as a modal dialog of <paramref name="owner"/>, which with its popups takes no input until the dialog
    /// closes; dialogs nest.
    /// </summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <returns>
    /// How the dialog ended once it closed: its <see cref="DialogResult"/>, or <see cref="SoloUI.DialogResult.Cancel"/> when
    /// it closed without one, as by Escape, the system close button or its owner closing; or the
    /// <see cref="PlatformException"/> when the system refused to create it.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The owner is not shown or is this window, this window is shown or opening already, or the application is not
    /// running.
    /// </exception>
    /// <exception cref="ObjectDisposedException">This window is disposed.</exception>
    public ValueTask<Result<DialogResult, PlatformException>> ShowDialogAsync(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        VerifyMutable();
        if (owner == this)
        {
            throw new InvalidOperationException("A window cannot be its own dialog owner.");
        }

        if (owner.Host is not { Surface: { } ownerNative, IsRetiring: false } ownerHost || owner.IsDisposingOrDisposed)
        {
            throw new InvalidOperationException("A dialog belongs to a shown window.");
        }

        if (Host is not null || _showing is not null)
        {
            throw new InvalidOperationException("The window is shown or opening already.");
        }

        if (Application.Current is not { } application || ownerHost.Application != application)
        {
            throw new InvalidOperationException("Show dialogs while the application runs.");
        }

        // The showing is reserved before blocking runs application callbacks, so a callback that tries to show this
        // window again is refused, and an owner that closes meanwhile marks it, so the opening abandons itself.
        var showing = new DialogShowing(this, owner);
        _showing = showing;
        owner._dialogs.Add(showing);
        _dialogResult = DialogResult.None;
        try
        {
            owner.BeginModal();
        }
        catch
        {
            // Blocking undid itself, so the showing holds no block; its reservation goes, so the window can be shown later.
            showing.Abandon();
            throw;
        }

        // The block is the showing's from here on, released exactly once whatever ends it.
        showing.MarkBlocked();
        if (!showing.StillOpens(ownerHost, ownerNative))
        {
            showing.Abandon();
            return showing.Completion;
        }

        WindowShowing shown;
        PlatformException? refusal;
        try
        {
            shown = application.ShowWindow(this, owner, ownerHost, ownerNative, out refusal);
        }
        catch (Exception failure)
        {
            var failures = default(CleanupFailures);
            failures.Add(failure);
            try
            {
                showing.Abandon();
            }
            catch (Exception cleanupFailure)
            {
                failures.Add(cleanupFailure);
            }

            failures.ThrowIfAny();
            throw;
        }

        if (shown == WindowShowing.Refused && refusal is { } error)
        {
            // Section 5: the system refused the window; the owner is unblocked and the failure is the result.
            try
            {
                showing.Fail(error);
            }
            catch (Exception unblockingFailure)
            {
                throw new AggregateException(error, unblockingFailure);
            }
        }
        else if (shown != WindowShowing.Shown || !showing.IsCurrent || Host is null)
        {
            // Edge case: measuring the window ran application code that closed or disposed it or its owner.
            showing.Abandon();
        }
        else
        {
            showing.MarkShown();
            try
            {
                Host.Surface?.SetModal(true);
            }
            catch (Exception failure)
            {
                var failures = default(CleanupFailures);
                failures.Add(failure);
                _dialogResult = DialogResult.Cancel;
                failures.Add(application.WindowClosedCapturing(this));
                failures.ThrowIfAny();
            }
        }

        return showing.Completion;
    }

    /// <summary>Handles an Enter or Escape no control handled: Escape closes a window shown as a dialog with Cancel.</summary>
    /// <param name="key">The key pressed.</param>
    /// <param name="modifiers">The modifier keys held.</param>
    /// <param name="invocation">The actual cause of this key.</param>
    /// <returns>True when the key was used.</returns>
    internal virtual bool HandleDialogKey(Key key, KeyModifiers modifiers, InvocationContext invocation)
    {
        if (key == Key.Escape && modifiers == KeyModifiers.None && _showing is { IsShown: true })
        {
            DialogResult = DialogResult.Cancel;
            return true;
        }

        return false;
    }

    /// <summary>Ends the native modal mark of a dialog whose native window is about to be destroyed.</summary>
    internal void ClearDialogModality()
    {
        if (_showing is not { IsShown: true } showing) { return; }

        var failures = default(CleanupFailures);
        if (showing.Owner.Host is { IsRetiring: false })
        {
            // Release the block while the closing dialog can still hand native activation back to its owner.
            failures.Capture(showing, static active => active.ReleaseBlock());
        }
        failures.Capture(this, static dialog => dialog.Host?.Surface?.SetModal(false));
        failures.ThrowIfAny();
    }

    /// <summary>
    /// Completes a dialog whose window closed, on whatever path: its owner is unblocked and the dialog completes with its
    /// result, or Cancel without one.
    /// </summary>
    internal void EndDialog() => _showing?.Complete();

    /// <summary>
    /// Takes the shown dialogs this window owns, each marked Cancel, so its closing closes them first (section 5); dialogs
    /// still opening learn that their owner is gone and abandon their opening themselves.
    /// </summary>
    /// <returns>The shown dialogs to close before this window.</returns>
    internal Window[] TakeDialogsForOwnerClose()
    {
        if (_dialogs.Count == 0)
        {
            return [];
        }

        var shown = new List<Window>(_dialogs.Count);
        foreach (var showing in _dialogs.ToArray())
        {
            if (showing.IsShown)
            {
                showing.Dialog._dialogResult = DialogResult.Cancel;
                shown.Add(showing.Dialog);
            }
            else
            {
                showing.OwnerLost = true;
            }
        }

        return [.. shown];
    }

    /// <summary>
    /// One showing of a window as a dialog, from its reservation to its completion. Its reservation, its registration with
    /// the owner and its block end exactly once, and framework work started for it acts only while it is current.
    /// </summary>
    internal sealed class DialogShowing
    {
        private readonly TaskCompletionSource<Result<DialogResult, PlatformException>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool _blocked;
        private bool _released;

        internal DialogShowing(Window dialog, Window owner)
        {
            Dialog = dialog;
            Owner = owner;
        }

        /// <summary>Gets the window shown as a dialog.</summary>
        public Window Dialog { get; }

        /// <summary>Gets the owner it blocks.</summary>
        public Window Owner { get; }

        /// <summary>Gets whether the dialog's window is shown in this showing.</summary>
        public bool IsShown { get; private set; }

        /// <summary>Gets or sets whether the owner closed while this showing was still opening.</summary>
        public bool OwnerLost { get; set; }

        /// <summary>Gets what <see cref="ShowDialogAsync"/> returns for this showing.</summary>
        public ValueTask<Result<DialogResult, PlatformException>> Completion => new(_completion.Task);

        /// <summary>Gets whether this is still the dialog's current showing.</summary>
        public bool IsCurrent => Dialog._showing == this && !_released;

        /// <summary>Records that the owner's block, begun for this showing, is this showing's to release.</summary>
        public void MarkBlocked() => _blocked = true;

        public void MarkShown() => IsShown = true;

        /// <summary>
        /// Gets whether an opening may go on after application callbacks: still reserved, its owner the very window and
        /// native window it began with, and neither window closed or disposed.
        /// </summary>
        public bool StillOpens(WindowHost ownerHost, IPlatformWindow ownerNative) =>
            IsCurrent && !OwnerLost && Owner.Host == ownerHost && ownerHost.Surface == ownerNative
            && !Owner.IsDisposingOrDisposed && !Dialog.IsDisposingOrDisposed && Dialog.Host is null;

        /// <summary>Ends a showing whose window closed: the owner is unblocked and the result delivered.</summary>
        public void Complete()
        {
            if (!IsShown || !IsCurrent)
            {
                return;
            }

            var result = Dialog._dialogResult == DialogResult.None ? DialogResult.Cancel : Dialog._dialogResult;
            Dialog._dialogResult = result;
            Settle(new Result<DialogResult, PlatformException>(result));
        }

        /// <summary>Ends an opening that never showed its window, with Cancel.</summary>
        public void Abandon()
        {
            Settle(new Result<DialogResult, PlatformException>(DialogResult.Cancel));
        }

        /// <summary>Ends an opening the system refused, with its failure.</summary>
        public void Fail(PlatformException error)
        {
            Settle(new Result<DialogResult, PlatformException>(error));
        }

        private void Settle(Result<DialogResult, PlatformException> result)
        {
            try
            {
                Release();
            }
            finally
            {
                _completion.TrySetResult(result);
            }
        }

        // Closing kept open by a Closing handler leaves no result in this showing, so a later close still means Cancel.
        public async ValueTask CloseForResultAsync()
        {
            if (!await Dialog.CloseAsync() && IsCurrent && IsShown)
            {
                Dialog._dialogResult = DialogResult.None;
            }
        }

        // The showing's own reservation, registration and block end once, whatever order callbacks ended it in; a newer
        // showing of the same window or owner is never touched.
        private void Release()
        {
            if (_released)
            {
                return;
            }

            _released = true;
            if (Dialog._showing == this)
            {
                Dialog._showing = null;
            }

            Owner._dialogs.Remove(this);
            IsShown = false;
            ReleaseBlock();
        }

        internal void ReleaseBlock()
        {
            if (!_blocked) { return; }
            _blocked = false;
            Owner.EndModal();
        }
    }

}
