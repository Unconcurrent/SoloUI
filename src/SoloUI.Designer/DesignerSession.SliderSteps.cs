using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _sliderSmallChange = SliderMember(nameof(Slider.SmallChange));
    private static readonly DesignMember _sliderLargeChange = SliderMember(nameof(Slider.LargeChange));

    private static bool IsSliderStep(DesignMember member) => member == _sliderSmallChange || member == _sliderLargeChange;

    private static double DefaultSliderStep(DesignMember member) => member == _sliderSmallChange
        ? Slider.DefaultSmallChange : Slider.DefaultLargeChange;

    private static long SliderStepRevision(Slider slider, DesignMember member) => member == _sliderSmallChange
        ? slider.DesignSmallChangeRevision : slider.DesignLargeChangeRevision;

    private SliderStepState ReadSliderStep(Slider slider, DesignMember member) => new(
        ((IDesignValue)member).TryReadDeclared(slider, out var value) ? (double?)value : null,
        _document.Declaration(slider, member)?.Value as double?);

    private bool EditSliderStep(Slider slider, DesignMember member, int attachment, double? request,
        Func<bool> isCurrent, Action<string> showError)
    {
        if (request is double step && (!double.IsFinite(step) || step <= 0))
        {
            showError("Enter an increment greater than zero.");
            return false;
        }

        try
        {
            var before = ReadSliderStep(slider, member);
            double? declaration = request == DefaultSliderStep(member) ? null : request;
            var after = new SliderStepState(declaration, declaration);
            if (before != after)
            {
                PublishSliderStep(slider, member, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishSliderStep(slider, member, attachment, after, before),
                    session => session.PublishSliderStep(slider, member, attachment, before, after));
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

    private void PublishSliderStep(Slider slider, DesignMember member, int attachment, SliderStepState expected,
        SliderStepState desired, Func<bool>? isCurrent = null)
    {
        long revision = SliderStepRevision(slider, member);
        Verify(expected);
        if (expected.Live != desired.Live)
        {
            var entry = (IDesignValue)member;
            if (desired.Live is double step) { entry.SetValue(slider, step); }
            else { entry.Reset(slider); }
            revision++;
            Verify(expected with { Live = desired.Live });
        }

        if (expected.Saved != desired.Saved)
        {
            _document.Restore(slider, member, desired.Saved is double saved ? new(slider, member, saved) : null);
        }
        OnInspectorSliderRangeChanged(slider);

        void Verify(SliderStepState state)
        {
            if (!IsCurrentSliderOwner(slider, attachment) || isCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (SliderStepRevision(slider, member) != revision || ReadSliderStep(slider, member) != state)
            {
                throw new StaleHistoryException("The Slider increment changed outside the edit.");
            }
        }
    }

    private readonly record struct SliderStepState(double? Live, double? Saved);
}
