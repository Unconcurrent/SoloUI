using System.Globalization;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacAccessibleNode
{
    internal MacAccessibility Server { get; }
    internal MacAccessibility.Identity Identity { get; }
    internal Control Control => Identity.Control;
    internal long? Key => Identity.Key;
    internal nint Handle { get; }
    private bool _retired;
    private bool _notifyingDestruction;
    internal bool IsRetired => _retired || Server.Retired;

    internal MacAccessibleNode(MacAccessibility server, MacAccessibility.Identity identity)
    {
        Server = server;
        Identity = identity;
        var description = Describe();
        Handle = Get(MacAccessibilityNative.ElementClass, Selector("new"));
        if (Handle == 0) { throw new InvalidOperationException("AppKit could not create an accessibility element."); }
        MacAccessibilityNative.Add(this);
        Remember(description);
    }

    internal bool TryDescribe(out ControlDescription description) => TryDescribe(out description, out _);

    internal bool TryDescribe(out ControlDescription description, out bool orderChanged)
    {
        description = default;
        orderChanged = false;
        if (_notifyingDestruction)
        {
            // AppKit may query identity metadata while serializing destruction. Never re-enter the dead control/source.
            description = _last;
            description.Records = null;
            description.Actions = ControlAction.None;
            return true;
        }
        if (_retired || Server.Retired || Control.IsDisposingOrDisposed || Control.Attachment != Identity.Attachment ||
            Control.Surface?.Host != Server.Host) { return false; }
        if (Control is IControlTable or IControlOutline && !IsControl)
        { return TryRelationship(out description, out orderChanged); }
        description = Control.Describe();
        if (Key is not { } key) { return true; }
        var records = description.Records;
        if (records is null || MacAccessibility.Binding(records) != Identity.Binding ||
            Server.SourceId(records.SourceIdentity) != Identity.Source || records.Version != Identity.Version) { return false; }
        int order = records.OrderVersion;
        bool found = records.IndexOfKey(key) >= 0;
        if (found)
        {
            try { description = records.Describe(key); }
            catch (KeyNotFoundException) { found = false; }
        }
        if (IsRetired || Control.IsDisposingOrDisposed || Control.Attachment != Identity.Attachment ||
            MacAccessibility.Binding(records) != Identity.Binding || records.Version != Identity.Version) { return false; }
        orderChanged = records.OrderVersion != order;
        return found && !orderChanged;
    }

    internal ControlDescription Describe() => TryDescribe(out var description) ? description
        : throw new ObjectDisposedException(nameof(MacAccessibleNode));

    internal MacRect Frame(ControlDescription description)
    {
        if (_notifyingDestruction) { return _frame; }
        var content = Server.Surface.ContentOnScreen;
        var bounds = description.Bounds;
        return new(content.Origin.X + bounds.X, content.Origin.Y + content.Size.Height - bounds.Bottom,
            bounds.Width, bounds.Height);
    }

    internal int ChildCount(ControlDescription description) => IsRetired ? 0 : !IsControl ? PartChildCount
        : checked(VisibleControlCount + (description.Records?.Count ?? 0));

    // Scan only already materialized control children; virtual records remain indexed without enumeration.
    internal int VisibleControlCount
    {
        get
        {
            if (IsRetired || !IsControl) { return 0; }
            int count = 0;
            foreach (var child in Control.Children)
            { if (VisibleChild(child)) { count++; } }
            return count;
        }
    }

    internal MacAccessibleNode? Child(int index, ControlDescription description)
    {
        if (IsRetired || index < 0) { return null; }
        if (!IsControl) { return PartChild(index); }
        foreach (var child in Control.Children)
        {
            if (!VisibleChild(child)) { continue; }
            if (index-- == 0) { return Server.Node(child); }
        }
        return description.Records is { } records && index < records.Count ? Server.Node(Control, records.GetKey(index)) : null;
    }

    internal nint Parent()
    {
        if (_notifyingDestruction)
        {
            return ReferenceEquals(Control, Server.Host.Root.Root) && IsControl ? Server.Surface.View
                : Server.ExistingParent(this)?.Handle ?? 0;
        }
        return IsCell ? Server.Node(Control, Key).Handle
            : !IsControl ? Server.Node(Control).Handle
            : ReferenceEquals(Control, Server.Host.Root.Root) ? Server.Surface.View
            : Control.Parent is { } parent ? Server.Node(parent).Handle : 0;
    }

    internal int RetirementDepth
    {
        get
        {
            int depth = IsCell ? 2 : IsControl ? 0 : 1;
            for (var parent = Control.Parent; parent is not null; parent = parent.Parent) { depth++; }
            return depth;
        }
    }

    internal nuint IndexOf(MacAccessibleNode child)
    {
        if (IsRetired || child.Server != Server) { return nuint.MaxValue >> 1; }
        var expected = RelationshipRevision(Control);
        if (!IsControl)
        {
            var part = IndexOfPart(child);
            return expected == RelationshipRevision(Control) ? part : nuint.MaxValue >> 1;
        }
        if (child.Identity.Column.HasValue) { return nuint.MaxValue >> 1; }
        if (child.IsRow && child.Control == Control)
        {
            int offset = VisibleControlCount;
            int index = child.Position;
            return index < 0 || expected != RelationshipRevision(Control) ? nuint.MaxValue >> 1 : (nuint)(offset + index);
        }
        nuint position = 0;
        foreach (var control in Control.Children)
        {
            if (!VisibleChild(control)) { continue; }
            if (child.Key is null && ReferenceEquals(control, child.Control)) { return position; }
            position++;
        }
        return nuint.MaxValue >> 1;
    }

    private static bool VisibleChild(Control control) => control.Describe().State.HasFlag(ControlDescriptionState.Visible);

    internal bool Action(ControlAction action, string? value = null)
    {
        var description = Describe();
        if (!CanAct(action, description)) { return false; }
        var operation = Server.Surface.InvokeAccessibilityAction(Control, () =>
        {
            if (IsControl) { return Control.PerformDescriptionActionAsync(action, value); }
            return CurrentRowRecords() is { } records ? records.PerformActionAsync(RowKey, action, value) : new(false);
        });
        if (operation.IsCompleted) { return operation.GetAwaiter().GetResult(); }
        Server.Host.Application.Dispatcher.Post(async () => { _ = await operation; });
        return true;
    }

    internal bool CanAct(ControlAction action, ControlDescription description) => !IsRetired && action != ControlAction.None &&
        Control.CanPerformDescriptionAction(action, description.Actions) && Server.Surface.CanInvokeAccessibilityAction(Control);

    internal bool Enabled(ControlDescription description) => !IsRetired &&
        description.State.HasFlag(ControlDescriptionState.Enabled) && !Server.Surface.IsAccessibilityBlocked;

    internal string Identifier => Identity.Column.HasValue ? PartIdentifier
        : Key is { } key ? "record:" + key.ToString(CultureInfo.InvariantCulture) : Control.Name ?? "";

    internal void Retire()
    {
        if (_retired) { return; }
        _retired = true;
        _notifyingDestruction = true;
        try { MacAccessibilityNative.Notify(Handle, "AXUIElementDestroyed"); }
        finally
        {
            _notifyingDestruction = false;
            MacAccessibilityNative.Remove(this);
            Send(Handle, Selector("release"));
        }
    }
}
