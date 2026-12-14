namespace SoloUI;

/// <summary>Sets the reading-order boundary for selecting displayed text.</summary>
public enum TextSelectionBoundary
{
    /// <summary>Joins the enclosing selection scope.</summary>
    Unrestricted,
    /// <summary>Starts a scope containing this control and eligible descendants.</summary>
    ControlAndChildren,
    /// <summary>Starts a scope containing only this control's text.</summary>
    ControlOnly,
    /// <summary>Excludes the region from enclosing selection.</summary>
    Disabled,
}

public abstract partial class Control
{
    private TextSelectionBoundary? _selectionBoundary;
    private int _busyOperations;
    private BusyLease? _busyLeases;
    internal OperationPin? RowOperationPin { get; set; }

    internal bool IsInParkedItem()
    {
        for (Control? current = this; current is not null; current = current.Parent)
        {
            if (current.RowOperationPin is { IsParked: true }) { return true; }
        }
        return false;
    }

    internal void AdoptExistingBusyOperations(OperationPin pin)
    {
        for (var lease = _busyLeases; lease is not null; lease = lease.Next) { lease.Retain(pin); }
        foreach (var child in Children) { child.AdoptExistingBusyOperations(pin); }
    }

    internal OperationRetention? RetainOperationRows()
    {
        OperationRetention? retained = null;
        for (Control? current = this; current is not null; current = current.Parent)
        {
            if (current.RowOperationPin is { } pin) { retained = new(pin, retained); }
        }
        return retained;
    }

    /// <summary>Gets or sets the scope that this control contributes to text selection.</summary>
    public TextSelectionBoundary SelectionBoundary
    {
        get => _selectionBoundary ?? DefaultSelectionBoundary;
        set
        {
            if (value is < TextSelectionBoundary.Unrestricted or > TextSelectionBoundary.Disabled)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            if (Set(ref _selectionBoundary, value, Affects.Inherited | Affects.Paint))
            {
                InvalidateSelectionOrder();
            }
        }
    }

    /// <summary>Gets the selection scope used when this control has no explicit declaration.</summary>
    protected virtual TextSelectionBoundary DefaultSelectionBoundary
        => HasActivation || _composition?.InputAt(Input.InputBehaviorPhase.Activation) is not null
            ? TextSelectionBoundary.Disabled : TextSelectionBoundary.Unrestricted;

    /// <summary>Restores the default selection boundary for the control's composition.</summary>
    public void ResetSelectionBoundary()
    {
        if (Set(ref _selectionBoundary, null, Affects.Inherited | Affects.Paint))
        {
            InvalidateSelectionOrder();
        }
    }

    /// <summary>Gets whether an operation that owns this control is pending.</summary>
    public bool IsBusy => _busyOperations != 0;

    /// <summary>Marks a control-owned operation busy until the returned lease is disposed.</summary>
    /// <returns>A lease to dispose when the operation ends, normally with a using declaration.</returns>
    protected IDisposable EnterBusy() => EnterBusyLease();

    internal IDisposable EnterBusyLease()
    {
        VerifyMutable();
        var lease = new BusyLease(this, RetainOperationRows()) { Next = _busyLeases };
        _busyLeases = lease;
        BeginBusy();
        return lease;
    }

    internal void BeginBusy()
    {
        if (_busyOperations++ == 0)
        {
            SetFlags(InteractionFlags.Busy, on: true);
        }
    }

    internal void EndBusy()
    {
        if (--_busyOperations == 0 && !IsDisposingOrDisposed)
        {
            SetFlags(InteractionFlags.Busy, on: false);
            Surface?.Router.RequestHoverRefresh();
            Surface?.Router.ResolveCursor();
        }
    }

    private void DropBusyLease(BusyLease lease)
    {
        if (_busyLeases == lease) { _busyLeases = lease.Next; return; }
        for (var current = _busyLeases; current is not null; current = current.Next)
        {
            if (current.Next == lease) { current.Next = lease.Next; return; }
        }
    }

    private sealed class BusyLease(Control owner, OperationRetention? retained) : IDisposable
    {
        private Control? _owner = owner;
        private OperationRetention? _retained = retained;
        internal BusyLease? Next { get; set; }

        internal void Retain(OperationPin pin)
        {
            if (_retained?.Contains(pin) != true) { _retained = new(pin, _retained); }
        }

        public void Dispose()
        {
            if (_owner is { } control)
            {
                control.VerifyOwnerThread();
                _owner = null;
                control.DropBusyLease(this);
                Next = null;
                var retention = _retained;
                _retained = null;
                try { control.EndBusy(); }
                finally { retention?.Release(); }
            }
        }
    }
}

internal sealed class OperationPin(Action settled)
{
    internal int Count { get; private set; }
    internal bool IsParked { get; set; }
    internal void Retain() => Count++;
    internal void Release()
    {
        if (--Count == 0) { settled(); }
    }

    internal void FocusReleased()
    {
        if (Count == 0) { settled(); }
    }
}

internal sealed class OperationRetention
{
    private readonly OperationPin _pin;
    private readonly OperationRetention? _outer;

    internal OperationRetention(OperationPin pin, OperationRetention? outer)
    {
        _pin = pin;
        _outer = outer;
        pin.Retain();
    }

    internal void Release()
    {
        try { _pin.Release(); }
        finally { _outer?.Release(); }
    }

    internal bool Contains(OperationPin pin) => _pin == pin || _outer?.Contains(pin) == true;
}
