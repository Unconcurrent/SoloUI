using System.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public partial class DatePicker
{
    private enum CalendarLevel { Day, Month, Year, Century }

    private sealed partial class CalendarView : Control
    {
        private readonly DatePicker _field;
        private readonly FieldIcon _previous;
        private readonly FieldIcon _next;
        private readonly Label _heading = new CalendarHeading()
        {
            Focusable = false,
            HorizontalTextAlignment = Alignment.Center,
            TextSelectable = false,
        };
        private readonly Label[] _weekdays = new Label[7];
        private readonly CalendarCell[] _cells = new CalendarCell[42];
        private ContinuousDateOnly _anchor;
        private long _presentation;
        private CalendarLevel _level;
        private bool _wideRows;
        private bool _largeYear;
        private readonly bool _browseOnly;
        private (Control Target, long Presentation, int Gesture)? _browsePress;

        internal CalendarView(DatePicker field, bool browseOnly = false)
        {
            _field = field;
            _browseOnly = browseOnly;
            _previous = new("chevron-left", (_, _) => { Page(-1); return default; });
            _next = new("chevron-right", (_, _) => { Page(1); return default; });
            _ = new Press(_heading, (_, _) => { ZoomOut(); return default; });
            AddPart(_previous, above: true);
            AddPart(_heading, above: true);
            AddPart(_next, above: true);
            for (int index = 0; index < _weekdays.Length; index++)
            {
                var label = new WeekdayLabel { HorizontalTextAlignment = Alignment.Center, TextSelectable = false };
                _weekdays[index] = label;
                AddPart(label, above: true);
            }
            for (int index = 0; index < _cells.Length; index++)
            {
                var cell = new CalendarCell(this);
                _cells[index] = cell;
                AddPart(cell, above: true);
            }
        }

        protected override bool DefaultFocusable => true;
        protected override bool DefaultTabStop => true;
        protected override TextSelectionBoundary DefaultSelectionBoundary => TextSelectionBoundary.Disabled;
        protected override Color DefaultBackColor(Theme theme) => theme.Background;
        protected internal override bool PaintsOwnFocusIndicator => true;

        private int GridColumns => _level switch
        {
            CalendarLevel.Day => 7,
            _ when _wideRows => 1,
            CalendarLevel.Century => 2,
            _ => 3,
        };
        private int PageSize => _wideRows ? 6 : 12;
        private DateCalendar Mode => _field.CalendarMode;
        private CivilDateComponents LabelOfAnchor => _anchor.GetComponents(Mode);

        internal void Show(ContinuousDateOnly date)
        {
            _anchor = date;
            _level = CalendarLevel.Day;
            RefreshPresentation();
        }

        internal void RefreshPresentation()
        {
            _presentation++;
            // Complete the native gesture on Up while retiring the cell's old activation.
            if (Surface?.Router.Capture is CalendarCell cell && cell.Parent == this) { cell.RetirePress(); }
            var label = LabelOfAnchor;
            _largeYear = label.Year >= 100_000;
            _wideRows = _largeYear && _level is CalendarLevel.Year or CalendarLevel.Century;
            bool days = _level == CalendarLevel.Day;
            foreach (var weekday in _weekdays) { weekday.Visible = days; }
            if (days) { ShowDays(label); }
            else { ShowBuckets(label); }

            _previous.Enabled = PageTarget(-1) != AnchorIndex(label);
            _next.Enabled = PageTarget(1) != AnchorIndex(label);
            Invalidate(Affects.Measure);
            Invalidate(Affects.Paint);
        }

        protected override SizeF MeasureCore(SizeF available)
        {
            var metrics = EffectiveTheme.Metrics;
            int columnsOfSpace = _largeYear ? 12 : _level == CalendarLevel.Century ? 9 : 7;
            float height = metrics.ControlHeight;
            SizeF room = new(float.PositiveInfinity, height);
            float width = Math.Max(columnsOfSpace * height, _heading.Measure(room).Width + 2 * height);
            if (_level != CalendarLevel.Day)
            {
                foreach (var cell in _cells)
                {
                    if (cell.Visible) { width = Math.Max(width, cell.Measure(room).Width * GridColumns); }
                }
            }
            return new(width + 2 * metrics.FieldPadding, 8 * height + 2 * metrics.FieldPadding);
        }

        protected override void ArrangeCore(SizeF size)
        {
            var metrics = EffectiveTheme.Metrics;
            float pad = metrics.FieldPadding;
            float width = Math.Max(0, size.Width - pad * 2);
            float cellHeight = Math.Min(metrics.ControlHeight, Math.Max(0, (size.Height - pad * 2) / 8));
            float iconWidth = Math.Min(cellHeight, width / 2);
            _previous.ArrangeExact(new(pad, pad, iconWidth, cellHeight));
            _heading.ArrangeExact(new(pad + iconWidth, pad, width - iconWidth * 2, cellHeight));
            _next.ArrangeExact(new(pad + width - iconWidth, pad, iconWidth, cellHeight));
            int columns = GridColumns;
            float cellWidth = width / columns;
            bool days = _level == CalendarLevel.Day;
            if (days)
            {
                for (int index = 0; index < _weekdays.Length; index++)
                {
                    _weekdays[index].ArrangeExact(new(pad + index * cellWidth, pad + cellHeight, cellWidth, cellHeight));
                }
            }
            int firstRow = days ? 2 : 1;
            for (int index = 0; index < _cells.Length; index++)
            {
                if (!_cells[index].Visible) { continue; }
                _cells[index].ArrangeExact(new(pad + (index % columns) * cellWidth,
                    pad + (index / columns + firstRow) * cellHeight, cellWidth, cellHeight));
            }
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            Navigate(e);
            return default;
        }

        internal void Navigate(KeyEventArgs e)
        {
            if (e.Modifiers == KeyModifiers.Control && e.Key == Key.Up)
            {
                ZoomOut();
                e.Handled = true;
                return;
            }
            if (e.Modifiers != KeyModifiers.None) { return; }
            switch (e.Key)
            {
                case Key.Left: Move(-1); break;
                case Key.Right: Move(1); break;
                case Key.Up: Move(-GridColumns); break;
                case Key.Down: Move(GridColumns); break;
                case Key.PageUp: Page(-1); break;
                case Key.PageDown: Page(1); break;
                case Key.Home when _level != CalendarLevel.Day: MoveToPageEdge(last: false); break;
                case Key.End when _level != CalendarLevel.Day: MoveToPageEdge(last: true); break;
                case Key.Enter or Key.NumpadEnter: DrillDown(_anchor); break;
                case Key.Escape when !_browseOnly: _field.DismissCalendar(); break;
                default: return;
            }
            e.Handled = true;
        }

        internal void NavigatePointer(InputRouter router, DesignSurface design, PointerEventArgs pointer)
        {
            if (pointer.Button == PointerButton.None) { return; }
            var pressed = _browsePress;
            _browsePress = null;
            if (pointer.Button != PointerButton.Left || pointer.Modifiers != KeyModifiers.None || pointer.OutsideSurface ||
                !router.HasPointerGesture(pointer) || router.HitTest(pointer.WindowPosition) is not { CanTakeInput: true } target ||
                !ReferenceEquals(target.Parent, this) || !ReferenceEquals(target, router.Capture))
            {
                return;
            }
            if (router.IsCurrentDesignPress(design, pointer))
            {
                _browsePress = (target, _presentation, pointer.Gesture);
            }
            else if (pointer.Buttons == PointerButtons.None && pressed is { } basis &&
                basis.Gesture == pointer.Gesture && basis.Presentation == _presentation && ReferenceEquals(basis.Target, target))
            {
                if (ReferenceEquals(target, _previous)) { Page(-1); }
                else if (ReferenceEquals(target, _next)) { Page(1); }
                else if (ReferenceEquals(target, _heading)) { ZoomOut(); }
                else if (target is CalendarCell cell) { DrillDown(cell.Day); }
            }
        }

        private void ShowDays(CivilDateComponents label)
        {
            var format = _field.Format;
            var culture = _field.Culture.DateTimeFormat;
            int firstWeekday = (int)culture.FirstDayOfWeek;
            for (int index = 0; index < _weekdays.Length; index++)
            {
                _weekdays[index].Text = culture.GetAbbreviatedDayName((DayOfWeek)((firstWeekday + index) % 7));
            }

            long monthIndex = CivilDateMath.MonthIndex(label);
            Int128 month = CivilDateMath.StartOfMonth(monthIndex, Mode);
            Int128 end = CivilDateMath.StartOfMonth(monthIndex + 1, Mode);
            Int128 top = month - (((int)CivilDateMath.Weekday(month) - firstWeekday + 7) % 7);
            _heading.Text = format.MonthName(label.Month) + " " + YearText(label, requireEra: false);
            var today = Today;
            for (int index = 0; index < _cells.Length; index++)
            {
                Int128 number = top + index;
                if (number < long.MinValue || number > long.MaxValue) { _cells[index].Visible = false; continue; }
                var day = new ContinuousDateOnly((long)number);
                bool inMonth = number >= month && number < end;
                _cells[index].Present(day, format.Number(day.GetComponents(Mode).Day), inMonth, day == today,
                    day == _field.Value, day == _anchor);
            }
        }

        private void ShowBuckets(CivilDateComponents label)
        {
            long index = AnchorIndex(label);
            var (first, end) = PageBounds(label);
            _heading.Text = _level switch
            {
                CalendarLevel.Month => YearText(label, requireEra: true),
                CalendarLevel.Year => RangeText(first, end - 1),
                _ => RangeText(first * 100 + 1, end * 100),
            };
            long selected = AnchorIndex(_field.Value.GetComponents(Mode));
            long today = AnchorIndex(Today.GetComponents(Mode));
            var (min, max) = IndexBounds();
            for (int cell = 0; cell < _cells.Length; cell++)
            {
                long item = first + cell;
                if (item >= end || item < min || item > max)
                {
                    _cells[cell].Visible = false;
                    continue;
                }
                var day = Pick(item, label, forward: item >= index);
                string text = _level switch
                {
                    CalendarLevel.Month => _field.Format.MonthName((int)(item - first) + 1, abbreviated: true),
                    CalendarLevel.Year => YearText(CivilDateMath.CivilLabel(item), requireEra: true),
                    _ => RangeText(item * 100 + 1, (item + 1) * 100),
                };
                _cells[cell].Present(day, text, true, item == today, item == selected, item == index);
            }
        }

        private string YearText(CivilDateComponents date, bool requireEra)
        {
            string year = _field.Format.Number(date.Year, date.Year < 100 && !requireEra ? 4 : 1);
            return requireEra || date.Era == DateEra.BeforeChrist ? year + " " + _field.Format.EraName(date.Era) : year;
        }

        private string RangeText(long first, long last)
        {
            var a = CivilDateMath.CivilLabel(first);
            var b = CivilDateMath.CivilLabel(last);
            string start = a.Era == b.Era ? _field.Format.Number(a.Year) : YearText(a, requireEra: true);
            return start + " – " + YearText(b, requireEra: true);
        }

        private (long First, long End) PageBounds(CivilDateComponents label)
        {
            long year = CivilDateMath.YearIndex(label);
            if (_level == CalendarLevel.Month) { return (year * 12, year * 12 + 12); }
            if (_level == CalendarLevel.Century)
            {
                long start = CivilDateMath.FloorQuotient(CivilDateMath.CenturyIndex(label), PageSize) * PageSize;
                return (start, start + PageSize);
            }
            long century = CivilDateMath.CenturyIndex(label) * 100 + 1;
            long first = century + (year - century) / PageSize * PageSize;
            return (first, Math.Min(first + PageSize, century + 100));
        }

        private long AnchorIndex(CivilDateComponents label) => _level switch
        {
            CalendarLevel.Day or CalendarLevel.Month => CivilDateMath.MonthIndex(label),
            CalendarLevel.Year => CivilDateMath.YearIndex(label),
            _ => CivilDateMath.CenturyIndex(label),
        };

        private (long Min, long Max) IndexBounds() =>
            (AnchorIndex(ContinuousDateOnly.MinValue.GetComponents(Mode)), AnchorIndex(ContinuousDateOnly.MaxValue.GetComponents(Mode)));

        private long PageTarget(int direction)
        {
            var label = LabelOfAnchor;
            long index = AnchorIndex(label);
            var (min, max) = IndexBounds();
            if (_level == CalendarLevel.Day) { return Math.Clamp(index + direction, min, max); }
            var (first, end) = PageBounds(label);
            if (direction < 0) { return first <= min ? index : Math.Clamp(first - 1, min, max); }
            return end > max ? index : Math.Clamp(end, min, max);
        }

        private void Page(int direction)
        {
            var label = LabelOfAnchor;
            long next = PageTarget(direction);
            if (next != AnchorIndex(label)) { SetAnchor(Pick(next, label, forward: direction > 0)); }
        }

        private void MoveToPageEdge(bool last)
        {
            var label = LabelOfAnchor;
            var (first, end) = PageBounds(label);
            var (min, max) = IndexBounds();
            SetAnchor(Pick(Math.Clamp(last ? end - 1 : first, min, max), label, last));
        }

        private void Move(int offset)
        {
            var label = LabelOfAnchor;
            if (_level == CalendarLevel.Day)
            {
                SetAnchor(CivilDateMath.ClampDay((Int128)_anchor.DayNumber + offset));
                return;
            }
            var (min, max) = IndexBounds();
            long target = AnchorIndex(label) + offset;
            if (target >= min && target <= max) { SetAnchor(Pick(target, label, forward: offset > 0)); }
        }

        private ContinuousDateOnly Pick(long index, CivilDateComponents from, bool forward)
        {
            long year;
            int month;
            if (_level is CalendarLevel.Day or CalendarLevel.Month) { (year, month) = CivilDateMath.FromMonthIndex(index); }
            else if (_level == CalendarLevel.Year) { (year, month) = (index, from.Month); }
            else
            {
                long first = index * 100 + 1;
                long last = first + 99;
                long current = CivilDateMath.YearIndex(from);
                year = current >= first && current <= last ? current : index < 0 ? last : first;
                year = Math.Clamp(year, CivilDateMath.YearIndex(ContinuousDateOnly.MinValue.GetComponents(Mode)),
                    CivilDateMath.YearIndex(ContinuousDateOnly.MaxValue.GetComponents(Mode)));
                month = from.Month;
            }
            return CivilDateMath.PickDay(year, month, from.Day, Mode, forward);
        }

        private void SetAnchor(ContinuousDateOnly day)
        {
            if (_anchor == day) { return; }
            _anchor = day;
            RefreshPresentation();
        }

        private void ZoomOut()
        {
            if (_level == CalendarLevel.Century) { return; }
            _level++;
            RefreshPresentation();
        }

        private void DrillDown(ContinuousDateOnly day)
        {
            if (_level == CalendarLevel.Day)
            {
                if (!_browseOnly) { _field.ChooseDay(day); }
                return;
            }
            _level--;
            _anchor = day;
            RefreshPresentation();
        }

        private sealed class WeekdayLabel : Label
        {
            protected override Text.Font? DefaultFont(Theme theme) => theme.SmallFont;
            protected override Color DefaultForeColor(Theme theme) => theme.MutedForeground;
        }

        private sealed partial class CalendarCell : Label
        {
            private readonly CalendarView _calendar;
            private ContinuousDateOnly _value;
            private (long Presentation, ContinuousDateOnly Day)? _admitted;
            private (long Contact, long Presentation, ContinuousDateOnly Day)? _touchAdmission;
            private bool _primary;
            private bool _chosen;
            private bool _today;
            private bool _highlighted;

            internal CalendarCell(CalendarView calendar)
            {
                _calendar = calendar;
                HorizontalTextAlignment = Alignment.Center;
                VerticalTextAlignment = Alignment.Center;
                Padding = new(0);
                _ = new Press(this, Choose);
                Composition.Add(new PreparedRectangles(PrepareFace, capacity: 1) { TintFillWithState = true },
                    CompositionLayer.Background);
            }

            protected override bool DefaultFocusable => false;
            protected override bool DefaultPointerFocusable => false;
            protected override Color DefaultForeColor(Theme theme)
                => _chosen ? theme.PrimaryForeground : _primary ? theme.Foreground : theme.MutedForeground;

            protected override ValueTask OnPointerDown(PointerEventArgs e)
            {
                if (e.Button == PointerButton.Left) { _admitted = (_calendar._presentation, _value); }
                return base.OnPointerDown(e);
            }

            internal override TouchGestures DirectTouchGestures => TouchGestures.Tap;
            internal override bool UsesDefaultTouchActivation => false;

            protected override void OnTouchGesture(in TouchGesture gesture)
            {
                if (gesture.Phase == TouchGesturePhase.Started && _touchAdmission is null)
                {
                    _touchAdmission = (gesture.ContactId, _calendar._presentation, _value);
                }
                if (_touchAdmission is not { } admitted || admitted.Contact != gesture.ContactId ||
                    gesture.Phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)) { return; }
                _touchAdmission = null;
                if (gesture.Phase == TouchGesturePhase.Completed && admitted.Presentation == _calendar._presentation &&
                    admitted.Day == _value)
                {
                    _calendar.DrillDown(admitted.Day);
                }
            }

            internal ContinuousDateOnly Day => _value;

            internal void RetirePress()
            {
                _admitted = null;
                _touchAdmission = null;
                CancelPointerPress();
            }

            private ValueTask Choose(object sender, ActivationEventArgs e)
            {
                if (e.Invocation.Kind != InvocationKind.PointerGesture) { _calendar.DrillDown(_value); }
                else if (_admitted is { } admitted && admitted.Presentation == _calendar._presentation && admitted.Day == _value)
                {
                    _admitted = null;
                    _calendar.DrillDown(admitted.Day);
                }
                return default;
            }

            internal void Present(ContinuousDateOnly day, string text, bool primary, bool today, bool chosen, bool highlighted)
            {
                _value = day;
                _primary = primary;
                _today = today;
                _chosen = chosen;
                _highlighted = highlighted;
                Visible = true;
                Text = text;
                Invalidate(Affects.Paint);
            }

            private void PrepareFace(PreparedRectangles marks, in PreparationContext context)
            {
                var theme = context.Theme;
                var fill = _chosen ? theme.Primary : theme.Background;
                var ring = _today || _highlighted ? theme.Ring : Color.Empty;
                marks.Add(LocalBounds, fill, ring, theme.Metrics.BorderWidth);
            }
        }
    }
}
