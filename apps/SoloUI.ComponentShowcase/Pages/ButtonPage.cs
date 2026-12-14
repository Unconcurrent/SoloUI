using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The Button showcase page, ready to be hosted by the showcase's shared navigation.</summary>
internal static class ButtonPage
{
    public static Control Create()
    {
        var save = new Button { Text = "Save" };
        var secondary = new Button { Text = "Secondary", Style = ButtonStyle.Secondary };
        var destructive = new Button { Text = "Delete", Style = ButtonStyle.Destructive };
        var disabled = new Button { Text = "Disabled", Enabled = false };
        var stop = new Button { Text = "Save or stop", Style = ButtonStyle.Secondary };
        stop.Press.BlocksWhileBusy = false;
        var operation = new SaveOperation { Visible = false };
        save.Click += operation.WaitForTimer;
        stop.Click += operation.WaitForTimer;
        return new StackPanel { Controls = [save, secondary, destructive, disabled, stop, operation] };
    }

    private sealed class SaveOperation : Control
    {
        private readonly UITimer _timer;
        private TaskCompletionSource? _pending;

        public SaveOperation()
        {
            _timer = new UITimer(this) { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (_, _) => { Finish(); return default; };
        }

        protected override void OnDetached(Window window)
        {
            Finish();
            base.OnDetached(window);
        }

        protected override void Dispose(bool disposing)
        {
            Finish();
            base.Dispose(disposing);
        }

        internal ValueTask WaitForTimer(object sender, EventArgs e)
        {
            if (_pending is not null)
            {
                Finish();
                return default;
            }

            _pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _timer.Start();
            return new ValueTask(_pending.Task);
        }

        private void Finish()
        {
            _timer.Stop();
            var pending = _pending;
            _pending = null;
            pending?.TrySetResult();
        }
    }
}
