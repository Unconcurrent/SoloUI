using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class DatePicker
{
    internal override bool HasStockResizeAdornments => GetType() == typeof(DatePicker) &&
        CompositionIfAny?.Parts.Count == 9 && Children is [var part] && part == _openCalendar && _openCalendar.HasStockResizePaint;

    internal override (FieldAdornment First, FieldAdornment Second) ReadResizeAdornments(SizeF size, RectangleF field) =>
        (new(_openCalendar, ReadCalendarSlot(size, field)), default);

    internal bool IsCalendarButton(Control? hit) => ReferenceEquals(hit, _openCalendar);

    internal Popup? OpenDesignCalendar(InvocationContext invocation)
    {
        if (ReadOnly || HasOpenCalendar || Window is not { } window || Surface?.Host is not { IsRetiring: false } host)
        {
            return null;
        }

        var opener = new PopupOpener(_openCalendar);
        if (opener.TryToggle(invocation) || window.Popups.KeyboardSurface is not null) { return null; }
        var calendar = new CalendarView(this, browseOnly: true);
        var popup = new Popup { Padding = Thickness.Zero, PreserveParentFocus = true };
        popup.Controls.Add(calendar);
        popup.Closed += (_, _) => { popup.Dispose(); return default; };
        window.Popups.Add(popup);
        try
        {
            calendar.Show(Value);
            var opened = popup.OpenFrom(opener, this, invocation);
            if (!opened.IsSuccess)
            {
                host.Application.Boundary.Observe(host.Application.ReportBuiltInFailureAsync(this, opened.Error));
                return null;
            }
            if (!popup.IsOpen) { return null; }
            if (calendar.CanHoldFocus) { calendar.Focus(); }
            return popup;
        }
        finally
        {
            if (!popup.IsOpen) { popup.Dispose(); }
        }
    }

    internal static void BrowseDesignCalendar(Popup popup, InputRouter router, DesignSurface design, RoutedInputEventArgs args)
    {
        if (popup.Controls.Count != 1 || popup.Controls[0] is not CalendarView calendar) { return; }
        if (args is KeyEventArgs { IsDown: true } key) { calendar.Navigate(key); }
        else if (args is PointerEventArgs pointer) { calendar.NavigatePointer(router, design, pointer); }
    }
}
