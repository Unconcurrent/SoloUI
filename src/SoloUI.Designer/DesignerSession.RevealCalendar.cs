using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private CalendarShowing? _designCalendar;

    private bool HandleDesignCalendarButton(PointerEventArgs pointer, DesignSurface surface)
    {
        if (pointer.OutsideSurface || pointer.Modifiers != KeyModifiers.None || HitsLayoutHandle(pointer.WindowPosition) ||
            surface.HitTest(pointer.WindowPosition) is not { Parent: DatePicker field } button ||
            field.GetType() != typeof(DatePicker) || !field.IsCalendarButton(button) || !IsLiveAuthoringOwner(field))
        {
            return false;
        }
        var router = _showing.Root.Router;
        if (router.IsCurrentDesignPress(surface, pointer) && ReferenceEquals(router.Capture, button))
        {
            OpenDesignCalendar(field, router.CaptureInvocation(button, InvocationKind.PointerGesture));
        }
        return true;
    }

    private void OpenDesignCalendar(DatePicker field, InvocationContext invocation)
    {
        int attachment = field.Attachment;
        long presentation = field.PresentationRevision;
        var initial = field.Value;
        if (field.OpenDesignCalendar(invocation) is not { OwnSurface.Host: { } host } popup)
        {
            RetireStaleDesignCalendar();
            return;
        }
        _designCalendar = new(field, attachment, presentation, initial, popup, host);
        RetireStaleDesignCalendar();
        if (_designCalendar is not null && !ReferenceEquals(_selected, field)) { Select(field); }
    }

    private bool HandleDesignCalendarInput(Popup popup, RoutedInputEventArgs args, DesignSurface surface)
    {
        if (_designCalendar is not { } showing || !ReferenceEquals(showing.Popup, popup)) { return false; }
        RetireStaleDesignCalendar();
        if (_designCalendar is null) { return true; }
        if (args is KeyEventArgs { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            CloseDesignCalendar();
        }
        else
        {
            DatePicker.BrowseDesignCalendar(popup, showing.Host.Root.Router, surface, args);
        }
        return true;
    }

    private void RetireStaleDesignCalendar()
    {
        if (_designCalendar is not { } showing) { return; }
        var field = showing.Field;
        if (!IsActive || !OwnsDesignCalendar(showing) || field.Attachment != showing.Attachment ||
            field.PresentationRevision != showing.Presentation || field.Value != showing.Initial || field.ReadOnly ||
            !field.CanTakeInput || !IsLiveAuthoringOwner(field) || WindowFrame.ClipOf(field) is not { Width: > 0, Height: > 0 })
        {
            CloseDesignCalendar();
        }
    }

    private bool AllowsDesignCalendarTouch(Popup popup)
    {
        RetireStaleDesignCalendar();
        return _designCalendar is { } showing && ReferenceEquals(popup, showing.Popup);
    }

    private void CloseDesignCalendar()
    {
        var showing = _designCalendar;
        _designCalendar = null;
        if (showing is { } owned && OwnsDesignCalendar(owned)) { owned.Popup.Close(); }
    }

    private static bool OwnsDesignCalendar(CalendarShowing showing) =>
        ReferenceEquals(showing.Popup.OwnSurface?.Host, showing.Host) && !showing.Host.IsRetiring;

    private sealed record CalendarShowing(DatePicker Field, int Attachment, long Presentation, ContinuousDateOnly Initial,
        Popup Popup, WindowHost Host);
}
