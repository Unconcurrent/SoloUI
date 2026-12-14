namespace SoloUI;

public abstract partial class Control
{
    private Control? _toolTip;
    private string? _toolTipText;
    private Control? _toolTipOwner;
    internal Control? LogicalToolTipOwner => _toolTipOwner;
    internal long DesignToolTipRevision { get; private set; }

    /// <summary>Gets or sets reusable informative content, which takes precedence over ToolTipText.</summary>
    /// <remarks>Content belongs to one host, is detached between showings, and is disposed with its host.</remarks>
    public Control? ToolTip
    {
        get => _toolTip;
        set
        {
            VerifyMutable();
            if (ReferenceEquals(value, _toolTip)) { return; }
            if (value is not null) { ValidateToolTip(value); }
            Control? previous = _toolTip;
            if (!Set(ref _toolTip, value, Affects.None, ReferenceEqualityComparer.Instance)) { return; }
            DesignToolTipRevision++;
            if (previous is not null) { previous._toolTipOwner = null; }
            if (value is not null) { value._toolTipOwner = this; }
            _window?.ToolTipContentChanged(this);
        }
    }

    /// <summary>Gets or sets informative plain text shown after the pointer rests, or null for none.</summary>
    public string? ToolTipText
    {
        get => _toolTipText;
        set
        {
            VerifyMutable();
            if (Set(ref _toolTipText, value, Affects.None) && _window is { } window)
            {
                window.ToolTipContentChanged(this);
                window.ActiveDesignSurface?.ToolTipTextChanged?.Invoke(this);
            }
        }
    }

    internal bool HasToolTip => _toolTip is not null || !string.IsNullOrEmpty(_toolTipText);

    private void ValidateToolTip(Control value)
    {
        value.VerifyPartOwnerAccess();
        if (value is SoloUI.Window or SoloUI.Popup || value._parent is not null
            || value._window is not null || value._toolTipOwner is not null)
        {
            throw new InvalidOperationException("Tooltip content must be detached and belong to no other host.");
        }
        ValidateToolTipOwnership(this, value);
    }

    private void ValidateToolTipAdoption(Control parent)
    {
        ValidateToolTipOwnership(parent, this);
        if (_toolTipOwner is { } owner && (parent is not ToolTipPopup popup || popup.HostOwner != owner))
        {
            throw new InvalidOperationException("The control is reserved as another control's tooltip.");
        }
    }

    private static void ValidateToolTipOwnership(Control parent, Control child)
    {
        // A shown tooltip also has a temporary popup parent; its host remains the owning edge of the logical tree.
        for (Control? owner = parent; owner is not null; owner = owner._toolTipOwner ?? owner._parent)
        {
            if (owner == child) { throw new InvalidOperationException("Tooltip ownership cannot form a cycle."); }
        }
    }

    private void ReleaseToolTip(ref CleanupFailures failures)
    {
        if (_toolTipOwner is { } owner)
        {
            _toolTipOwner = null;
            if (ReferenceEquals(owner._toolTip, this))
            {
                owner._toolTip = null;
                owner.DesignToolTipRevision++;
            }
            if (owner._window is { } window) { failures.Add(window.HideToolTipFor(owner)); }
        }
        Control? content = _toolTip;
        if (content is not null) { DesignToolTipRevision++; }
        _toolTip = null;
        _toolTipText = null;
        if (_window is { } current) { failures.Add(current.HideToolTipFor(this)); }
        if (content is not null)
        {
            content._toolTipOwner = null;
            failures.Add(content.DisposeCapturing());
        }
        if (this is Window root) { failures.Add(root.ReleaseToolTipPresenter()); }
    }
}
