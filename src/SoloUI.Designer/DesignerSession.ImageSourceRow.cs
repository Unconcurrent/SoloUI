using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ImageSourceRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Image _image;
        private readonly IDesignContent _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "ReferenceSource", HorizontalAlignment = Alignment.Start };
        private readonly Label _current = new() { Name = "ImageSourceCurrent", Wrapping = TextWrapping.Wrap };
        private readonly Label _saved = new() { Name = "ImageSourceSaved", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "ImageSourceError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly PaintBox _preview = new()
        {
            Name = "ImageSourcePreview",
            Size = new(56, 44),
            HorizontalAlignment = Alignment.Start,
        };
        private Bitmap? _previewBitmap;
        private ImageSourceState _observed;
        private int _revision;

        internal ImageSourceRow(DesignerSession session, Image image, IDesignContent entry, StackPanel section)
        {
            _session = session;
            _image = image;
            _entry = entry;
            _section = section;
            _attachment = image.Attachment;
            _choice.OpenChoices = Open;
            _preview.Paint += (object _, in PaintContext context) =>
            {
                if (_previewBitmap is { IsDisposed: false } bitmap)
                {
                    try { context.Canvas.DrawCachedImage(bitmap, _preview.LocalBounds, ImageSizing.Fit, context.Theme.Background, 0); }
                    catch (ObjectDisposedException) when (bitmap.IsDisposed) { }
                }
                return default;
            };
            Controls.Add(new Label { Text = "Source" });
            Controls.Add(_current);
            Controls.Add(_saved);
            Controls.Add(_preview);
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            _observed = session.ReadImageSource(image);
            Present();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_image, this, _section);

        internal void RefreshOwner(Image image)
        {
            if (ReferenceEquals(image, _image) && IsCurrent) { Refresh(); }
        }

        private void Refresh()
        {
            var state = _session.ReadImageSource(_image);
            if (_observed == state) { return; }
            _observed = state;
            _revision++;
            Present();
        }

        private void Present()
        {
            var recorded = _observed.Recorded;
            var saved = recorded?.Value as Bitmap;
            _current.Text = _observed.Live is null && recorded is null
                ? "Current: None (unset)" : "Current: " + Describe(_observed.Live);
            _saved.Visible = !ReferenceEquals(_observed.Live, saved);
            _saved.Text = recorded is null ? "Saved: Unset" : "Saved: " + Describe(saved);
            _choice.Text = Describe(_observed.Live);
            WatchPreview(_observed.Live);
            _preview.Visible = _previewBitmap is { IsDisposed: false };
            _preview.Invalidate(Affects.Paint);
        }

        private string Describe(Bitmap? bitmap)
        {
            if (bitmap is null) { return "None"; }
            var name = _session.ReferenceChoices(_image, typeof(Bitmap))
                .Find(pair => ReferenceEquals(pair.Instance, bitmap)).Name;
            name ??= "Application bitmap (preview only)";
            return bitmap.IsDisposed ? name + " (disposed)"
                : FormattableString.Invariant($"{name} ({bitmap.Width} × {bitmap.Height} px)");
        }

        private void WatchPreview(Bitmap? bitmap)
        {
            if (ReferenceEquals(_previewBitmap, bitmap)) { return; }
            if (_previewBitmap is { } old) { old.Disposed -= OnPreviewDisposed; }
            _previewBitmap = bitmap;
            if (bitmap is not null) { bitmap.Disposed += OnPreviewDisposed; }
        }

        private void OnPreviewDisposed()
        {
            try
            {
                _session._showing.Application.Dispatcher.Post(() =>
                {
                    if (IsCurrent && _previewBitmap is { IsDisposed: true }) { Present(); }
                });
            }
            catch (InvalidOperationException)
            {
                // The application may have shut down while a borrowed asset was released elsewhere.
            }
        }

        protected override void Dispose(bool disposing)
        {
            try { if (disposing) { WatchPreview(null); } }
            finally { base.Dispose(disposing); }
        }

        private bool CanEdit()
        {
            if (!IsCurrent) { return false; }
            if (_session.IsCurrentImageSourceOwner(_image, _attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!CanEdit() || _choice.Choices.IsOpen) { return default; }
            Refresh();
            var commands = _choice.Choices.Controls;
            while (commands.Count != 0)
            {
                var old = commands[^1];
                commands.RemoveAt(commands.Count - 1);
                old.Dispose();
            }
            AddChoice("None", null);
            foreach (var (instance, name) in _session.ReferenceChoices(_image, typeof(Bitmap)))
            {
                var bitmap = (Bitmap)instance;
                if (_session.ImageSourceProblem(bitmap) is null) { AddChoice(name, bitmap); }
            }
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            return default;
        }

        private void AddChoice(string label, Bitmap? bitmap)
        {
            var draft = new Draft(bitmap, _revision);
            var command = new MenuItem(label) { Checked = ReferenceEquals(_observed.Live, bitmap) };
            command.Click += (_, _) => Choose(draft);
            _choice.Choices.Controls.Add(command);
        }

        private ValueTask Choose(Draft draft)
        {
            if (!CanEdit()) { return default; }
            Refresh();
            var requested = draft.Bitmap;
            if (_session.ImageSourceProblem(requested) is { } problem)
            {
                ShowError(problem);
                return default;
            }
            if (draft.Revision != _revision)
            {
                ShowError("The live source changed. Open the choices and select again.");
                return default;
            }
            if (_session.EditImageSource(_image, _entry, this, _section, requested, _attachment, ShowError))
            {
                ShowError(string.Empty);
                Refresh();
            }
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Draft(Bitmap? Bitmap, int Revision);
    }
}
