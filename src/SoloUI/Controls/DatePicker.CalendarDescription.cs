namespace SoloUI.Controls;

public partial class DatePicker
{
    private sealed partial class CalendarView
    {
        protected override void DescribeCore(ref ControlDescription description)
        {
            base.DescribeCore(ref description);
            description.Role = ControlRole.Calendar;
            description.Name = _heading.Text;
        }

        private sealed class CalendarHeading : Label
        {
            protected override void DescribeCore(ref ControlDescription description)
            {
                base.DescribeCore(ref description);
                description.Role = ControlRole.Button;
                description.Actions |= ControlAction.Invoke;
            }

            protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
                action == ControlAction.Invoke ? InvokeDescriptionActivationAsync() : base.PerformDescriptionActionCoreAsync(action, value);
        }

        private sealed partial class CalendarCell
        {
            protected override void DescribeCore(ref ControlDescription description)
            {
                base.DescribeCore(ref description);
                description.Role = ControlRole.Button;
                description.Actions |= ControlAction.Invoke | ControlAction.Select;
                if (_chosen) { description.State |= ControlDescriptionState.Selected; }
            }

            protected override ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
                action is ControlAction.Invoke or ControlAction.Select ? InvokeDescriptionActivationAsync()
                    : base.PerformDescriptionActionCoreAsync(action, value);
        }
    }
}
