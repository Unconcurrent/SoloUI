using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _sliderMinimum = SliderMember(nameof(Slider.Minimum));
    private static readonly DesignMember _sliderMaximum = SliderMember(nameof(Slider.Maximum));
    private static readonly DesignMember _sliderValue = SliderMember(nameof(Slider.Value));
    private readonly List<SliderRangeRow> _sliderRangeRows = [];

    private static DesignMember SliderMember(string name) =>
        Slider.DesignInfo.Members.Single(member => member.Name == name);

    private bool TryAddSliderRangeRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not Slider slider ||
            (member != _sliderMinimum && member != _sliderMaximum && member != _sliderValue &&
             !IsSliderStep(member))) { return false; }
        try
        {
            var registered = _catalog.UsesStockDoubleEditor ? null : _catalog.CreateEditor(entry.ValueType, entry.Read(slider), false);
            _sliderRangeRows.Add(new(this, slider, member, entry, registered, section));
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
        return true;
    }

    private void OnInspectorSliderRangeChanged(Slider slider)
    {
        if (!ReferenceEquals(Selection, slider)) { return; }
        foreach (var row in _sliderRangeRows) { row.Refresh(); }
    }

    private bool IsCurrentSliderOwner(Slider slider, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        slider.Attachment == attachment && !slider.IsDisposingOrDisposed && IsLiveAuthoringOwner(slider);

    private SliderRangeState ReadSliderRange(Slider slider)
    {
        var live = new SliderRange(Declared(_sliderMinimum), Declared(_sliderMaximum), SliderValueDeclaration(slider.Value));
        var saved = new SliderRange(Saved(_sliderMinimum), Saved(_sliderMaximum), Saved(_sliderValue));
        return new(live, saved);

        double? Declared(DesignMember member) => ((IDesignValue)member).TryReadDeclared(slider, out var value)
            ? (double?)value : null;

        double? Saved(DesignMember member) => _document.Declaration(slider, member)?.Value as double?;
    }

    private static double? SliderValueDeclaration(double value) => value == 0 ? null : value;

    private SliderDraftBasis ReadSliderDraft(Slider slider, DesignMember member) => IsSliderStep(member)
        ? new(default, ReadSliderStep(slider, member), SliderStepRevision(slider, member))
        : new(ReadSliderRange(slider), default, slider.DesignRangeRevision);

    private readonly record struct SliderDraftBasis(SliderRangeState Range, SliderStepState Step, long Revision);

    private bool EditSliderRange(Slider slider, DesignMember member, int attachment, double? request,
        Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            var before = ReadSliderRange(slider);
            var after = PlanSliderRangeEdit(before, member, request);
            if (before != after)
            {
                PublishSliderRange(slider, member, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishSliderRange(slider, member, attachment, after, before),
                    session => session.PublishSliderRange(slider, member, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private static SliderRangeState PlanSliderRangeEdit(SliderRangeState before, DesignMember member, double? request)
    {
        if (request is double proposed && !double.IsFinite(proposed))
        {
            throw new ArgumentException("Enter a finite number.");
        }

        var live = before.Live.With(member, request);
        var saved = before.Saved.With(member, request);
        ValidateSliderRanges(live, saved);
        if (member == _sliderValue)
        {
            if (request is double number && (!live.Contains(number) || !saved.Contains(number)))
            {
                throw new ArgumentException("Enter a value within both the live and saved limits.");
            }
            return new(live.WithEffectiveValue(request ?? 0), saved with { Value = SliderValueDeclaration(request ?? 0) });
        }

        live = live.WithEffectiveValue(before.Live.Value.GetValueOrDefault());
        if (saved.Value is double recorded) { saved = saved.WithEffectiveValue(recorded); }
        return new(live, saved);
    }

    private static void ValidateSliderRanges(SliderRange live, SliderRange saved)
    {
        if (live.Lower > live.Upper) { throw new StaleHistoryException("Minimum cannot exceed the live Maximum."); }
        if (saved.Lower > saved.Upper) { throw new StaleHistoryException("Minimum cannot exceed the saved Maximum."); }
    }

    private void PublishSliderRange(Slider slider, DesignMember member, int attachment, SliderRangeState expected,
        SliderRangeState desired, Func<bool>? isCurrent = null)
    {
        long revision = slider.DesignRangeRevision;
        VerifySliderRange(slider, attachment, expected, revision, isCurrent);
        ValidateSliderRanges(desired.Live, desired.Saved);
        var live = expected.Live;
        if (member != _sliderValue && live.Read(member) != desired.Live.Read(member))
        {
            var entry = (IDesignValue)member;
            var bound = desired.Live.Read(member);
            var next = live.With(member, bound).WithEffectiveValue(live.Value.GetValueOrDefault());
            // A bound changes once and its owner clamp may change Value once.
            revision += next.Value == live.Value ? 1 : 2;
            if (bound is double limit) { entry.SetValue(slider, limit); }
            else { entry.Reset(slider); }
            live = next;
            VerifySliderRange(slider, attachment, expected with { Live = live }, revision, isCurrent);
        }

        if (live.Value != desired.Live.Value)
        {
            slider.Value = desired.Live.Value.GetValueOrDefault();
            VerifySliderRange(slider, attachment, expected with { Live = desired.Live }, ++revision, isCurrent);
        }

        ReadOnlySpan<DesignMember> rangeMembers = [_sliderMinimum, _sliderMaximum, _sliderValue];
        foreach (var savedMember in rangeMembers)
        {
            var value = desired.Saved.Read(savedMember);
            if (expected.Saved.Read(savedMember) == value) { continue; }
            _document.Restore(slider, savedMember, value is double number ? new(slider, savedMember, number) : null);
        }
        OnInspectorSliderRangeChanged(slider);
    }

    private void VerifySliderRange(Slider slider, int attachment, SliderRangeState expected, long revision, Func<bool>? isCurrent)
    {
        if (!IsCurrentSliderOwner(slider, attachment) || isCurrent?.Invoke() == false)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        if (slider.DesignRangeRevision != revision || ReadSliderRange(slider) != expected)
        {
            throw new StaleHistoryException("The Slider range or value changed outside the edit.");
        }
    }

    private readonly record struct SliderRangeState(SliderRange Live, SliderRange Saved);

    private readonly record struct SliderRange(double? Minimum, double? Maximum, double? Value)
    {
        internal double Lower => Minimum ?? 0;
        internal double Upper => Maximum ?? 100;
        internal double StartupValue => Math.Clamp(Value.GetValueOrDefault(), Lower, Upper);

        internal bool Contains(double value) => value >= Lower && value <= Upper;

        internal SliderRange WithEffectiveValue(double value) =>
            this with { Value = SliderValueDeclaration(Math.Clamp(value, Lower, Upper)) };

        internal double? Read(DesignMember member) => member == _sliderMinimum ? Minimum : member == _sliderMaximum ? Maximum : Value;

        internal SliderRange With(DesignMember member, double? value) => member == _sliderMinimum ? this with { Minimum = value }
            : member == _sliderMaximum ? this with { Maximum = value } : this with { Value = value };
    }
}
