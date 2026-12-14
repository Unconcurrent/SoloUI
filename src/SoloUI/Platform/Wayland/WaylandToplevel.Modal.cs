namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandToplevel
{
    internal void SetModal(bool modal)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _modal = modal;
        if (_globals.Dialogs is not { IsBound: true } manager)
        {
            // Parentage remains xdg_toplevel.set_parent. Core still blocks the
            // owner; an absent optional modal hint does not weaken that policy.
            return;
        }

        if (!_dialog.IsBound && modal)
        {
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = 0;
            arguments[1].Pointer = _toplevel.Handle;
            nint dialog = manager.Create((uint)XdgWmDialogV1Request.GetXdgDialog,
                Connection.Protocols.XdgDialogV1, arguments, manager.Version);
            if (dialog == 0)
            {
                Failure ??= new PlatformException("Wayland could not allocate the optional dialog hint.");
                return;
            }

            _dialog.Bind(dialog);
        }

        if (_dialog.IsBound)
        {
            _dialog.Send((uint)(modal ? XdgDialogV1Request.SetModal : XdgDialogV1Request.UnsetModal), []);
        }
    }
}
