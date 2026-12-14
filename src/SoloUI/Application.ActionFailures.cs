using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace SoloUI;

public sealed partial class Application
{
    private HandlerList<ActionFailedEventArgs> _actionFailed;

    /// <summary>Allows an application to handle a failed built-in action.</summary>
    /// <remarks>Active failures may show the standard error dialog. A retired action's failure leaves the input owner in place.</remarks>
    public event UIHandler<ActionFailedEventArgs>? ActionFailed
    {
        add
        {
            VerifyConfigurationAccess();
            _actionFailed.Add(value);
        }

        remove
        {
            ThrowIfNotOwningThread();
            _actionFailed.Remove(value);
        }
    }

    internal async ValueTask ReportBuiltInFailureAsync(Control source, Exception error)
    {
        ThrowIfNotOwningThread();
        if (error is OperationCanceledException)
        {
            return;
        }

        var owner = source.Window;
        var showing = owner?.Host;
        var args = new ActionFailedEventArgs(source, error);
        Exception? presentationFailure = null;
        try
        {
            await _actionFailed.RaiseAsync(this, args);
            if (args.Handled)
            {
                return;
            }

            if (owner is not null && showing is { Surface: not null } && owner.Host == showing && !_ended)
            {
                var shown = await MessageDialog.ShowAsync(owner, error.Message,
                    new MessageDialogOptions { Icon = MessageDialogIcon.Error });
                if (shown.IsSuccess)
                {
                    return;
                }

                presentationFailure = shown.Error;
            }
        }
        catch (Exception failure)
        {
            presentationFailure = failure;
        }

        if (presentationFailure is not null)
        {
            throw new AggregateException(error, presentationFailure);
        }

        ExceptionDispatchInfo.Throw(error);
    }

    // A retired action no longer owns input or a place to show an error dialog.
    internal async ValueTask ReportRetiredActionFailureAsync(Control source, Exception error)
    {
        ThrowIfNotOwningThread();
        var args = new ActionFailedEventArgs(source, error);
        await _actionFailed.RaiseAsync(this, args);
        if (!args.Handled) { Trace.TraceError("{0}", error); }
    }

    private void VerifyConfigurationAccess()
    {
        ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_ended || _disposed, this);
    }
}
