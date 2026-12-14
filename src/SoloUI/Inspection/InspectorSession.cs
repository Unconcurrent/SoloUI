using System.Diagnostics;
using SoloUI.Controls;
using SoloUI.Platform;

namespace SoloUI.Inspection;

/// <summary>Inspects and drives an explicitly enabled application through SoloUI's own control model.</summary>
/// <remarks>All operations run on the application's UI thread. This is not an accessibility provider.</remarks>
public sealed partial class InspectorSession : IDisposable
{
    private readonly Application _application;
    private readonly Action? _pump;
    private readonly Dictionary<int, InspectorTarget> _targets = [];
    private readonly Dictionary<Control, InspectorTarget> _controls = [];
    private readonly HashSet<Control> _protected = [];
    private readonly CancellationTokenSource _lifetime = new();
    private int _nextTarget;
    private bool _disposed;

    internal InspectorSession(Application application, Action? pump = null)
    {
        _application = application;
        _pump = pump;
        application.ChangeInspectionSessions(1);
    }

    /// <summary>Enables development inspection when the caller is compiled with SOLOUI_INSPECTOR.</summary>
    /// <param name="application">The running application.</param>
    /// <param name="attach">Receives the session; its owner disposes it at development attachment retirement.</param>
    /// <remarks>The call and its arguments are omitted from ordinary builds. No endpoint is created automatically.</remarks>
    [Conditional("SOLOUI_INSPECTOR")]
    public static void Enable(Application application, Action<InspectorSession> attach)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(attach);
        application.ThrowIfNotOwningThread();
        if (!application.IsRunning) { throw new InvalidOperationException("Inspection requires a running application."); }
        var session = new InspectorSession(application);
        bool attached = false;
        try { attach(session); attached = true; }
        finally { if (!attached) { session.Dispose(); } }
    }

    /// <summary>Masks a control and its descendants in state and pixel captures.</summary>
    /// <param name="control">The sensitive subtree.</param>
    public void Protect(Control control)
    {
        Verify();
        ArgumentNullException.ThrowIfNull(control);
        _protected.Add(control);
    }

    /// <summary>Snapshots live windows, dialogs, popups and their controls, without enumerating virtual records.</summary>
    /// <returns>The control snapshots, in surface and tree order.</returns>
    public IReadOnlyList<InspectorState> Tree()
    {
        Verify();
        var states = new List<InspectorState>();
        foreach (var host in _application.Hosts)
        {
            if (!host.IsRetiring && host.Offscreen is null) { Collect(host.Root.Root, 0, states); }
        }
        return states;
    }

    /// <summary>Finds one live control by its exact authored name.</summary>
    /// <param name="name">The ordinal name.</param>
    /// <returns>The target, or a missing or ambiguous-name refusal.</returns>
    public Result<InspectorTarget, InspectorException> Find(string name) => Run(() =>
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        InspectorTarget? found = null;
        foreach (var state in Tree())
        {
            if (!string.Equals(state.Name, name, StringComparison.Ordinal)) { continue; }
            if (found is not null) { throw Failure("AmbiguousTarget", $"More than one control is named {name}."); }
            found = _targets[state.Target];
        }
        return found ?? throw Failure("TargetNotFound", $"No live control is named {name}.");
    });

    /// <summary>Resolves a reference returned by this session's structured protocol.</summary>
    /// <param name="id">The session reference.</param>
    /// <returns>The target, or a stale-target refusal.</returns>
    public Result<InspectorTarget, InspectorException> Resolve(int id) => Run(() =>
    {
        if (!_targets.TryGetValue(id, out var target)) { throw Failure("StaleTarget", "The reference is not in this session."); }
        Validate(target);
        return target;
    });

    /// <summary>Inspects a live target without changing focus or selection.</summary>
    /// <param name="target">The control or realized record.</param>
    /// <returns>The current state or a stale-target refusal.</returns>
    public Result<InspectorState, InspectorException> Inspect(InspectorTarget target) => Run(() => State(Validate(target)));

    /// <summary>Reveals a record by indexed key and returns a reference to that realization.</summary>
    /// <param name="view">The item-view target.</param>
    /// <param name="key">The record's stable source key.</param>
    /// <returns>The realized row; stale after recycling, scrolling, source replacement or geometry changes.</returns>
    public Result<InspectorTarget, InspectorException> Reveal(InspectorTarget view, long key) => Run(() =>
    {
        var control = Validate(view).Control;
        if (control is not ItemView items || items.InspectorSource is not { HasKeys: true } source)
        { throw Failure("Unavailable", "The target does not expose indexed keyed records."); }
        int index = source.GetOrderSnapshot()?.IndexOfKey(key) ?? source.IndexOfKey(key);
        if (index < 0) { throw Failure("RecordNotFound", $"Record {key} is not in the current order."); }
        items.ScrollIntoView(index);
        _pump?.Invoke();
        return Register(new InspectorTarget(this, NextTarget(), control)
        {
            Source = source,
            Key = key,
            OrderVersion = source.OrderVersion,
            RowBounds = items.InspectorRowBounds(index),
            Realization = items.InspectorRealization,
        });
    });

    /// <summary>Releases all session references and pending edit state.</summary>
    public void Dispose()
    {
        _application.ThrowIfNotOwningThread();
        if (_disposed) { return; }
        _disposed = true;
        _application.ChangeInspectionSessions(-1);
        _lifetime.Cancel();
        _lifetime.Dispose();
        _targets.Clear();
        _controls.Clear();
        _protected.Clear();
        _edits.Clear();
        _simulatedButtons.Clear();
        GC.SuppressFinalize(this);
    }

    private void Verify()
    {
        _application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_application.IsRunning) { throw new InvalidOperationException("The inspected application has ended."); }
    }

    private static T Read<T>(Result<T, InspectorException> result) => result.IsSuccess ? result.Value : throw result.Error;

    private Result<T, InspectorException> Run<T>(Func<T> operation)
    {
        Verify();
        try { return new(operation()); }
        catch (InspectorException error) { return new(error); }
        catch (ArgumentException error) { return new(Failure("InvalidValue", error.Message)); }
    }

    private static InspectorException Failure(string code, string message) => new(code, message);

    private InspectorTarget Validate(InspectorTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var control = target.Control;
        if (target.Session != this || control.IsDisposed || control.Attachment != target.Attachment ||
            control.Surface?.Host is not { IsRetiring: false } host || host.Application != _application)
        { throw Failure("StaleTarget", "The target is detached, retired or belongs to another session."); }
        if (target.Key is { } key)
        {
            if (control is not ItemView view || target.Source is not { } source || view.InspectorSource != source ||
                source.OrderVersion != target.OrderVersion || view.InspectorRealization != target.Realization)
            { throw Failure("StaleTarget", "The row's source or order has changed; reveal the key again."); }
            int index = source.GetOrderSnapshot()?.IndexOfKey(key) ?? source.IndexOfKey(key);
            if (index < 0 || !view.InspectorRowVisible(index) || view.InspectorRowBounds(index) != target.RowBounds)
            { throw Failure("StaleTarget", "The row realization has moved or been recycled; reveal the key again."); }
        }
        return target;
    }

    private int NextTarget()
    {
        if (_targets.Count >= 65_536) { throw Failure("Capacity", "Retire the inspector session before creating more references."); }
        return ++_nextTarget;
    }

    private InspectorTarget Register(InspectorTarget target)
    {
        _targets.Add(target.Id, target);
        return target;
    }

    private InspectorTarget Target(Control control)
    {
        if (_controls.TryGetValue(control, out var target) && target.Attachment == control.Attachment) { return target; }
        target = Register(new InspectorTarget(this, NextTarget(), control));
        _controls[control] = target;
        return target;
    }

    private void Collect(Control control, int parent, List<InspectorState> states)
    {
        var target = Target(control);
        states.Add(State(target, parent));
        foreach (var child in control.Children) { Collect(child, target.Id, states); }
    }

    private bool Sensitive(Control control)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (_protected.Contains(current) || current is TextBox { Password: true }) { return true; }
        }
        return false;
    }

    private InspectorState State(InspectorTarget target, int parent = 0)
    {
        var control = target.Control;
        var host = control.Surface?.Host ?? throw Failure("StaleTarget", "The surface has retired.");
        var origin = control.WindowOrigin;
        var bounds = target.Key.HasValue ? target.RowBounds : control.LocalBounds;
        var source = (control as ItemView)?.InspectorSource;
        int focused = (control as ItemView)?.FocusedIndex ?? -1;
        bool sensitive = Sensitive(control);
        var description = target.Key is { } key && control.Describe().Records is { } records
            ? records.Describe(key) : control.Describe();
        return new InspectorState
        {
            Target = target.Id,
            Parent = parent,
            Name = control.Name,
            Kind = control.GetType().Name,
            Text = sensitive ? "[masked]" : description.Value ?? description.Name,
            Role = description.Role.ToString(),
            PopupRole = description.PopupRole.ToString(),
            DisplayName = sensitive ? "[masked]" : description.Name,
            Value = sensitive ? null : description.Value,
            SemanticState = description.State,
            SemanticActions = description.Actions,
            Actions = SupportedActions(target),
            Bounds = new(origin.X + bounds.X, origin.Y + bounds.Y, bounds.Width, bounds.Height),
            Viewport = new(0, 0, host.Configuration.Size.Width, host.Configuration.Size.Height),
            PageBounds = (host.Native as IInspectorSurface)?.InspectorPageBounds,
            Scale = host.Configuration.Scale,
            Visible = (description.State & ControlDescriptionState.Visible) != 0,
            Enabled = (description.State & ControlDescriptionState.Enabled) != 0,
            InputAvailable = control.CanTakeInput && !host.IsRouteSuspended && control.Window?.IsModalBlocked != true,
            Focused = (description.State & ControlDescriptionState.Focused) != 0,
            Focusable = (description.State & ControlDescriptionState.Focusable) != 0,
            Selected = (description.State & ControlDescriptionState.Selected) != 0,
            SelectedCount = (control as ItemView)?.SelectedCount ?? 0,
            RecordKey = target.Key,
            FocusedRecordKey = source is { HasKeys: true } && focused >= 0 ? source.GetKey(focused) : null,
            FocusedRecordVisible = control is ItemView items && focused >= 0 && items.InspectorRowVisible(focused),
            ScrollOffset = (control as ItemView)?.InspectorScroll ?? 0,
            ScrollCopyResult = control.DescribeScrollCopy(),
            RowHeight = control.EffectiveTheme.Metrics.RowHeight,
            PresentedFrame = host.Frame.PresentedPaintVersion,
            Sensitive = sensitive,
        };
    }

    private static int RecordIndex(ItemSource? source, long? key) => key is { } record
        ? source?.GetOrderSnapshot()?.IndexOfKey(record) ?? source?.IndexOfKey(record) ?? -1 : -1;

    private static string[] SupportedActions(InspectorTarget target)
    {
        var actions = new List<string>(6) { "input", "edit", "capture" };
        if (target.Control.Focusable) { actions.Add("focus"); }
        if (target.Key.HasValue) { actions.Add("select"); }
        else if (target.Control is ItemView { InspectorSource.HasKeys: true }) { actions.Add("reveal"); }
        return [.. actions];
    }
}
