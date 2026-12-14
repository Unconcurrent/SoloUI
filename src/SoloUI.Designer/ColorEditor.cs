using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

internal sealed class ColorEditor : StackPanel, ICellEditor<Color>, IInspectorDraft<Color>
{
    private readonly HexColorField _draft;
    private readonly Label _effective = new() { Name = "ColorEffective" };
    private readonly Label _declaration = new() { Name = "ColorDeclaration" };
    private readonly ColorSwatch _effectiveSwatch = new() { Name = "ColorEffectiveSwatch" };
    private Color _accepted;
    private string _acceptedText = string.Empty;

    internal ColorEditor(string member)
    {
        Name = "ColorRow" + member;
        _draft = new HexColorField("Property" + member, "ColorDraftSwatch", allowAlpha: true);
        Spacing = 4;
        Controls.Add(Line(_effectiveSwatch, _effective));
        Controls.Add(_declaration);
        Controls.Add(_draft);
    }

    public Color Value
    {
        get => _accepted;
        set => Accept(value);
    }

    public string ErrorText
    {
        get => _draft.Input.ErrorText;
        set => _draft.Input.ErrorText = value;
    }

    bool ICellEditor<Color>.IsBusy => false;

    internal bool IsDirty => _draft.Input.Text != _acceptedText;
    internal bool HasValueFocus => _draft.Input.IsFocused;

    internal void ShowLive(Color effective, Color declared)
    {
        _effective.Text = effective.IsEmpty ? "Effective: None" : "Effective: " + PrimitiveEditors.FormatColor(effective);
        _effectiveSwatch.Value = effective;
        _declaration.Text = declared.IsEmpty ? "Unset" : "Explicit: " + PrimitiveEditors.FormatColor(declared);
    }

    public void Accept(Color value)
    {
        _accepted = value;
        if (!value.IsEmpty && _draft.TryReadDraft(out var draft) && draft.ToArgb() == value.ToArgb())
        {
            _acceptedText = _draft.Input.Text;
        }
        else { Cancel(); }
    }

    public void Cancel()
    {
        _acceptedText = PrimitiveEditors.FormatColor(_accepted);
        _draft.SetDraft(_acceptedText);
    }

    public ValueTask<Result<Color, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<Result<Color, Exception>>(cancellationToken);
        }
        return new(_draft.TryReadDraft(out var value)
            ? new Result<Color, Exception>(value)
            : new(new ArgumentException("Enter #RRGGBB or #AARRGGBB.")));
    }

    private static StackPanel Line(ColorSwatch swatch, Control content) =>
        new() { Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center, Controls = [swatch, content] };
}
