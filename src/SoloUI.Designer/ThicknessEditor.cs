using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

internal sealed class ThicknessEditor : StackPanel, ICellEditor<Thickness>, IInspectorDraft<Thickness>
{
    private static readonly string[] _sideNames = ["Left", "Top", "Right", "Bottom"];
    private static readonly (string Label, int Mask)[][] _groups =
    [
        [("Left", 1), ("Top", 2), ("Right", 4), ("Bottom", 8)],
        [("Horizontal", 5), ("Vertical", 10)],
        [("Uniform", 15)],
    ];

    private readonly string[] _sides = new string[4];
    private readonly List<ValueField> _fields = [];
    private readonly StackPanel _inputs = new();
    private readonly Label _message = new() { Name = "ThicknessError", Visible = false };
    private readonly Button[] _modeButtons;
    private Thickness _accepted;
    private Mode _mode;
    private bool _edited;

    internal ThicknessEditor()
    {
        _modeButtons = Enum.GetValues<Mode>().Select(CreateModeButton).ToArray();
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in _modeButtons) { modes.Controls.Add(button); }
        Controls.Add(modes);
        Controls.Add(_inputs);
        Controls.Add(_message);
    }

    public Thickness Value
    {
        get => _accepted;
        set => Present(value, compact: true);
    }

    public string ErrorText
    {
        get => _message.Text;
        set
        {
            _message.Text = value;
            _message.Visible = value.Length != 0;
        }
    }

    bool ICellEditor<Thickness>.IsBusy => false;

    internal bool IsDirty
    {
        get { Capture(); return _edited; }
    }

    internal bool HasValueFocus => _fields.Any(static entry => entry.Input.IsFocused);

    public void Accept(Thickness value)
    {
        Capture();
        if (_fields.Count == 0 || !ReadDraft(out var draft, out _) || draft != value)
        {
            Present(value, compact: false);
            return;
        }
        _accepted = value;
        _edited = false;
        ErrorText = string.Empty;
    }

    public void Cancel() => Present(_accepted, compact: false);

    public ValueTask<Result<Thickness, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) { return ValueTask.FromCanceled<Result<Thickness, Exception>>(cancellationToken); }
        Capture();
        return ReadDraft(out var value, out var error)
            ? new(new Result<Thickness, Exception>(value))
            : new(new Result<Thickness, Exception>(new ArgumentException(error)));
    }

    private Button CreateModeButton(Mode mode)
    {
        var button = new Button { Name = "ThicknessMode" + mode, Text = mode.ToString() };
        button.Click += (_, _) =>
        {
            if (_mode == mode) { return default; }
            Capture();
            if (!ReadDraft(out _, out var error))
            {
                ErrorText = error;
                return default;
            }
            ErrorText = string.Empty;
            ShowMode(mode);
            return default;
        };
        return button;
    }

    private void Present(Thickness value, bool compact)
    {
        _accepted = value;
        _edited = false;
        _sides[0] = Format(value.Left);
        _sides[1] = Format(value.Top);
        _sides[2] = Format(value.Right);
        _sides[3] = Format(value.Bottom);
        ErrorText = string.Empty;
        var mode = compact ? CompactMode(value) : _mode;
        if (_fields.Count == 0 || mode != _mode) { ShowMode(mode); }
        else
        {
            foreach (var field in _fields) { PresentField(field); }
        }
    }

    private void ShowMode(Mode mode)
    {
        _mode = mode;
        _fields.Clear();
        while (_inputs.Controls.Count != 0)
        {
            var former = _inputs.Controls[^1];
            _inputs.Controls.RemoveAt(_inputs.Controls.Count - 1);
            former.Dispose();
        }
        for (int index = 0; index < _modeButtons.Length; index++)
        {
            _modeButtons[index].Style = index == (int)mode ? ButtonStyle.Secondary : ButtonStyle.Ghost;
        }
        foreach (var (label, mask) in _groups[(int)mode])
        {
            var entry = new ValueField(new NumericBox(Step) { Name = "Thickness" + label }, mask);
            PresentField(entry);
            _fields.Add(entry);
            _inputs.Controls.Add(new Label { Text = label });
            _inputs.Controls.Add(entry.Input);
        }
    }

    private void PresentField(ValueField field)
    {
        string? text = CommonText(field.Mask);
        field.Input.Placeholder = text is null ? "Mixed" : string.Empty;
        field.Input.Text = text ?? string.Empty;
        field.Revision = field.Input.Document.Revision;
    }

    private string? CommonText(int mask)
    {
        string? first = null;
        for (int index = 0; index < _sides.Length; index++)
        {
            if (!Contains(mask, index)) { continue; }
            string text = _sides[index];
            if (first is null) { first = text; }
            else if (first != text && (!TryNumber(first, out float before) || !TryNumber(text, out float after) || before != after))
            {
                return null;
            }
        }
        return first;
    }

    private void Capture()
    {
        foreach (var field in _fields)
        {
            long revision = field.Input.Document.Revision;
            if (field.Revision == revision) { continue; }
            field.Revision = revision;
            _edited = true;
            for (int index = 0; index < _sides.Length; index++)
            {
                if (Contains(field.Mask, index)) { _sides[index] = field.Input.Text; }
            }
        }
    }

    private bool ReadDraft(out Thickness value, out string error)
    {
        Span<float> numbers = stackalloc float[4];
        for (int index = 0; index < _sides.Length; index++)
        {
            if (TryNumber(_sides[index], out numbers[index])) { continue; }
            _ = _fields.First(field => Contains(field.Mask, index)).Input.Focus();
            error = $"Enter a finite, nonnegative number for {_sideNames[index]}.";
            value = default;
            return false;
        }
        value = new(numbers[0], numbers[1], numbers[2], numbers[3]);
        error = string.Empty;
        return true;
    }

    private static bool Contains(int mask, int index) => (mask & (1 << index)) != 0;

    private static bool TryNumber(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value) && value >= 0;

    private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static void Step(NumericBox input, int steps)
    {
        float value = 0;
        if (input.Text.Length != 0 && !TryNumber(input.Text, out value))
        {
            input.ErrorText = "Enter a finite, nonnegative number.";
            return;
        }
        input.Text = Format(Math.Clamp(value + steps, 0, float.MaxValue));
        input.ErrorText = string.Empty;
    }

    private static Mode CompactMode(Thickness value) =>
        value.Left != value.Right || value.Top != value.Bottom ? Mode.Sides :
        value.Left != value.Top ? Mode.Paired : Mode.Uniform;

    private enum Mode { Sides, Paired, Uniform }

    private sealed class ValueField(NumericBox input, int mask)
    {
        internal NumericBox Input { get; } = input;
        internal int Mask { get; } = mask;
        internal long Revision { get; set; }
    }
}
