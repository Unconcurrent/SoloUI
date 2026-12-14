using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class SliderRangeRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Slider _slider;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly PropertyEditor? _registered;
        private readonly TextField? _stock;
        private readonly InspectorValueMode _mode;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private SliderDraftBasis _observed;
        private long _acceptedRevision;
        private long? _staleDraft;
        private SurfaceRoot? _draftSurface;
        private long _registeredDraftRevision;
        private int _observedRevision;
        private int _request;

        internal SliderRangeRow(DesignerSession session, Slider slider, DesignMember member, IDesignValue entry,
            PropertyEditor? registered, StackPanel section)
        {
            _session = session;
            _slider = slider;
            _member = member;
            _entry = entry;
            _section = section;
            _attachment = slider.Attachment;
            _registered = registered;
            if (registered is null) { _stock = new NumericBox(Step); }
            var editor = registered?.Control ?? _stock!;
            if (_stock is { } stock)
            {
                session.TrackInspectorDraft(stock, () => stock.Document.Revision != _acceptedRevision, Apply);
            }
            string name = member.Name;
            editor.Name = "Property" + name;
            _state.Name = "SliderDeclarations" + name;
            _mode = new(name, "Default")
            {
                Change = inherit =>
                {
                    if (!inherit) { return Apply(); }
                    _request++;
                    if (CanEdit() && Commit(null) && _registered is not null)
                    {
                        _registered.ResetDraft((_entry).Read(_slider));
                    }
                    return default;
                },
            };
            session.BindInspectorCompletion(editor, Apply, IsCurrent, Cancel);
            Controls.Add(new Label { Text = name });
            Controls.Add(_state);
            Controls.Add(editor);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (registered is not null) { session.TrackPropertyDraft(registered, Apply); }
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _registered?.ResetDraft(_entry.Read(_slider));
            ShowError(string.Empty);
        }

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_slider, this, _section);

        protected override void OnAttached(Window window)
        {
            base.OnAttached(window);
            if (_registered is { DraftRevision: null } && Surface is { } surface)
            {
                _draftSurface = surface;
                surface.ValueChanged += OnRegisteredDraftChange;
            }
        }

        protected override void OnDetached(Window window)
        {
            if (_draftSurface is { } surface)
            {
                surface.ValueChanged -= OnRegisteredDraftChange;
                _draftSurface = null;
            }
            base.OnDetached(window);
        }

        private void OnRegisteredDraftChange(Control control)
        {
            for (var current = control; current is not null; current = current.Parent)
            {
                if (ReferenceEquals(current, _registered?.Control))
                {
                    _registeredDraftRevision++;
                    return;
                }
            }
        }

        private long ReadDraftRevision() =>
            _stock?.Document.Revision ?? _registered?.DraftRevision?.Invoke() ?? _registeredDraftRevision;

        private bool CanEdit()
        {
            if (!IsCurrent()) { return false; }
            if (_session.IsCurrentSliderOwner(_slider, _attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        internal void Refresh()
        {
            if (!IsCurrent()) { return; }
            var current = ReadBasis();
            if (current == _observed) { return; }
            _observedRevision++;
            long draftRevision = ReadDraftRevision();
            if (_registered is not null || draftRevision != _acceptedRevision)
            {
                _staleDraft = draftRevision;
                _observed = current;
                ShowState();
            }
            else { AcceptCurrent(); }
        }

        private void AcceptCurrent(double? submitted = null)
        {
            _observed = ReadBasis();
            _staleDraft = null;
            ShowState();
            if (_stock is not null)
            {
                double effective = IsSliderStep(_member) ? _observed.Step.Live ?? DefaultSliderStep(_member)
                    : EffectiveValue(_observed.Range.Live);
                double requested = (IsSliderStep(_member) ? _observed.Step.Live : _observed.Range.Live.Read(_member)) ?? effective;
                InspectorDraftText.Accept(_stock, Format(requested), submitted == requested);
                _acceptedRevision = _stock.Document.Revision;
            }
        }

        private void ShowState()
        {
            _mode.Observe((_entry).TryReadDeclared(_slider, out _));
            _state.Text = IsSliderStep(_member)
                ? $"Live: {DescribeStep(_observed.Step.Live)}\nSaved: {DescribeStep(_observed.Step.Saved)}"
                : $"Live: {Describe(_observed.Range.Live)}\nSaved: {Describe(_observed.Range.Saved)}";
        }

        private SliderDraftBasis ReadBasis() => _session.ReadSliderDraft(_slider, _member);

        private string DescribeStep(double? declared) => declared is double step
            ? $"Declared {Format(step)}" : $"Default ({Format(DefaultSliderStep(_member))})";

        private string Describe(SliderRange range)
        {
            if (range.Lower > range.Upper) { return "Incompatible limits"; }
            double effective = EffectiveValue(range);
            if (range.Read(_member) is not double value) { return $"Default ({Format(effective)})"; }
            return value == effective ? $"Declared {Format(value)}" : $"Declared {Format(value)} (effective {Format(effective)})";
        }

        private double EffectiveValue(SliderRange range) =>
            _member == _sliderMinimum ? range.Lower : _member == _sliderMaximum ? range.Upper : range.StartupValue;

        private void Step(NumericBox input, int steps)
        {
            if (!CanEdit() || !TryReadSliderNumber(input.Text, out double value)) { return; }
            double next = Math.Clamp(value + (double)_slider.SmallChange * steps, -double.MaxValue, double.MaxValue);
            input.Text = Format(next);
        }

        private ValueTask Apply()
        {
            if (!CanEdit()) { return default; }
            Refresh();
            if (_staleDraft == ReadDraftRevision())
            {
                _staleDraft = null;
                ShowError("The live or saved Slider setting changed. Review the draft and press Enter again.");
                return default;
            }
            if (_registered is { } registered) { return ApplyRegistered(registered); }
            if (TryReadSliderNumber(_stock!.Text, out double value)) { Commit(value); }
            else { ShowError("Enter a complete finite number in the representable Double range."); }
            return default;
        }

        private async ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int request = ++_request;
            int revision = _observedRevision;
            var expected = _observed;
            using var watch = new DraftWatch(editor.Control, editor.DraftRevision);
            _session._pendingDrafts.Add(watch);
            Result<object?, Exception> result;
            bool pending;
            try
            {
                var task = editor.CommitAsync();
                pending = !task.IsCompleted;
                result = await task;
            }
            finally { _session.EndPendingInspectorDraft(watch); }
            if (request != _request || !CanEdit()) { return; }
            if ((pending && (!watch.IsCurrent || revision != _observedRevision)) || ReadBasis() != expected)
            {
                ShowError("The Slider setting or draft changed during confirmation.");
                return;
            }
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (result.Value is double value) { Commit(value); }
            else { ShowError("The registered editor returned an incompatible value."); }
        }

        private bool Commit(double? value)
        {
            bool accepted = IsSliderStep(_member)
                ? _session.EditSliderStep(_slider, _member, _attachment, value, IsCurrent, ShowError)
                : _session.EditSliderRange(_slider, _member, _attachment, value, IsCurrent, ShowError);
            if (!accepted) { return false; }
            AcceptCurrent(value);
            _registered?.Accept(_entry, _slider);
            return true;
        }

        private void ShowError(string error)
        {
            if (_stock is not null) { _stock.ErrorText = error; }
            if (_registered is not null) { _registered.ErrorText = error; }
        }

        private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static bool TryReadSliderNumber(string text, out double value)
    {
        value = 0;
        if (text.Any(char.IsControl) || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            !double.IsFinite(value)) { return false; }
        if (value != 0) { return true; }

        foreach (char digit in text)
        {
            if (digit is 'e' or 'E') { break; }
            if (digit is >= '1' and <= '9') { return false; }
        }
        return true;
    }
}
