using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsAccessibleNode
{
    private ControlDescription _lastDescription;
    private (int Membership, int Order) _lastChildren;
    private RecordChanges _lastRecords;
    private RectangleF _lastBounds;
    private bool _disconnectQueued;

    private void RememberDescription(ControlDescription description)
    {
        _lastDescription = description;
        _lastBounds = ScreenBounds(description.Bounds);
        _lastChildren = Control.DescriptionChildrenRevision;
        _lastRecords = ReadRecordChanges(description.Records);
        RememberSelection(description.Records);
    }

    internal void RefreshDescription()
    {
        if (!HasNativeReference) { return; }
        ControlDescription current;
        try { current = Describe(); }
        catch (ObjectDisposedException) { Disconnect(); return; }
        catch (KeyNotFoundException) { Disconnect(); return; }
        var bounds = ScreenBounds(current.Bounds);
        WindowsAutomationCom.BoundsChanged(this, _lastBounds, bounds);
        _lastBounds = bounds;
        var records = ReadRecordChanges(current.Records);
        bool source = _lastRecords.Source != records.Source;
        bool structure = _lastChildren != Control.DescriptionChildrenRevision || source ||
            _lastRecords.Order != records.Order || _lastRecords.Count != records.Count;
        WindowsAutomationCom.Changed(this, _lastDescription, current, structure);
        if (source || _lastRecords.Selection != records.Selection)
        { RefreshSelection(current.Records, source); }
        _lastDescription = current;
        _lastChildren = Control.DescriptionChildrenRevision;
        _lastRecords = records;
    }

    private RecordChanges ReadRecordChanges(IControlRecords? records) => records is null ? default
        : new(Server.SourceId(records.SourceIdentity), records.OrderVersion, records.SelectionVersion, records.Count);

    private readonly record struct RecordChanges(int Source, int Order, int Selection, int Count);

    internal void Disconnect()
    {
        if (_disconnectQueued) { return; }
        nint pointer = ExistingReference();
        if (pointer == 0) { return; }
        _disconnectQueued = true;
        Server.Surface.RetireAccessibilityProvider(pointer);
    }
}
