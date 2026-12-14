namespace SoloUI;

/// <summary>A composable part with one owning control at a time.</summary>
public abstract class ControlPart : IDisposable
{
    private bool _disposed;

    /// <summary>Gets the control that adopted this part, or null while it is unowned.</summary>
    public Control? Owner { get; private set; }

    /// <summary>Gets the source parts that must already belong to the same control when this part is adopted.</summary>
    protected virtual IReadOnlyList<ControlPart> Dependencies => [];

    /// <summary>Releases this part. Remove an adopted part from its owner before disposing it directly.</summary>
    public void Dispose()
    {
        if (Owner is not null)
        {
            throw new InvalidOperationException("Remove an adopted part before disposing it.");
        }

        DisposeCore();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases resources owned by this part.</summary>
    protected virtual void Dispose(bool disposing)
    {
    }

    internal IReadOnlyList<ControlPart> GetDependencies() => Dependencies;

    internal void VerifyAvailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Owner is not null)
        {
            throw new InvalidOperationException("The part already belongs to a control.");
        }
    }

    internal virtual void Adopted()
    {
    }

    internal virtual void Released()
    {
    }

    internal void Adopt(Control owner)
    {
        Owner = owner;
        var completed = false;
        try
        {
            Adopted();
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                Release();
            }
        }
    }

    internal void Release()
    {
        try
        {
            Released();
        }
        finally
        {
            Owner = null;
        }
    }

    private void DisposeCore()
    {
        if (!_disposed)
        {
            _disposed = true;
            Dispose(disposing: true);
        }
    }
}
