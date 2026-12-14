using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Backdrop
{
    internal const string BlurAtom = "_KDE_NET_WM_BLUR_BEHIND_REGION";

    private readonly X11Connection _connection;
    private readonly X11WindowManager _manager;
    private readonly uint _selection;
    private readonly byte _selectionEvent;
    private readonly bool _xwayland;
    private readonly TimeProvider _time;

    internal X11Backdrop(X11Connection connection, X11WindowManager manager, TimeProvider time)
    {
        _connection = connection;
        _manager = manager;
        _time = time;
        var selection = connection.Atom("_NET_WM_CM_S" + connection.ScreenNumber.ToString(CultureInfo.InvariantCulture));
        if (!selection.IsSuccess || !X11Extensions.Require(connection, "Composite").IsSuccess) { return; }
        _selection = selection.Value;
        Visual = FindVisual(connection);
        if (Visual is null) { return; }
        _xwayland = X11Extensions.Require(connection, "XWAYLAND").IsSuccess;
        _selectionEvent = WatchSelection(connection, _selection);
        Refresh();
    }

    internal X11Visual? Visual { get; }
    internal bool Compositing { get; private set; }
    internal bool Blur { get; private set; }
    internal Action? Changed { get; set; }
    internal long SelectionDeadline { get; private set; } = long.MaxValue;
    private bool PollsSelection => Visual is not null && _selectionEvent == 0;

    internal bool Pump() => _time.GetTimestamp() >= SelectionDeadline && Refresh();

    internal void RefreshForCreation()
    {
        if (PollsSelection) { _ = Refresh(); }
    }

    internal void Observe(byte kind, byte* data)
    {
        if (_selectionEvent != 0 && kind == _selectionEvent && *(uint*)(data + 12) == _selection) { Refresh(); }
    }

    internal bool Refresh()
    {
        if (Visual is null) { return false; }
        if (PollsSelection)
        {
            // XFixes is optional. A core selection query covers compositor changes with no property notification.
            SelectionDeadline = (long)Int128.Min(long.MaxValue, (Int128)_time.GetTimestamp() + _time.TimestampFrequency);
        }
        bool blurAdvertised = _manager.Supports(BlurAtom);
        var handle = _connection.Handle;
        nint reply = GetSelectionOwnerReply(handle, GetSelectionOwner(handle, _selection), out nint error);
        bool compositing;
        try
        {
            bool ownsSelection = error == 0 && reply != 0 && ((uint*)reply)[2] != 0;
            // KWin's rootless XWayland route can advertise its active blur directly through _NET_SUPPORTED.
            compositing = ownsSelection || _xwayland && blurAdvertised;
        }
        finally
        {
            XcbNative.Free(reply);
            XcbNative.Free(error);
        }
        bool blur = compositing && blurAdvertised;
        if (Compositing == compositing && Blur == blur) { return false; }
        Compositing = compositing;
        Blur = blur;
        Changed?.Invoke();
        return true;
    }

    private static X11Visual? FindVisual(X11Connection connection)
    {
        nint reply = XcbCursorNative.FormatsReply(connection.Handle, XcbCursorNative.Formats(connection.Handle), out nint error);
        try
        {
            if (error != 0 || reply == 0) { return null; }
            var formats = new HashSet<uint>();
            for (var item = XcbCursorNative.FormatIterator(reply); item.Remaining > 0; XcbCursorNative.NextFormat(ref item))
            {
                if (X11CursorImage.IsArgbFormat(item.Data)) { formats.Add(*(uint*)item.Data); }
            }
            return formats.Count == 0 ? null : MatchVisual(connection, reply, formats);
        }
        finally
        {
            XcbNative.Free(reply);
            XcbNative.Free(error);
        }
    }

    private static X11Visual? MatchVisual(X11Connection connection, nint reply, HashSet<uint> formats)
    {
        var screen = PictureScreens(reply);
        for (int index = 0; index < connection.ScreenNumber && screen.Remaining > 0; index++) { NextPictureScreen(ref screen); }
        if (screen.Remaining == 0) { return null; }
        for (var depth = PictureDepths(screen.Data); depth.Remaining > 0; NextPictureDepth(ref depth))
        {
            if (*(byte*)depth.Data != 32) { continue; }
            for (var visual = PictureVisuals(depth.Data); visual.Remaining > 0; NextPictureVisual(ref visual))
            {
                uint* value = (uint*)visual.Data;
                if (!formats.Contains(value[1])) { continue; }
                var validated = X11Visual.Find(connection, alpha: true, preferredVisual: value[0]);
                if (validated.IsSuccess) { return validated.Value; }
            }
        }
        return null;
    }

    private static byte WatchSelection(X11Connection connection, uint selection)
    {
        var fixes = X11Extensions.Require(connection, "XFIXES");
        if (!fixes.IsSuccess) { return 0; }
        try
        {
            var handle = connection.Handle;
            nint reply = FixesVersionReply(handle, FixesVersion(handle, 2, 0), out nint error);
            bool valid = error == 0 && reply != 0 && ((uint*)reply)[2] > 0;
            XcbNative.Free(reply);
            XcbNative.Free(error);
            const uint changes = 7;
            return valid && connection.Check(WatchSelectionChecked(handle, connection.Screen.Root, selection, changes)).IsSuccess
                ? fixes.Value.FirstEvent : (byte)0;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return 0; }
    }

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_get_selection_owner")]
    private static partial XcbCookie GetSelectionOwner(nint connection, uint selection);
    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_get_selection_owner_reply")]
    private static partial nint GetSelectionOwnerReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport("libxcb-xfixes.so.0", EntryPoint = "xcb_xfixes_query_version")]
    private static partial XcbCookie FixesVersion(nint connection, uint major, uint minor);
    [LibraryImport("libxcb-xfixes.so.0", EntryPoint = "xcb_xfixes_query_version_reply")]
    private static partial nint FixesVersionReply(nint connection, XcbCookie cookie, out nint error);
    [LibraryImport("libxcb-xfixes.so.0", EntryPoint = "xcb_xfixes_select_selection_input_checked")]
    private static partial XcbCookie WatchSelectionChecked(nint connection, uint window, uint selection, uint mask);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_query_pict_formats_screens_iterator")]
    private static partial XcbScreenIterator PictureScreens(nint reply);
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictscreen_next")]
    private static partial void NextPictureScreen(ref XcbScreenIterator iterator);
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictscreen_depths_iterator")]
    private static partial XcbScreenIterator PictureDepths(nint screen);
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictdepth_next")]
    private static partial void NextPictureDepth(ref XcbScreenIterator iterator);
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictdepth_visuals_iterator")]
    private static partial XcbScreenIterator PictureVisuals(nint depth);
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictvisual_next")]
    private static partial void NextPictureVisual(ref XcbScreenIterator iterator);
}
