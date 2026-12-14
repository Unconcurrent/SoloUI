namespace SoloUI.Controls;

internal enum FieldDraft : byte
{
    Standalone,
    Editing,
    Cancelled,
}

internal struct StringFieldDraft(string value)
{
    private string _value = value;
    private bool _cancelled;

    internal readonly string Value => _value;

    internal void Begin(TextField field, string value)
    {
        field.VerifyPartOwnerAccess();
        ArgumentNullException.ThrowIfNull(value);
        if (field.IsBusy) { throw new InvalidOperationException("A pending draft cannot be replaced."); }
        _value = value;
        _cancelled = false;
        field.ErrorText = "";
        field.Text = value;
    }

    internal Result<string, Exception> Commit(TextField field, CancellationToken cancellationToken)
    {
        field.VerifyPartOwnerAccess();
        if (_cancelled || cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        string error = field.ErrorText;
        if (error.Length != 0) { return new(new InvalidOperationException(error)); }
        _value = field.Text;
        return new(_value);
    }

    internal void Cancel(TextField field)
    {
        field.VerifyPartOwnerAccess();
        _cancelled = true;
        field.Text = _value;
        field.ErrorText = "";
    }
}
