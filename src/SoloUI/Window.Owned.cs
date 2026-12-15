namespace SoloUI;

public partial class Window
{
    private bool? _hostOwnedWindows;

    /// <summary>Gets or sets whether new owned windows share this window's desktop client area.</summary>
    /// <remarks>Browser mounts always host their owned windows. Native desktop windows default to separate surfaces.</remarks>
    public bool HostOwnedWindows
    {
        get => _hostOwnedWindows ?? false;
        set => Set(ref _hostOwnedWindows, value, Affects.None);
    }

    internal void AddShelfEntry(Controls.Button button) => AddPart(button, above: true);

    /// <summary>Shows a modeless window above an existing owner. Closing the owner also closes this showing.</summary>
    /// <param name="owner">The shown window to own this one.</param>
    /// <returns>The showing result.</returns>
    public Result<PlatformException> Show(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        VerifyMutable();
        if (owner == this || owner.Host is not { IsRetiring: false, Surface: { } surface } parent ||
            owner.IsDisposingOrDisposed || Application.Current != parent.Application || Host is not null)
        {
            throw new InvalidOperationException("Show a new window with a different, live owner.");
        }
        return parent.Application.ShowWindow(this, owner, parent, surface, out var refusal) == WindowShowing.Refused && refusal is { } error
            ? new(error) : default;
    }
}
