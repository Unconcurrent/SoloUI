using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember[] _columnMembers = [
        ColumnMember(nameof(TableColumn.Width)), ColumnMember(nameof(TableColumn.MinimumWidth)),
        ColumnMember(nameof(TableColumn.Alignment)), ColumnMember(nameof(TableColumn.Sortable)),
    ];

    private readonly List<ColumnReadout> _columnRows = [];

    private void OnInspectorColumnSortabilityDeclarationChanged(TableColumn column)
    {
        if (!ReferenceEquals(_selected, column)) { return; }
        foreach (var row in _columnRows)
        {
            if (row.Setting == ColumnSetting.Sortable) { row.Refresh(); }
        }
    }

    private static DesignMember ColumnMember(string name) => TableColumn.DesignInfo.Members.Single(member => member.Name == name);

    private static ColumnSetting? GetColumnSetting(DesignMember member)
    {
        int index = Array.IndexOf(_columnMembers, member);
        return index < 0 ? null : (ColumnSetting)index;
    }

    private bool TryAddTableColumnRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not TableColumn column || GetColumnSetting(member) is not { } setting) { return false; }

        var draft = new ColumnDraft(this, column, member, entry, setting);
        bool stock = setting switch
        {
            ColumnSetting.Alignment => _catalog.UsesStockAlignmentEditor,
            ColumnSetting.Sortable => _catalog.UsesStockBooleanEditor,
            _ => _catalog.UsesStockSingleEditor,
        };
        var readout = new ColumnReadout(this, draft, section);
        _columnRows.Add(readout);
        if (stock) { AddStockColumnRow(draft, section, readout); }
        else { AddRegisteredColumnRow(draft, section, readout); }
        return true;
    }

    private void AddStockColumnRow(ColumnDraft draft, StackPanel section, ColumnReadout readout)
    {
        StackPanel row = draft.Setting is ColumnSetting.Width or ColumnSetting.MinimumWidth
            ? new ColumnNumberRow(this, draft, section, readout)
            : new ColumnChoiceRow(draft, section, readout);
        section.Controls.Add(row);
        readout.Refresh();
    }

    private void AddRegisteredColumnRow(ColumnDraft draft, StackPanel section, ColumnReadout readout)
    {
        section.Controls.Add(new Label { Text = draft.Member.Name });
        section.Controls.Add(readout);
        readout.Refresh();
        PropertyEditor? editor;
        try { editor = CreatePropertyEditor(draft.Member, draft.Entry, draft.Requested(), multiline: false); }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = failure.Message });
            return;
        }
        if (editor is null) { return; }

        int request = 0;
        editor.Control.Name = "Property" + draft.Member.Name;
        section.Controls.Add(editor.Control);
        var mode = new InspectorValueMode(draft.Member.Name, "Default");
        section.Controls.Add(mode);
        mode.Observe(draft.Read().Live is not null);
        readout.RefreshInput = () => mode.Observe(draft.Read().Live is not null);
        mode.Change = useDefault =>
        {
            if (!useDefault) { return Apply(); }
            request++;
            if (draft.Commit(editor.Control, section, message => editor.ErrorText = message, null, reset: true))
            {
                Accept();
            }
            return default;
        };
        BindInspectorCompletion(editor.Control, Apply, () => IsInspectorControlCurrent(draft.Column, editor.Control, section),
            () => { request++; draft.Observe(); Accept(); });
        TrackPropertyDraft(editor, Apply);

        ValueTask Apply()
        {
            int submitted = ++request;
            void ShowError(string message) => editor.ErrorText = message;
            return ApplyGuardedDraftAsync(editor,
                () => submitted == request && draft.CanOpen(editor.Control, section, ShowError) && draft.Admit(ShowError),
                value => draft.Commit(editor.Control, section, ShowError, value, reset: false),
                Accept);
        }

        void Accept()
        {
            editor.Accept(draft.Entry, draft.Column);
            readout.Refresh();
        }
    }

    private static string? ColumnProblem(ColumnSetting setting, object? value) => setting switch
    {
        ColumnSetting.Width when value is float width && float.IsFinite(width) => null,
        ColumnSetting.MinimumWidth when value is float minimum && float.IsFinite(minimum) && minimum >= 0 => null,
        ColumnSetting.Alignment when value is Alignment.Start or Alignment.Center or Alignment.End => null,
        ColumnSetting.Sortable when value is bool => null,
        ColumnSetting.MinimumWidth => "Enter a finite nonnegative minimum width.",
        ColumnSetting.Width => "Enter a finite width.",
        ColumnSetting.Alignment => "Choose Start, Center or End.",
        _ => "Choose whether this column can sort.",
    };

    private static void ChangeColumn(TableColumn column, ColumnSetting setting, IDesignValue entry, object? value, bool reset)
    {
        if (!reset && ColumnProblem(setting, value) is { } problem) { throw new StaleHistoryException(problem); }
        object? expected = reset ? null : value;
        int revision = column.Revision(setting) + (Equals(ReadDeclaration(column, entry), expected) ? 0 : 1);
        if (reset) { entry.Reset(column); }
        else { entry.SetValue(column, value); }
        if (column.Revision(setting) != revision || !Equals(ReadDeclaration(column, entry), expected))
        {
            throw new StaleHistoryException("The application changed the column property during the edit.");
        }
    }

    private static object? ReadDeclaration(TableColumn column, IDesignValue entry) =>
        entry.TryReadDeclared(column, out var value) ? value : null;

    private sealed class ColumnDraft
    {
        private readonly DesignerSession _session;
        private ColumnBasis _observed;

        internal ColumnDraft(DesignerSession session, TableColumn column, DesignMember member, IDesignValue entry, ColumnSetting setting)
        {
            _session = session;
            Column = column;
            Member = member;
            Entry = entry;
            Setting = setting;
            Lifetime = ReadHostedTextLifetime(column, member);
            _observed = Read();
        }

        internal TableColumn Column { get; }
        internal DesignMember Member { get; }
        internal IDesignValue Entry { get; }
        internal ColumnSetting Setting { get; }
        internal HostedTextLifetime? Lifetime { get; }

        internal bool Current => Lifetime is { } expected && _session.HasCurrentHostedPlacement(Column, Member, expected);
        internal ColumnBasis Read() => new(Column.Revision(Setting), ReadDeclaration(Column, Entry),
            _session._document.Declaration(Column, Member)?.Value);
        internal object? Requested() => ReadDeclaration(Column, Entry) ?? DefaultValue();
        internal object? DefaultValue() => Setting == ColumnSetting.Width ? TableColumn.DefaultWidth : Entry.Read(Column);
        internal void Observe() => _observed = Read();

        internal bool CanOpen(Control row, StackPanel section, Action<string> error) =>
            _session.CanEdit(Column, row, section, error, Member) &&
            _session.CheckHostedTextLifetime(Column, Member, Lifetime, error);

        internal bool Admit(Action<string> error)
        {
            if (!_session.CheckHostedTextLifetime(Column, Member, Lifetime, error)) { return false; }
            var basis = Read();
            if (_observed == basis) { return true; }
            _observed = basis;
            error("The live column property changed. Review the draft and Apply again.");
            return false;
        }

        internal bool Commit(Control row, StackPanel section, Action<string> error, object? proposed, bool reset)
        {
            if (!CanOpen(row, section, error)) { return false; }
            if (!reset && ColumnProblem(Setting, proposed) is { } problem) { error(problem); return false; }
            bool committed = _session.EditValue(Column, Member, Entry, row, section, error,
                () => ChangeColumn(Column, Setting, Entry, proposed, reset), hosted: Lifetime);
            if (committed) { Observe(); }
            return committed;
        }
    }

    private readonly record struct ColumnBasis(int Revision, object? Live, object? Saved);

    private sealed class ColumnReadout : Label
    {
        private readonly DesignerSession _session;
        private readonly ColumnDraft _draft;
        private readonly StackPanel _section;

        internal ColumnReadout(DesignerSession session, ColumnDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            Name = draft.Member.Name + "ColumnReadout";
            Wrapping = TextWrapping.Wrap;
        }

        private ColumnPresentation? _shown;
        private bool Current => Parent is { } parent &&
            _session.IsInspectorControlCurrent(_draft.Column, parent == _section ? this : parent, _section);
        internal ColumnSetting Setting => _draft.Setting;
        internal Action? RefreshInput { get; set; }
        internal bool NeedsRefresh => Current && _shown != Read();

        internal void Refresh()
        {
            if (!Current) { return; }
            var state = Read();
            _shown = state;
            Text = state is { } live ? Describe(live) : "Original column membership retired.";
            if (state.HasValue) { RefreshInput?.Invoke(); }
        }

        private ColumnPresentation? Read()
        {
            if (!_draft.Current) { return null; }
            var basis = _draft.Read();
            object? requested = basis.Live ?? _draft.DefaultValue();
            var column = _draft.Column;
            var table = column.Table;
            return _draft.Setting switch
            {
                ColumnSetting.Width => new(basis, requested, column.Width, table?.ReadSettledColumn(column), SortDirection.None),
                ColumnSetting.Sortable when table is not null && table.SortColumn == column =>
                    new(basis, requested, 0, null, table.SortDirection),
                _ => new(basis, requested, 0, null, SortDirection.None),
            };
        }

        private string Describe(ColumnPresentation state)
        {
            string live = (state.Basis.Live is null ? "Default: " : "Requested: ") + Format(state.Requested);
            string saved = "Saved: " + Format(state.Basis.Saved);
            string detail = _draft.Setting switch
            {
                ColumnSetting.Width => WidthText(state),
                ColumnSetting.Sortable => state.Sort == SortDirection.None ? "No active sort" : "Active sort: " + state.Sort,
                _ => string.Empty,
            };
            return detail.Length == 0 ? $"{live}. {saved}." : $"{live}. {saved}. {detail}.";
        }

        private static string Format(object? value) => value switch
        {
            null => "Unset",
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            bool allowed => allowed ? "Allow" : "Disallow",
            _ => value.ToString() ?? string.Empty,
        };

        private static string WidthText(ColumnPresentation state)
        {
            string width = "Effective width: " + Format(state.EffectiveWidth);
            if (state.Slot is not { } slot) { return width + ". Settled slot unavailable"; }
            string geometry = FormattableString.Invariant($"X {slot.Left:G9}, visible {slot.Visible:G9} of {slot.Width:R}");
            return width + ". " + geometry;
        }

        private readonly record struct ColumnPresentation(ColumnBasis Basis, object? Requested, float EffectiveWidth,
            TableView.SettledColumn? Slot, SortDirection Sort);
    }

    private sealed class ColumnNumberRow : StackPanel
    {
        private readonly ColumnDraft _draft;
        private readonly StackPanel _section;
        private readonly ColumnReadout _readout;
        private readonly NumericBox _input;
        private readonly InspectorValueMode _mode;
        private long _acceptedRevision;

        internal ColumnNumberRow(DesignerSession session, ColumnDraft draft, StackPanel section, ColumnReadout readout)
        {
            _draft = draft;
            _section = section;
            _readout = readout;
            _input = new(Step) { Name = "Property" + draft.Member.Name };
            session.TrackInspectorDraft(_input, () => _input.Document.Revision != _acceptedRevision, () => Commit(reset: false));
            _input.KeyDown += (_, args) =>
            {
                if (args.Handled || args.IsRepeat) { return default; }
                if (args.Key == Key.Escape)
                {
                    args.Handled = true;
                    _acceptedRevision = _input.Document.Revision;
                    RefreshClean(forceFormat: true);
                    ShowError(string.Empty);
                    return default;
                }
                if (args.Key is not (Key.Enter or Key.NumpadEnter)) { return default; }
                args.Handled = true;
                return Commit(reset: false);
            };
            Controls.Add(new Label { Text = draft.Member.Name });
            Controls.Add(readout);
            Controls.Add(_input);
            _mode = new(draft.Member.Name, "Default") { Change = Commit };
            Controls.Add(_mode);
            readout.RefreshInput = RefreshClean;
            RefreshClean();
        }

        private void ShowError(string message) => _input.ErrorText = message;

        private void RefreshClean() => RefreshClean(forceFormat: false);

        private void RefreshClean(bool forceFormat)
        {
            _mode.Observe(_draft.Read().Live is not null);
            if (_input.Document.Revision != _acceptedRevision) { return; }
            float requested = (float)_draft.Requested()!;
            InspectorDraftText.Accept(_input, requested.ToString("R", CultureInfo.InvariantCulture),
                !forceFormat && TryRead(_input.Text, out float typed) && typed == requested);
            _acceptedRevision = _input.Document.Revision;
            _draft.Observe();
        }

        internal ValueTask Commit(bool reset)
        {
            if (!reset && !_draft.Admit(ShowError)) { return default; }
            float value = 0;
            if (!reset && !TryRead(_input.Text, out value))
            {
                ShowError("Enter a finite number.");
                return default;
            }
            if (_draft.Commit(this, _section, ShowError, value, reset))
            {
                _acceptedRevision = _input.Document.Revision;
                if (reset) { RefreshClean(forceFormat: true); }
                _readout.Refresh();
            }
            return default;
        }

        private void Step(NumericBox input, int steps)
        {
            if (!TryRead(input.Text, out float value)) { ShowError("Enter a finite number."); return; }
            float min = _draft.Setting == ColumnSetting.MinimumWidth ? 0 : -float.MaxValue;
            input.Text = Math.Clamp(value + steps, min, float.MaxValue).ToString("R", CultureInfo.InvariantCulture);
            ShowError(string.Empty);
        }

        private static bool TryRead(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value) && !text.Contains('\0', StringComparison.Ordinal);
    }

    private sealed class ColumnChoiceRow : StackPanel
    {
        private readonly ColumnDraft _draft;
        private readonly StackPanel _section;
        private readonly ColumnReadout _readout;
        private readonly InspectorChoiceField _button = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (object Value, MenuItem Item)[] _options;
        private readonly MenuItem _defaultChoice;
        private (Popup Popup, ColumnBasis Basis)? _opened;

        internal ColumnChoiceRow(ColumnDraft draft, StackPanel section, ColumnReadout readout)
        {
            _draft = draft;
            _section = section;
            _readout = readout;
            _button.Name = "Property" + draft.Member.Name;
            _error.Name = draft.Member.Name + "ColumnError";
            _button.OpenChoices = Open;
            _options = draft.Setting == ColumnSetting.Alignment
                ? [Option(Alignment.Start, "Start"), Option(Alignment.Center, "Center"), Option(Alignment.End, "End")]
                : [Option(true, "Allow"), Option(false, "Disallow")];
            Controls.Add(new Label { Text = draft.Member.Name });
            Controls.Add(readout);
            _defaultChoice = AddDefaultChoice(_button, "Default", () => Choose(null));
            Controls.Add(_button);
            Controls.Add(_error);
            readout.RefreshInput = RefreshChoice;
        }

        private (object, MenuItem) Option(object value, string caption)
        {
            var item = new MenuItem(caption);
            _button.Choices.Controls.Add(item);
            item.Click += (_, _) => Choose(value);
            return (value, item);
        }

        private void RefreshChoice()
        {
            var effective = _draft.Requested();
            bool declared = _draft.Read().Live is not null;
            _defaultChoice.Checked = !declared;
            foreach (var (value, item) in _options)
            {
                bool matches = Equals(value, effective);
                item.Checked = declared && matches;
                if (matches) { _button.Text = declared ? item.Text : "Default (" + item.Text + ")"; }
            }
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_button.Choices.IsOpen || !_draft.CanOpen(this, _section, ShowError)) { return default; }
            RefreshChoice();
            var basis = _draft.Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var opened = OpenInspectorChoices(_button.Choices, _button, keyboard, invocation);
            if (!opened.IsSuccess) { ShowError(opened.Error.Message); }
            else if (_button.Choices.ShowingPopup is { IsOpen: true } popup) { _opened = (popup, basis); }
            return default;
        }

        private ValueTask Choose(object? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } current ||
                !ReferenceEquals(_button.Choices.ShowingPopup, current.Popup) || !_draft.CanOpen(this, _section, ShowError))
            {
                return default;
            }
            if (current.Basis != _draft.Read())
            {
                ShowError("The live column property changed. Open the choices again.");
                return default;
            }
            _ = _draft.Commit(this, _section, ShowError, value, reset: value is null);
            _readout.Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }
    }
}
