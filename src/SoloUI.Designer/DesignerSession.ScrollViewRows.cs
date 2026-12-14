using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ScrollModeRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ScrollViewDraft _draft;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (ScrollMode Mode, MenuItem Item)[] _items;
        private readonly MenuItem _defaultChoice;
        private OpenScrollChoice? _opened;

        internal ScrollModeRow(DesignerSession session, ScrollViewDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            _choice.Name = "Property" + draft.Member.Name;
            _error.Name = draft.Member.Name + "ChoiceError";
            _choice.OpenChoices = Open;
            _items = Enum.GetValues<ScrollMode>().Select(mode => (mode, AddChoice(mode))).ToArray();

            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            string title = ReferenceEquals(draft.Member, _scrollHorizontal) ? "Horizontal scroll" : "Vertical scroll";
            Controls.Add(new Label { Text = title });
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        private ScrollView View => _draft.View;

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(View, this, _section)) { return; }
            var current = (ScrollMode)_draft.Entry.Read(View)!;
            bool declared = ScrollRequest(View, _draft.Entry) is not null;
            _choice.Text = declared ? current.ToString() : current + " (default)";
            foreach (var (mode, item) in _items) { item.Checked = declared && mode == current; }
            _defaultChoice.Checked = !declared;
        }

        private MenuItem AddChoice(ScrollMode mode)
        {
            var item = new MenuItem(mode.ToString());
            item.Click += (_, _) => Choose(mode);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !_session.CanEdit(View, this, _section, ShowError, _draft.Member)) { return default; }
            if (View.Attachment != _draft.Attachment)
            {
                ShowError(_retiredObjectMessage);
                return default;
            }
            Refresh();
            var basis = _draft.Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(ScrollMode? mode)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } pending ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, pending.Popup)) { return default; }
            if (pending.Basis != _draft.Read())
            {
                ShowError("The live scroll mode changed. Open the choices again.");
                return default;
            }
            _ = _draft.Commit(this, _section, ShowError, mode, reset: !mode.HasValue);
            Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct OpenScrollChoice(Popup Popup, ScrollBasis Basis);
    }

    private sealed class ScrollOffsetRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ScrollViewDraft _draft;
        private readonly StackPanel _section;
        private readonly NumericBox _x = new(StepCoordinate) { Name = "PropertyScrollOffsetX", HorizontalAlignment = Alignment.Stretch };
        private readonly NumericBox _y = new(StepCoordinate) { Name = "PropertyScrollOffsetY", HorizontalAlignment = Alignment.Stretch };
        private readonly InspectorValueMode _mode;
        private readonly Label _request = new() { Name = "ScrollOffsetRequest", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "ScrollOffsetError", Wrapping = TextWrapping.Wrap, Visible = false };
        private string _acceptedX = string.Empty;
        private string _acceptedY = string.Empty;
        private ScrollBasis _shown;

        internal ScrollOffsetRow(DesignerSession session, ScrollViewDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            Name = "PropertyScrollOffset";
            Controls.Add(new Label { Text = "Scroll offset" });
            Controls.Add(_request);
            var pair = new Grid { Columns = 2, HorizontalAlignment = Alignment.Stretch };
            pair.Controls.Add(Coordinate("X", _x));
            pair.Controls.Add(Coordinate("Y", _y));
            Controls.Add(pair);
            _mode = new("ScrollOffset", "Default origin") { Change = Commit };
            Controls.Add(_mode);
            Controls.Add(_error);
            session.BindInspectorCompletion(this, () => Commit(reset: false), () => _x.IsFocused || _y.IsFocused, () => Accept(),
                dirty: () => _x.Text != _acceptedX || _y.Text != _acceptedY);
            section.Controls.Add(this);
            Accept();
        }

        private static StackPanel Coordinate(string label, NumericBox input) =>
            new() { HorizontalAlignment = Alignment.Stretch, Controls = [new Label { Text = label }, input] };

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_draft.View, this, _section)) { return; }
            var live = _draft.Read();
            if (live == _shown) { return; }
            if (_x.Text == _acceptedX && _y.Text == _acceptedY) { Accept(keepEquivalent: true); }
            else { Show(live); }
        }

        private void Show(ScrollBasis live)
        {
            _shown = live;
            _mode.Observe(live.Live is not null);
            _request.Text = $"Live request {PointName(live.Live)}. Saved {PointName(live.Saved)}.";
        }

        private static string PointName(object? value) => value is PointF point
            ? FormattableString.Invariant($"{point.X:R}, {point.Y:R}") : "default origin";

        private void Accept(bool keepEquivalent = false)
        {
            _draft.Observe();
            Show(_draft.Observed);
            var point = (PointF)_draft.InitialValue!;
            _acceptedX = AcceptCoordinate(_x, point.X, keepEquivalent);
            _acceptedY = AcceptCoordinate(_y, point.Y, keepEquivalent);
            _x.ErrorText = _y.ErrorText = string.Empty;
            ShowError(string.Empty);
        }

        private ValueTask Commit(bool reset)
        {
            if (!_session.CanEdit(_draft.View, this, _section, ShowError, _draft.Member)) { return default; }
            if (!reset && !_draft.Admit(ShowError)) { return default; }
            object? requested = null;
            if (!reset)
            {
                ShowError(string.Empty);
                bool xValid = ReadCoordinate(_x, out float x);
                bool yValid = ReadCoordinate(_y, out float y);
                if (!xValid || !yValid) { return default; }
                requested = new PointF(x, y);
            }
            if (_draft.Commit(this, _section, ShowError, requested, reset)) { Accept(keepEquivalent: !reset); }
            else { Refresh(); }
            return default;
        }

        private static string AcceptCoordinate(NumericBox field, float value, bool keepEquivalent) =>
            InspectorDraftText.Accept(field, value.ToString("R", CultureInfo.InvariantCulture),
                keepEquivalent && ReadCoordinate(field, out float draft) && draft == value);

        private static void StepCoordinate(NumericBox field, int steps)
        {
            if (ReadCoordinate(field, out float value))
            {
                field.Text = Math.Clamp(value + steps, -float.MaxValue, float.MaxValue).ToString("R", CultureInfo.InvariantCulture);
            }
        }

        private static bool ReadCoordinate(NumericBox field, out float value)
        {
            string text = field.Text;
            bool valid = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !text.Contains('\0', StringComparison.Ordinal) && float.IsFinite(value);
            field.ErrorText = valid ? string.Empty : "Enter a finite number.";
            return valid;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }
    }
}
