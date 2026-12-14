namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private List<DesignLayoutRegistration>? _layoutRegistrations;

    /// <summary>Registers an exact application projection for an existing design subject and operation.</summary>
    /// <remarks>
    /// Supply every affected branch. The synchronous projection runs on the dispatcher and must not mutate live state.
    /// Supply final parent-relative bounds for each participant and ordered local paint for affected stock PaintBox content.
    /// Invalidate the registration when app-owned inputs change. The registration binds to its first showing and attachment.
    /// </remarks>
    public DesignLayoutRegistration RegisterLayoutProjection(Control owner, Control subject, DesignLayoutOperation operation,
        IEnumerable<Control> affectedRoots, Func<DesignLayoutRequest, DesignLayoutProjection?> project)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(affectedRoots);
        ArgumentNullException.ThrowIfNull(project);
        owner.VerifyPartOwnerAccess();
        if (!Enum.IsDefined(operation)) { throw new ArgumentOutOfRangeException(nameof(operation)); }
        var roots = affectedRoots.ToArray();
        if (roots.Length == 0 || Array.Exists(roots, static root => root is null))
        {
            throw new ArgumentException("Supply the exact affected branches.", nameof(affectedRoots));
        }
        var registration = new DesignLayoutRegistration(this, owner, subject, operation, roots, project);
        (_layoutRegistrations ??= []).Add(registration);
        owner.Window?.ActiveDesignSurface?.LayoutProjectionChanged?.Invoke();
        return registration;
    }

    internal (bool Claimed, DesignLayoutRegistration? Registration) FindLayoutProjection(Window window, Control subject,
        DesignLayoutOperation operation)
    {
        if (_layoutRegistrations is null) { return default; }
        DesignLayoutRegistration? candidate = null;
        foreach (var registration in _layoutRegistrations)
        {
            if (!ReferenceEquals(registration.Subject, subject) || registration.Operation != operation ||
                registration.Owner.Window is { } ownerWindow && !ReferenceEquals(ownerWindow, window)) { continue; }
            if (candidate is not null) { return (true, null); }
            candidate = registration;
        }
        return (candidate is not null, candidate);
    }

    internal void RemoveLayoutProjection(DesignLayoutRegistration registration) => _layoutRegistrations?.Remove(registration);
}

/// <summary>Controls the lifetime and application invalidation of an exact Designer projection.</summary>
public sealed class DesignLayoutRegistration : IDisposable
{
    private readonly DesignCatalog _catalog;
    private WindowHost? _host;
    private int _ownerAttachment;
    private int _subjectAttachment;

    internal DesignLayoutRegistration(DesignCatalog catalog, Control owner, Control subject, DesignLayoutOperation operation,
        Control[] roots, Func<DesignLayoutRequest, DesignLayoutProjection?> project)
    {
        _catalog = catalog;
        Owner = owner;
        Subject = subject;
        Operation = operation;
        Roots = roots;
        Project = project;
    }

    internal Control Owner { get; }
    internal Control Subject { get; }
    internal DesignLayoutOperation Operation { get; }
    internal Control[] Roots { get; }
    internal Func<DesignLayoutRequest, DesignLayoutProjection?> Project { get; }
    internal long Generation { get; private set; }
    internal bool IsDisposed { get; private set; }

    /// <summary>Schedules a fresh preview when application inputs change on the owner dispatcher.</summary>
    public void Invalidate()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        VerifyAccess();
        Advance();
    }

    /// <summary>Revokes this registration and withdraws any preview that depends on it.</summary>
    public void Dispose()
    {
        if (IsDisposed) { return; }
        VerifyAccess();
        IsDisposed = true;
        _catalog.RemoveLayoutProjection(this);
        Advance();
    }

    private void VerifyAccess()
    {
        if (_host is not { } host) { Owner.VerifyPartOwnerAccess(); }
        else if (!host.Application.Dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("Use the projection registration from its owner dispatcher.");
        }
    }

    private void Advance()
    {
        Generation++;
        Owner.Window?.ActiveDesignSurface?.LayoutProjectionChanged?.Invoke();
    }

    internal long ReadGeneration() => Generation;

    internal bool CanBind(WindowHost host) => !IsDisposed && !host.IsRetiring &&
        ReferenceEquals(Owner.Surface, host.Root) && ReferenceEquals(Subject.Surface, host.Root) &&
        (_host is null || IsCurrent(host));

    internal bool Bind(WindowHost host)
    {
        if (!CanBind(host)) { return false; }
        if (_host is null)
        {
            _host = host;
            _ownerAttachment = Owner.Attachment;
            _subjectAttachment = Subject.Attachment;
        }
        return IsCurrent(host);
    }

    internal bool IsCurrent(WindowHost host) => !IsDisposed && ReferenceEquals(_host, host) && !host.IsRetiring &&
        Owner.Attachment == _ownerAttachment && Subject.Attachment == _subjectAttachment;
}
