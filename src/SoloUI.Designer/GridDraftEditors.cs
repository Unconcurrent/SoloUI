using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

internal abstract class GridDraft<T> : StackPanel, ICellEditor<T>
{
    private readonly Label _error = new() { Visible = false };

    protected GridDraft() => Controls.Add(_error);

    public abstract T Value { get; set; }
    public string ErrorText
    {
        get => _error.Text;
        set { _error.Text = value; _error.Visible = value.Length != 0; }
    }
    bool ICellEditor<T>.IsBusy => false;
    internal abstract bool IsDirty { get; }
    internal virtual void Accept(T value) => Value = value;
    internal string ErrorName { set => _error.Name = value; }

    public abstract ValueTask<Result<T, Exception>> CommitAsync(CancellationToken cancellationToken = default);
    public abstract void Cancel();

    protected static ValueTask<Result<T, Exception>> Invalid(string message) =>
        new(new Result<T, Exception>(new ArgumentException(message)));
}

internal sealed class GridCountDraft : GridDraft<int>
{
    private readonly NumericBox _input;
    private int _accepted;

    internal GridCountDraft(string name)
    {
        _input = new(Step) { Name = "Property" + name, VisibleCharacters = 10 };
        Controls.Insert(0, _input);
    }

    public override int Value
    {
        get => _accepted;
        set { _accepted = value; _input.Text = Format(value); ErrorText = string.Empty; }
    }

    internal override bool IsDirty => !TryCount(_input.Text, out int count) || count != _accepted;

    internal override void Accept(int value)
    {
        if (TryCount(_input.Text, out int draft) && draft == value)
        {
            _accepted = value;
            ErrorText = string.Empty;
        }
        else { Value = value; }
    }

    public override void Cancel() => Value = _accepted;

    public override ValueTask<Result<int, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) { return ValueTask.FromCanceled<Result<int, Exception>>(cancellationToken); }
        return TryCount(_input.Text, out int count)
            ? new(new Result<int, Exception>(count)) : Invalid("Enter a whole column count of at least one.");
    }

    private void Step(NumericBox input, int steps)
    {
        if (!TryCount(input.Text, out int count))
        {
            ErrorText = "Enter a whole column count of at least one.";
            return;
        }
        input.Text = Format((int)Math.Clamp((long)count + steps, 1, int.MaxValue));
        ErrorText = string.Empty;
    }

    private static bool TryCount(string text, out int count) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) &&
        count > 0 && !text.Contains('\0', StringComparison.Ordinal);

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
}

internal sealed class GridTracksDraft : GridDraft<IReadOnlyList<GridLength>>
{
    private static readonly string[] _kinds = ["Fit content", "Fixed size", "Share space"];
    private readonly StackPanel _tracks = new();
    private readonly List<Track> _entries = [];
    private readonly string _name;
    private readonly GridLength _default;
    private IReadOnlyList<GridLength> _accepted = [];

    internal GridTracksDraft(string name, GridLength defaultTrack)
    {
        Name = "Property" + name;
        _name = name;
        _default = defaultTrack;
        var add = new Button
        {
            Name = "AddProperty" + name,
            Text = name == nameof(Grid.ColumnWidths) ? "Add column width" : "Add row height",
            Style = ButtonStyle.Ghost,
        };
        add.Click += (_, _) =>
        {
            _ = Add(_default).Kind.Focus();
            Surface?.ReportValueChange(this);
            return default;
        };
        Controls.Insert(0, _tracks);
        Controls.Insert(1, add);
    }

    public override IReadOnlyList<GridLength> Value
    {
        get => _accepted;
        set
        {
            _accepted = value;
            // Reuse the surviving row controls so Apply can retain ordinary field focus.
            while (_entries.Count > value.Count) { Remove(_entries[^1]); }
            for (int index = 0; index < value.Count; index++)
            {
                if (index == _entries.Count) { Add(value[index]); }
                else { _entries[index].Set(value[index]); }
            }
            ErrorText = string.Empty;
        }
    }

    public override void Cancel() => Value = _accepted;

    internal override bool IsDirty
    {
        get
        {
            if (_entries.Count != _accepted.Count) { return true; }
            for (int index = 0; index < _entries.Count; index++)
            {
                if (!_entries[index].Matches(_accepted[index])) { return true; }
            }
            return false;
        }
    }

    internal override void Accept(IReadOnlyList<GridLength> value)
    {
        if (_entries.Count == value.Count && _entries.Select((entry, index) => entry.Matches(value[index])).All(static match => match))
        {
            _accepted = value;
            ErrorText = string.Empty;
        }
        else { Value = value; }
    }

    public override ValueTask<Result<IReadOnlyList<GridLength>, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<Result<IReadOnlyList<GridLength>, Exception>>(cancellationToken);
        }
        GridLength[] result = new GridLength[_entries.Count];
        for (int index = 0; index < _entries.Count; index++)
        {
            if (!_entries[index].TryRead(out result[index]))
            {
                return Invalid($"Track {index + 1} needs a finite Fixed size ≥ 0 or Share weight > 0.");
            }
        }
        return new(new Result<IReadOnlyList<GridLength>, Exception>(result));
    }

    private Track Add(GridLength value)
    {
        var entry = new Track(this);
        _entries.Add(entry);
        entry.Rename(_name, _entries.Count);
        entry.Set(value);
        _tracks.Controls.Add(entry);
        return entry;
    }

    private void Remove(Track entry)
    {
        int index = _entries.IndexOf(entry);
        if (index < 0) { return; }
        _entries.RemoveAt(index);
        _tracks.Controls.Remove(entry);
        entry.Dispose();
        for (; index < _entries.Count; index++) { _entries[index].Rename(_name, index + 1); }
    }

    private sealed class Track : StackPanel
    {
        private readonly Label _index = new();
        private readonly NumericBox _amount;
        private readonly Button _remove = new() { Text = "Remove", Style = ButtonStyle.Ghost };
        internal ComboBox Kind { get; } = new()
        {
            Items = _kinds,
            VisibleCharacters = 12,
            ToolTipText = "Fit content uses the natural size. Fixed size sets a size. Share space divides the remaining space by weight.",
        };

        internal Track(GridTracksDraft owner)
        {
            _amount = new(Step) { VisibleCharacters = 6 };
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                CrossAlignment = Alignment.Center,
                Controls = [_index, _remove],
            };
            var fields = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Controls = [Kind, _amount],
            };
            Controls.Add(actions);
            Controls.Add(fields);
            Kind.SelectionChanged += (_, _) => { RefreshKind(); return default; };
            _remove.Click += (_, _) =>
            {
                owner.Remove(this);
                owner.Surface?.ReportValueChange(owner);
                return default;
            };
        }

        internal void Rename(string name, int index)
        {
            _index.Text = name == nameof(Grid.ColumnWidths) ? $"Column {index}" : $"Row {index}";
            Kind.Name = name + "Kind" + index;
            _amount.Name = name + "Amount" + index;
            _remove.Name = "Remove" + name + index;
        }

        internal void Set(GridLength value)
        {
            Kind.SelectedIndex = (int)value.Kind;
            _amount.Text = value.Kind == GridLengthKind.Auto ? string.Empty : Format(value.Value);
            RefreshKind();
        }

        private void RefreshKind()
        {
            _amount.Visible = Kind.SelectedIndex != (int)GridLengthKind.Auto;
            _amount.Placeholder = Kind.SelectedIndex == (int)GridLengthKind.Fixed ? "Size" : "Weight";
        }

        internal bool Matches(GridLength value) => TryRead(out var draft) && draft == value;

        internal bool TryRead(out GridLength value)
        {
            value = GridLength.Auto;
            if (Kind.SelectedIndex == (int)GridLengthKind.Auto) { return true; }
            string text = _amount.Text;
            if (text.Contains('\0', StringComparison.Ordinal) ||
                !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float amount) ||
                !float.IsFinite(amount)) { return false; }
            if (Kind.SelectedIndex == (int)GridLengthKind.Fixed && amount >= 0) { value = GridLength.Fixed(amount); return true; }
            if (Kind.SelectedIndex == (int)GridLengthKind.Share && amount > 0) { value = GridLength.Share(amount); return true; }
            return false;
        }

        private void Step(NumericBox input, int steps)
        {
            if (!TryRead(out var track) && input.Text.Length != 0)
            {
                input.ErrorText = "Enter a finite track size or weight.";
                return;
            }
            float minimum = Kind.SelectedIndex == (int)GridLengthKind.Share ? 1 : 0;
            input.Text = Format(Math.Clamp(track.Value + steps, minimum, float.MaxValue));
            input.ErrorText = string.Empty;
        }

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
