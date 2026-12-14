using System.Drawing;
using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Input;

static class CanvasExample
{
    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var run = app.Run(window);
        if (!run.IsSuccess) throw run.Error;
    }

    public static Window Create(int width = 532) => new()
    {
        Title = "Paint",
        Size = new(width, 282),
        Padding = new(12),
        Controls = [.. CreateControls()],
    };

    internal static Control[] CreateControls()
    {
        var color = new ColorPicker { Name = "InkColor", Value = Color.FromArgb(228, 170, 133) };
        var brush = new Slider { Name = "BrushSize", Minimum = 2, Maximum = 18, Value = 6, Size = new(90, 0) };
        var brushLabel = new Label { Text = "6 px", Size = new(38, 0) };
        brush.ValueChanged += (_, _) =>
        {
            brushLabel.Text = $"{brush.Value:0} px";
            return default;
        };
        var paper = new InkPaper(() => (color.Value, brush.Value))
        {
            Name = "InkPaper",
            Dock = Edges.Fill,
            BackColor = Color.FromArgb(25, 49, 41),
        };
        var clear = new Button { Name = "ClearInk", Text = "Clear", Style = ButtonStyle.Secondary };
        clear.Click += (_, _) => { paper.Clear(); return default; };
        return
        [
            new StackPanel
            {
                Dock = Edges.Top, Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center,
                Margin = new(0, 0, 0, 8), Spacing = 6, Controls = [color, brush, brushLabel, clear],
            },
            paper,
        ];
    }

    private sealed class InkPaper : PaintBox
    {
        private readonly Func<(Color Color, float Width)> _brush;
        private readonly List<Stroke> _strokes = [];
        private Stroke? _active;
        private long? _touch;

        internal InkPaper(Func<(Color Color, float Width)> brush)
        {
            _brush = brush;
            Paint += DrawInk;
            Composition.Add(new InkDrag(this), CompositionLayer.Content);
        }

        private ValueTask DrawInk(object sender, in PaintContext p)
        {
            var bounds = LocalBounds;
            var damage = RectangleF.Inflate(p.Damage, 2, 2);
            float firstX = 12 + 17 * Math.Max(0, MathF.Floor((damage.Left - 12) / 17));
            float firstY = 12 + 17 * Math.Max(0, MathF.Floor((damage.Top - 12) / 17));
            for (float y = firstY; y < Math.Min(bounds.Bottom, damage.Bottom); y += 17)
            {
                for (float x = firstX; x < Math.Min(bounds.Right, damage.Right); x += 17)
                {
                    p.Canvas.FillEllipse(new(x, y, 1.4f, 1.4f), Color.FromArgb(90, 144, 173, 154));
                }
            }
            foreach (var stroke in _strokes)
            {
                if (stroke.HasLine)
                    p.Canvas.DrawPath(
                        stroke.Path,
                        stroke.Color, stroke.Width,
                        LineCap.Round, LineJoin.Round);
                else
                    p.Canvas.FillEllipse(
                        stroke.Dot, stroke.Color);
            }
            if (_strokes.Count == 0)
            {
                p.Canvas.DrawString("Make a mark", p.Font, bounds, Color.FromArgb(203, 224, 209),
                    Alignment.Center, Alignment.Center);
            }
            return default;
        }

        internal void Clear()
        {
            Stop();
            _touch = null;
            _strokes.Clear();
            RequestRepaint();
        }

        private void Start(PointF point)
        {
            var (color, width) = _brush();
            _active = new(point, color, width);
            _strokes.Add(_active);
            RequestRepaint();
        }

        private void Add(PointF point)
        {
            if (_active is not { } stroke) return;
            var previous = stroke.Last;
            if (!stroke.Append(point)) return;
            var segment = RectangleF.FromLTRB(Math.Min(previous.X, point.X), Math.Min(previous.Y, point.Y),
                Math.Max(previous.X, point.X), Math.Max(previous.Y, point.Y));
            float radius = stroke.Width / 2 + 2;
            RequestRepaint(RectangleF.Inflate(segment, radius, radius));
        }

        private void Stop() => _active = null;

        protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

        protected override void OnTouchGesture(in TouchGesture gesture)
        {
            if (gesture.Phase == TouchGesturePhase.Started && _touch is null)
            {
                _touch = gesture.ContactId;
                Start(SurfaceToLocal(gesture.Start));
            }
            if (_touch != gesture.ContactId) return;
            if (gesture.Phase != TouchGesturePhase.Cancelled) Add(SurfaceToLocal(gesture.Position));
            if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)
            {
                _touch = null;
                Stop();
            }
        }

        private sealed class InkDrag(InkPaper paper) : DragBehavior
        {
            private bool _armed;
            private bool _drawing;

            protected override ValueTask OnPointerAsync(PointerRouteKind kind, PointerEventArgs e)
            {
                if (kind == PointerRouteKind.Down && e.Button == PointerButton.Left && RegisterDrag(e))
                {
                    _armed = true;
                    paper.Start(e.GetPosition(paper));
                }
                else if (kind == PointerRouteKind.Move && _drawing && (e.Buttons & PointerButtons.Left) != 0) Add(e);
                else if (kind == PointerRouteKind.Up && e.Button == PointerButton.Left && _armed)
                {
                    if (_drawing) Add(e);
                    StopDrawing();
                }
                return default;
            }

            protected override void OnDragThreshold(PointerEventArgs move)
            {
                if (!_armed || !TryClaimDrag(move)) return;
                _drawing = true;
                Add(move);
            }

            protected override void OnDragEnded(bool completed) => StopDrawing();

            private void StopDrawing()
            {
                _armed = _drawing = false;
                paper.Stop();
            }

            private void Add(PointerEventArgs e)
            {
                foreach (var point in e.IntermediateWindowPositions) paper.Add(paper.SurfaceToLocal(point));
                paper.Add(e.GetPosition(paper));
                e.Handled = true;
            }
        }

        private sealed class Stroke
        {
            private PointF _last;
            internal DrawingPath Path { get; } = new();
            internal Color Color { get; }
            internal float Width { get; }
            internal PointF Last => _last;
            internal RectangleF Dot { get; }
            internal bool HasLine { get; private set; }

            internal Stroke(PointF point, Color color, float width)
            {
                _last = point;
                Color = color;
                Width = width;
                Dot = new(point.X - width / 2, point.Y - width / 2, width, width);
                Path.MoveTo(point);
            }

            internal bool Append(PointF point)
            {
                if (point == _last) return false;
                Path.LineTo(point);
                _last = point;
                HasLine = true;
                return true;
            }
        }
    }
}
