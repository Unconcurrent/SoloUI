namespace SoloUI.Text;

/// <summary>Exposes the surface's existing text selection as copy and Select All commands on its owning control.</summary>
public sealed class Selection : ControlPart, ICopyTarget
{
    /// <summary>Creates a command target for the text visuals in the same control.</summary>
    public Selection() { }

    /// <inheritdoc/>
    public bool CanCopy => Owner is { Surface: { } surface } owner && surface.TextSelection.HasCopyableSelection(owner);

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> CopyAsync()
    {
        if (Owner is not { Surface: { } surface } owner) { return new(new Result<bool, Exception>(false)); }
        owner.VerifyPartOwnerAccess();
        return surface.TextSelection.CopySelectionAsync(owner);
    }

    /// <inheritdoc/>
    /// <remarks>Starting a selection gives content focus to the eligible owner.</remarks>
    public bool SelectAll()
    {
        if (Owner is not { Surface: { } surface } owner) { return false; }
        owner.VerifyPartOwnerAccess();
        return surface.TextSelection.SelectAllFor(owner, surface);
    }
}
