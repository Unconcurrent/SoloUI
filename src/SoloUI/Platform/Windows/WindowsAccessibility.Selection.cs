namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsAccessibility
{
    internal bool SelectionWasNotified(Control control, IControlRecords records) =>
        _providers.TryGetValue(control, out var cache) && cache.Selection == SelectionStamp(control, records);

    internal void RememberSelectionNotification(Control control, IControlRecords records)
    {
        if (_providers.TryGetValue(control, out var cache)) { cache.Selection = SelectionStamp(control, records); }
    }

    private SelectionNotification SelectionStamp(Control control, IControlRecords records) =>
        new(control.Attachment, SourceId(records.SourceIdentity), records.Version, records.SelectionVersion);

    private readonly record struct SelectionNotification(int Attachment, int Source, int Version, int Selection);
}
