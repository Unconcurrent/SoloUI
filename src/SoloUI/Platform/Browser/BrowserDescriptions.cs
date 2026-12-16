using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Globalization;

namespace SoloUI.Platform.Browser;

// The mounted DOM bridge is an actual consumer, independent of inspector or screen-reader detection.
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserDescriptions : IDisposable
{
    private readonly BrowserSurface _surface;
    private readonly WindowHost _host;
    private readonly IDisposable _observation;
    private readonly Dictionary<Control, Node> _controls = [];
    private readonly Dictionary<int, Node> _nodes = [];
    // Keep identity across viewport changes without keeping detached controls alive.
    private readonly ConditionalWeakTable<Control, Node> _hidden = new();
    private readonly HashSet<TaskCompletionSource<bool>> _requests = [];
    private int _nextId;
    private readonly List<int> _removed = [];
    private readonly List<Node> _expired = [];
    private readonly Queue<Node> _pending = new();
    private bool _queued;
    private bool _idlePending;
    private long _publishedScroll = -1;
    private Control? _publishedFocus;
    private TextInputSelection? _publishedSelection;
    private Control? _editing;
    private bool _disposed;

    internal BrowserDescriptions(BrowserSurface surface, WindowHost host)
    {
        _json = new(_bytes);
        _surface = surface;
        _host = host;
        _observation = host.Application.ObserveDescriptions();
        host.Application.DescriptionChanged += Changed;
        try { Add(host.Root.Root); Refresh(); }
        catch { Dispose(); throw; }
    }

    private Node Add(Control control, Node? parent = null)
    {
        var row = control.RowOperationPin ?? parent?.Row;
        if (_controls.TryGetValue(control, out var existing))
        {
            if (existing.Attachment == control.Attachment) { return existing; }
            // A virtual row can be detached briefly to bind new data. Reuse
            // only its own controls, still under the same semantic parent.
            if (row is not null && existing.Row == row && existing.Parent == parent?.Id)
            {
                existing.Attachment = control.Attachment;
                return existing;
            }
            Remove(existing, _removed);
        }
        if (!_hidden.TryGetValue(control, out var node) || node.Attachment != control.Attachment)
        {
            node = new Node(++_nextId, control, control.Attachment);
        }
        node.Row = row;
        _controls[control] = node;
        _nodes.Add(node.Id, node);
        return node;
    }

    private void Changed(Control control)
    {
        if (control.Surface?.Host == _host) { Invalidate(); }
    }

    internal void Invalidate()
    {
        if (_disposed || _queued) { return; }
        _queued = true;
        if (!_surface.Platform.Pumping) { _surface.Platform.Wake(); }
    }

    internal void DeferEditor()
    {
        if (_host.Root.KeyboardRecipient is not { } control || !_surface.TextState.Enabled) { return; }
        _editing = control;
        BrowserInterop.SettleEditor(_surface.Id);
    }

    internal void Flush(bool consume = false)
    {
        if (!consume && _editing is not null && _editing == _host.Root.KeyboardRecipient && _surface.TextState.Enabled) { return; }
        _editing = null;
        if (!_queued) { return; }
        var root = _host.Root;
        // A key that moves the caret also scrolls to it. The next key edits at the selection the page
        // holds, so only a scroll that leaves the selection alone may wait for an idle moment.
        if (!consume && _publishedScroll >= 0 && _publishedScroll != root.ScrollRevision &&
            _publishedFocus == root.FocusedControl && _publishedSelection == _surface.TextState.DocumentSelection)
        {
            if (!_idlePending)
            {
                _idlePending = true;
                BrowserInterop.ScheduleDescriptions(_surface.Id);
            }
            return;
        }
        Refresh();
    }

    internal void PublishPending()
    {
        _idlePending = false;
        if (_editing is null && _queued) { Refresh(); }
    }

    internal void Refresh()
    {
        _editing = null;
        _queued = false;
        if (_disposed || _surface.Disposed || _host.IsRetiring || !_surface.HasPresented) { return; }
        if (_host.Root.Root.IsDisposingOrDisposed) { Dispose(); return; }
        _publishedScroll = _host.Root.ScrollRevision;
        _publishedFocus = _host.Root.FocusedControl;
        _publishedSelection = _surface.TextState.DocumentSelection;
        // Compare only materialized DOM references on invalidation. Indexed sources are never enumerated wholesale.
        var removed = _removed;
        var pending = _pending;
        BeginChanges();
        removed.Clear();
        pending.Clear();
        // Walk parent first. DOM positions are local, so moving a container
        // does not require publishing new positions for all its descendants.
        pending.Enqueue(Add(_host.Root.Root));
        while (pending.TryDequeue(out var node))
        {
            node.Visited = true;
            var description = node.Control.Describe(streamText: true);
            node.Origin = description.Bounds.Location;
            if (description.Records is not null || node.RecordSource is not null)
            {
                RefreshRecords(node, description, node.Control.Children.Length, removed);
            }
            Publish(node, description, node.Parent, node.Order, -1, 0);
            int index = 0;
            foreach (var child in node.Control.Children)
            {
                int order = index++;
                if (child.IsDisposingOrDisposed || child.Surface?.Host != _host || !InView(child)) { continue; }
                var next = Add(child, node);
                next.Parent = node.Id;
                next.Order = order;
                pending.Enqueue(next);
            }
        }
        RetireHiddenNodes(removed);
        SendChanges(removed);
    }

    private void RetireHiddenNodes(List<int> removed)
    {
        foreach (var node in _controls.Values)
        {
            if (!node.Visited) { _expired.Add(node); }
            node.Visited = false;
        }
        foreach (var node in _expired)
        {
            Remove(node, removed);
            if (!Alive(node)) { _hidden.Remove(node.Control); continue; }
            // The DOM has discarded this subtree. Only its identity and reusable
            // storage survive. Republish current values on return to the viewport.
            node.Hide();
            if (!_hidden.TryGetValue(node.Control, out var cached) || cached != node)
            {
                _hidden.AddOrUpdate(node.Control, node);
            }
        }
        _expired.Clear();
    }

    private bool InView(Control control)
    {
        if (control == _host.Root.Root || _host.Root.Viewport is not { } clip || clip.IntersectsWith(control.PhysicalBounds))
        {
            return true;
        }
        // Keep the active editing path attached across page scrolls.
        for (var focus = _host.Root.FocusedControl; focus is not null; focus = focus.Parent)
        {
            if (focus == control) { return true; }
        }
        return false;
    }

    private bool Alive(Node node) => !node.Control.IsDisposingOrDisposed &&
        node.Control.Attachment == node.Attachment && node.Control.Surface?.Host == _host &&
        (node.Key is not { } key || node.Control.Describe().Records is { } records &&
            ReferenceEquals(records.SourceIdentity, node.Source) && records.Version == node.Version && records.IndexOfKey(key) >= 0);

    private void Remove(Node node, List<int> removed)
    {
        foreach (var record in node.Records.Values)
        {
            _nodes.Remove(record.Id);
            removed.Add(record.Id);
        }
        _nodes.Remove(node.Id);
        if (node.Key is null && _controls.GetValueOrDefault(node.Control) == node) { _controls.Remove(node.Control); }
        removed.Add(node.Id);
    }

    internal string? FullName(int id)
    {
        if (_disposed || !_nodes.TryGetValue(id, out var node) || !Alive(node)) { return null; }
        return node.NameDocument?.GetText() ?? node.FullName ?? node.State?.Name;
    }

    private static string NamePreview(Node node, in ControlDescription description)
    {
        const int limit = 256;
        node.NameDocument = description.NameDocument;
        var document = node.NameDocument;
        string? name = document is null ? description.Name : null;
        node.FullName = name is { Length: > limit } ? name : null;
        if (document is null && node.FullName is null) { return name ?? ""; }
        if (document is { Length: <= limit }) { return document.GetText(); }
        var text = document is null ? name.AsSpan() : document.Range(0, limit, ref node.TextScratch);
        int count = char.IsSurrogatePair(text[limit - 2], text[limit - 1]) ? limit - 2 : limit - 1;
        var prefix = text[..count];
        if (node.State?.Name is { } prior && prior.Length == count + 1 &&
            prior[^1] == '…' && prior.AsSpan(0, count).SequenceEqual(prefix)) { return prior; }
        return string.Concat(prefix, "…");
    }

    private void Publish(Node node, ControlDescription description, int parent, long order, int position, int count)
    {
        if (parent != 0)
        {
            var origin = _nodes[parent].Origin;
            var bounds = description.Bounds;
            bounds.Offset(-origin.X, -origin.Y);
            description.Bounds = bounds;
        }
        // Keep offscreen text out of browser layout. A consumer can request
        // the original name even when only the hidden suffix changed.
        description.Name = NamePreview(node, description);
        var controlled = _surface.Platform.ControlledSemantics(node.Control, description.PopupRole);
        var active = description.Records?.FocusedKey is { } key ? node.Records.GetValueOrDefault(key)?.Id : null;
        var edit = (description.State & (ControlDescriptionState.Focused | ControlDescriptionState.Password)) ==
            ControlDescriptionState.Focused && description.Role is ControlRole.Edit or ControlRole.ComboBox or ControlRole.SpinButton
            ? node.Control.GetCapability<Text.Edit>() : null;
        // Offscreen is a native accessibility flag. The DOM computes clipping from geometry,
        // so crossing a viewport boundary only requires the same bounds update as a translation.
        var state = new ProjectionState(description.Role, description.PopupRole, description.Name, description.TextValue,
            description.DoubleValue is { } precise ? BitConverter.DoubleToInt64Bits(precise)
                : description.SingleValue is { } numeric ? BitConverter.SingleToInt32Bits(numeric) : null,
            description.State & ~ControlDescriptionState.Offscreen, description.Actions, description.Range, node.Control.Name,
            parent, order, position, count, _surface.IsModal, controlled, description.Records?.Count, active,
            description.TextDocument ?? edit?.Document, description.TextDocument?.Revision ?? edit?.Document.Revision, edit?.Selection);
        if (node.State is { } prior && (prior == state ||
            (state.Document is null || prior.Name == state.Name) &&
            prior with { Name = state.Name, Order = state.Order } == state))
        {
            if (prior.Name != state.Name || prior.Order != state.Order)
            {
                WriteIdentityChanges(node.Id, in prior, in state);
                node.State = state;
            }
            if (node.Bounds != description.Bounds)
            {
                WriteBounds(node.Id, description.Bounds);
                node.Bounds = description.Bounds;
            }
            return;
        }
        node.Bounds = description.Bounds;
        Project(node, description, parent, order, position, count, _surface.Id, _surface.IsModal, controlled);
        node.State = state;
    }

    internal string RootDomId => _controls.TryGetValue(_host.Root.Root, out var root) ? DomId(root, _surface.Id) : "";

    internal string PopupDomId(ControlRole role)
    {
        foreach (var node in _controls.Values)
        { if (node.Control.Describe().Role == role) { return DomId(node, _surface.Id); } }
        return RootDomId;
    }

    internal Task<bool> Action(int id, int operation, string? value, bool trusted)
    {
        if (_disposed || !_host.Application.IsRunning) { return Task.FromResult(false); }
        if (!_nodes.TryGetValue(id, out var target) || !Alive(target)) { return Task.FromResult(false); }
        int attachment = target.Attachment;
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Add(answer);
        _host.Application.Dispatcher.Post(async () =>
        {
            bool result = false;
            try
            {
                if (target.Attachment == attachment)
                { result = await ActionCore(id, operation, value, trusted); }
            }
            finally { _requests.Remove(answer); answer.TrySetResult(result); }
        });
        _surface.Platform.Pump();
        return answer.Task;
    }

    private async ValueTask<bool> ActionCore(int id, int operation, string? value, bool trusted)
    {
        if (_disposed || _host.Root.Root is Popup { AcceptsInput: false } ||
            !_nodes.TryGetValue(id, out var node) || !Alive(node) ||
            operation <= 0 || operation > (int)ControlAction.Decrement || (operation & (operation - 1)) != 0) { return false; }
        var action = (ControlAction)operation;
        var description = node.Key is { } key ? node.Control.Describe().Records?.Describe(key) : node.Control.Describe();
        if (description is not { } current || !node.Control.CanPerformDescriptionAction(action, current.Actions) ||
            !_host.Root.Router.CanBeginNativeAction(node.Control)) { return false; }
        if (action == ControlAction.SetValue && !ValidValue(current, value)) { return false; }
        int attachment = node.Attachment;
        var origin = _surface.Platform.BeginSemanticOrigin(_surface, trusted);
        try
        {
            _surface.Platform.Activate(_surface.Window, true);
            _surface.Platform.Pump();
            if (node.Attachment != attachment || !Alive(node)) { return false; }
            return await _host.Application.RouteNativeAction(_host, origin, () => node.Key is { } record &&
                node.Control.Describe().Records is { } records ? records.PerformActionAsync(record, action, value)
                : node.Control.PerformDescriptionActionAsync(action, value));
        }
        catch (ObjectDisposedException) { return false; }
        catch (KeyNotFoundException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (ArgumentException) when (action == ControlAction.SetValue) { return false; }
        catch (FormatException) when (action == ControlAction.SetValue) { return false; }
        catch (OverflowException) when (action == ControlAction.SetValue) { return false; }
        finally
        {
            _host.Root.Router.ExpireNativeAction(origin);
            _surface.Platform.EndSemanticOrigin(_surface, origin);
            _surface.Platform.Pump();
            Refresh();
        }
    }

    private static bool ValidValue(ControlDescription description, string? value) => value is not null &&
        (description.Range is not { } range ||
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
            double.IsFinite(number) && number >= range.Minimum && number <= range.Maximum);

    internal bool SelectText(int id, string revision, int anchor, int caret)
    {
        if (_disposed || !_nodes.TryGetValue(id, out var node) || node.Key.HasValue || !Alive(node) ||
            _host.IsRetiring || _host.IsRouteSuspended || !_host.Root.HoldsKeyboard ||
            _host.Root.Root is Popup { AcceptsInput: false } || _host.Root.KeyboardRecipient != node.Control ||
            !node.Control.CanTakeInput || node.Control.Window?.IsModalBlocked == true ||
            node.Control.GetCapability<Text.Edit>() is not { Password: false, HasPreedit: false } editor ||
            editor.Document.Revision.ToString(CultureInfo.InvariantCulture) != revision ||
            (uint)anchor > (uint)editor.Document.Length || (uint)caret > (uint)editor.Document.Length) { return false; }
        bool result = editor.SelectRange(anchor, caret - anchor);
        _surface.Platform.Pump();
        Refresh();
        return result;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _host.Application.DescriptionChanged -= Changed;
        _nodes.Clear();
        _controls.Clear();
        _hidden.Clear();
        foreach (var request in _requests) { request.TrySetResult(false); }
        _requests.Clear();
        _json.Dispose();
        _observation.Dispose();
    }

    private readonly record struct ProjectionState(ControlRole Role, ControlRole? PopupRole, string Name, string? Value,
        long? NumberBits, ControlDescriptionState State, ControlAction Actions, ControlValueRange? Range,
        string? ControlName, int Parent, long Order, int Position, int Count, bool Modal, string Controlled,
        int? Records, int? Active, object? Document, long? Revision, (int Anchor, int Caret)? Selection);

    private sealed class Node(int id, Control control, int attachment)
    {
        internal int Id { get; } = id;
        internal string? DomId { get; set; }
        internal Control Control { get; } = control;
        internal int Attachment { get; set; } = attachment;
        internal OperationPin? Row { get; set; }
        internal long? Key { get; init; }
        internal object? Source { get; init; }
        internal int Version { get; init; }
        internal int Parent { get; set; }
        internal int Order { get; set; }
        internal bool Visited { get; set; }
        internal System.Drawing.PointF Origin { get; set; }
        internal System.Drawing.RectangleF Bounds { get; set; }
        internal ProjectionState? State { get; set; }
        internal string? FullName { get; set; }
        internal Text.TextDocument? NameDocument { get; set; }
        internal Dictionary<long, Node> Records { get; } = [];
        internal char[] TextScratch = [];
        internal int TextStart { get; set; }
        internal int Start { get; set; }
        internal bool ExplicitPage { get; set; }
        internal long? TopKey { get; set; }
        internal object? RecordSource { get; set; }
        internal int RecordVersion { get; set; }
        internal Type? RecordType { get; set; }
        internal bool StockRecords { get; set; }
        internal int ContentVersion { get; set; }
        internal int RecordEpoch { get; set; }

        internal void Hide()
        {
            State = null;
            FullName = null;
            NameDocument = null;
            TextStart = -1;
            Records.Clear();
            RecordSource = null;
            RecordType = null;
            TopKey = null;
            Start = 0;
            ExplicitPage = false;
        }
    }
}
