namespace SoloUI.Controls;

public partial class Button
{
    private readonly ValueChangeEvent<EventArgs> _textChanged;

    /// <summary>Occurs after Text changes, after OnTextChanged completes.</summary>
    public event UIHandler<EventArgs>? TextChanged
    {
        add => _textChanged.Add(value);
        remove => _textChanged.Remove(value);
    }

    /// <summary>Handles a caption change before the public event runs.</summary>
    /// <param name="e">Empty event arguments.</param>
    /// <returns>A task completing when the hook finishes.</returns>
    protected virtual ValueTask OnTextChanged(EventArgs e) => default;

}
