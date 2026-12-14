using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _gridSeparatorsMember =
        Grid.DesignInfo.Members.Single(static member => member.Name == nameof(Grid.Separators));
    private GridSeparatorsRow? _gridSeparatorsRow;

    private bool TryAddGridSeparatorsRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _gridSeparatorsMember) || !_catalog.UsesStockGridSeparatorsEditor || owner is not Grid grid)
        {
            return false;
        }
        _gridSeparatorsRow = new(this, grid, entry, section);
        return true;
    }

    private void OnInspectorGridSeparatorsChanged(Grid grid) => _gridSeparatorsRow?.RefreshTarget(grid);

    private sealed class GridSeparatorsRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Grid _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Popup? _surfacePopup;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertySeparators", HorizontalAlignment = Alignment.Start };
        private readonly Label _width = new() { Name = "GridSeparatorWidth" };
        private readonly Label _tracks = new() { Name = "GridSeparatorTracks", Wrapping = TextWrapping.Wrap };
        private readonly Label _gaps = new() { Name = "GridSeparatorGaps", Wrapping = TextWrapping.Wrap };
        private readonly MenuItem _none;
        private readonly MenuItem _between;
        private readonly MenuItem _around;
        private readonly MenuItem _defaultChoice;
        private State _shown;
        private int _revision;
        private OpenChoice? _opened;

        internal GridSeparatorsRow(DesignerSession session, Grid target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _surfacePopup = target.Surface?.Root as Popup;
            _none = AddChoice(GridSeparators.None);
            _between = AddChoice(GridSeparators.Between);
            _around = AddChoice(GridSeparators.BetweenAndAround);
            _choice.OpenChoices = Open;
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            Controls.Add(new Label { Text = "Separators" });
            Controls.Add(_choice);
            Controls.Add(_width);
            Controls.Add(_tracks);
            Controls.Add(_gaps);
            section.Controls.Add(this);
            Show(Read());
            if (_surfacePopup is not null)
            {
                _surfacePopup.Opened += OnShowingChanged;
                _surfacePopup.Closed += OnShowingChanged;
            }
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        internal bool NeedsRefresh => IsCurrent && _shown != Read();

        private State Read()
        {
            var basis = new Basis(_target.Separators, _target.Attachment, _entry.TryReadDeclared(_target, out _));
            float width = _target.EffectiveTheme.Metrics.BorderWidth;
            bool arranged = _target.HasArrangedTracks && !_target.IsLayoutDirty && _target.IsVisibleInTree &&
                _target.Surface?.Host is { Native: not null, IsRetiring: false };
            return new(basis, width, arranged ? new(_target.ArrangedRows.Length, _target.ArrangedColumns.Length) : null);
        }

        private static string NameOf(GridSeparators mode) => mode switch
        {
            GridSeparators.None => "None",
            GridSeparators.Between => "Between",
            _ => "Between and around",
        };

        private MenuItem AddChoice(GridSeparators mode)
        {
            var item = new MenuItem(NameOf(mode)) { Name = "SeparatorsChoice" + mode };
            item.Click += (_, _) => Choose(mode);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        internal void RefreshTarget(Grid target)
        {
            if (ReferenceEquals(_target, target)) { Refresh(); }
        }

        private ValueTask OnShowingChanged(object? sender, EventArgs args)
        {
            Refresh();
            return default;
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (_shown != current) { Show(current); }
        }

        private void Show(State state)
        {
            if (_shown.Basis != state.Basis) { _revision++; }
            _shown = state;
            var mode = state.Basis.Mode;
            bool declared = state.Basis.Declared;
            _choice.Text = declared ? NameOf(mode) : $"Default ({NameOf(mode)})";
            _none.Checked = declared && mode == GridSeparators.None;
            _between.Checked = declared && mode == GridSeparators.Between;
            _around.Checked = declared && mode == GridSeparators.BetweenAndAround;
            _defaultChoice.Checked = !declared;
            _width.Text = FormattableString.Invariant($"Theme border width: {state.Width:R}");
            _tracks.Text = state.Tracks is { } tracks
                ? FormattableString.Invariant($"Arranged rows: {tracks.Rows}, columns: {tracks.Columns}")
                : "Arranged tracks unavailable";
            _gaps.Text = DescribeGaps(state);
        }

        private static string DescribeGaps(State state)
        {
            if (state.Basis.Mode == GridSeparators.None) { return "Separators off"; }
            if (state.Width == 0) { return "Zero width: no separator paint"; }
            if (state.Tracks is not { } tracks) { return "Separator gaps unavailable"; }
            string interior = tracks switch
            {
                { Rows: > 1, Columns: > 1 } => "Interior gaps between rows and columns",
                { Rows: > 1 } => "Interior gaps between rows",
                { Columns: > 1 } => "Interior gaps between columns",
                _ => "No interior gaps",
            };
            return state.Basis.Mode == GridSeparators.BetweenAndAround ? interior + ". Perimeter requested." : interior;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, revision);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(GridSeparators? mode)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live separator mode changed. Open the choices again.");
                return default;
            }
            return mode is { } value ? Commit(() => _entry.SetValue(_target, value)) : Commit(() => _entry.Reset(_target));
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_target, _gridSeparatorsMember, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _gridSeparatorsMember);

        private void ShowError(string message) => _session._status.Text = message;

        protected override void Dispose(bool disposing)
        {
            if (disposing && _surfacePopup is not null)
            {
                _surfacePopup.Opened -= OnShowingChanged;
                _surfacePopup.Closed -= OnShowingChanged;
            }
            base.Dispose(disposing);
        }

        private readonly record struct Basis(GridSeparators Mode, int Attachment, bool Declared);
        private readonly record struct TrackCounts(int Rows, int Columns);
        private readonly record struct State(Basis Basis, float Width, TrackCounts? Tracks);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
