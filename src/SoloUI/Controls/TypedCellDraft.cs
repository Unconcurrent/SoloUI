namespace SoloUI.Controls;

internal abstract class TypedCellDraft
{
    internal abstract Control Control { get; }

    internal abstract bool IsBusy { get; }

    internal abstract void SetError(string message);

    internal abstract void Cancel();

    internal abstract ValueTask<Result<Exception>> SaveAsync(Func<bool> stillCurrent);
}

internal sealed class TypedCellDraft<T>(long key, TableField<T> field, CellEditorBinding<T> binding) : TypedCellDraft
{
    internal override Control Control => binding.Control;

    internal override bool IsBusy => binding.Control.IsBusy || binding.Editor.IsBusy;

    internal override void SetError(string message) => binding.Editor.ErrorText = message;

    internal override void Cancel() => binding.Editor.Cancel();

    internal override async ValueTask<Result<Exception>> SaveAsync(Func<bool> stillCurrent)
    {
        using var busy = binding.Control.EnterBusyLease();
        var accepted = await binding.Editor.CommitAsync();
        if (!accepted.IsSuccess) { return new(accepted.Error); }
        if (!stillCurrent()) { return new(new OperationCanceledException("The cell editor was retired.")); }
        return await field.SaveAsync(key, accepted.Value);
    }
}
