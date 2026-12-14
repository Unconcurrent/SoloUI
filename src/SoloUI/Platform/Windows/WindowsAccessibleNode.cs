using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsAccessibleNode(WindowsAccessibility server, Control control, int id,
    WindowsAccessibility.RecordIdentity identity)
{
    internal WindowsAccessibility Server => server;
    internal Control Control => control;
    internal int Id => id;
    internal long? Key => identity.Key;
    internal WindowsAccessibility.RecordIdentity Identity => identity;
    internal bool IsRoot => Key is null && ReferenceEquals(control, server.Host.Root.Root);

    internal ControlDescription Describe()
    {
        ObjectDisposedException.ThrowIf(control.Attachment != identity.Attachment || control.IsDisposingOrDisposed ||
            control.Surface?.Host != server.Host, control);
        var description = control.Describe();
        if (Key is not { } key) { return description; }
        var records = description.Records;
        ObjectDisposedException.ThrowIf(records is null || server.SourceId(records.SourceIdentity) != identity.Source ||
            records.Version != identity.Version || records.IndexOfKey(key) < 0, this);
        if (records is null) { throw new InvalidOperationException("The control no longer has records."); }
        return records.Describe(key);
    }

    internal WindowsAccessibleNode? Navigate(int direction)
    {
        var description = Describe();
        if (direction == 0) { return IsRoot ? null : server.Node(Key.HasValue ? control : control.Parent ?? server.Host.Root.Root); }
        if (Key is { } key)
        {
            return NavigateRecord(key, direction);
        }
        if (direction is 3 or 4)
        {
            var children = control.Children;
            if (direction == 4 && description.Records is { Count: > 0 } last)
            { return server.Node(control, last.GetKey(last.Count - 1)); }
            if (!children.IsEmpty) { return server.Node(direction == 3 ? children[0] : children[^1]); }
            return description.Records is { Count: > 0 } first ? server.Node(control, first.GetKey(0)) : null;
        }
        if (direction is not (1 or 2) || IsRoot || control.Parent is not { } parent) { return null; }
        var siblings = parent.Children;
        int current = -1;
        for (int i = 0; i < siblings.Length; i++) { if (ReferenceEquals(siblings[i], control)) { current = i; break; } }
        int next = current + (direction == 1 ? 1 : -1);
        if (next >= 0 && next < siblings.Length) { return server.Node(siblings[next]); }
        return direction == 1 && parent.Describe().Records is { Count: > 0 } following
            ? server.Node(parent, following.GetKey(0)) : null;
    }

    private WindowsAccessibleNode? NavigateRecord(long key, int direction)
    {
        if (direction is not (1 or 2) || control.Describe().Records is not { } records) { return null; }
        int index = records.IndexOfKey(key) + (direction == 1 ? 1 : -1);
        if (index >= 0 && index < records.Count) { return server.Node(control, records.GetKey(index)); }
        return direction == 2 && control.Children.Length != 0 ? server.Node(control.Children[^1]) : null;
    }

    internal RectangleF ScreenBounds()
        => ScreenBounds(Describe().Bounds);

    internal RectangleF ScreenBounds(RectangleF bounds)
    {
        var point = server.Surface.ScreenPoint(bounds.Location);
        float scale = server.Surface.Scale;
        return new(point.X, point.Y, bounds.Width * scale, bounds.Height * scale);
    }

    internal bool Action(ControlAction action, string? value = null)
    {
        var description = Describe();
        if (!control.CanPerformDescriptionAction(action, description.Actions)) { return false; }
        var recipient = control;
        if (recipient.Surface?.Host?.Native is not WindowsSurface native) { return false; }
        var operation = native.InvokeAccessibilityAction(recipient, () => Key is { } key && control.Describe().Records is { } records
            ? records.PerformActionAsync(key, action, value) : control.PerformDescriptionActionAsync(action, value));
        if (operation.IsCompleted) { return operation.GetAwaiter().GetResult(); }
        server.Host.Application.Dispatcher.Post(async () => { _ = await operation; });
        return true;
    }
}
