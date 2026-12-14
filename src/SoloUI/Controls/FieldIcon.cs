using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Field adornments keep their geometry and hover state while the field keeps focus.
internal partial class FieldIcon : Control
{
    private readonly Box _background;
    private readonly IconPart _icon;
    private readonly Func<InvocationContext, ValueTask>? _touchPopup;
    private readonly bool _popupAction;

    internal FieldIcon(string name, UIHandler<ActivationEventArgs>? onClick = null) : this(name, onClick, onClick is not null) { }

    private FieldIcon(string name, UIHandler<ActivationEventArgs>? onClick, bool interactive)
    {
        if (onClick is not null) { _ = new Press(this, onClick); }
        _background = new Box { TintWithState = interactive };
        _icon = new IconPart(Lucide.Get(name)) { UseSmallSize = true };
        Composition.Add(_background, CompositionLayer.Background);
        Composition.Add(_icon, CompositionLayer.Content);
    }

    internal FieldIcon(string name, Func<InvocationContext, ValueTask> openPopup, Func<bool>? opensOnPress = null)
        : this(name, opensOnPress is null ? null : (_, args) => openPopup(args.Invocation), interactive: true)
    {
        _popupAction = true;
        // Press-only adornments still open from a completed direct tap.
        if (opensOnPress is null) { _touchPopup = openPopup; }
        PointerDown += (_, args) =>
        {
            if (args.Handled || args.Button != PointerButton.Left || opensOnPress?.Invoke() == false) { return default; }
            args.Handled = true;
            // A grabbing popup needs the current press origin. Ordinary click activation runs on release.
            return openPopup(args.Invocation);
        };
    }

    protected override TouchGestures SupportedTouchGestures => _touchPopup is null ? TouchGestures.None : TouchGestures.Tap;

    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (_touchPopup is { } openPopup) { RunTouchCommand(in gesture, openPopup); }
    }

    internal bool IsCommand => HasActivation || _touchPopup is not null;

    protected override Cursor? CursorAt(PointF localPoint) =>
        Cursor ?? (IsCommand && IsEnabledInTree ? Parent?.Cursor ?? Input.Cursor.Hand : null);

    internal bool HasStockResizePaint => Children.IsEmpty && CompositionIfAny?.Parts is { Count: 2 } parts &&
        ReferenceEquals(parts[^2].Part, _background) && parts[^2].Layer == CompositionLayer.Background &&
        ReferenceEquals(parts[^1].Part, _icon) && parts[^1].Layer == CompositionLayer.Content;

    internal void SetArtwork(string name) => _icon.SetArtwork(Lucide.Get(name));

    internal void PaintResize(in PaintContext context, SizeF size)
    {
        _background.PaintIn(context, new RectangleF(PointF.Empty, size));
        var padding = Padding;
        _icon.PaintIn(context, new RectangleF(padding.Left, padding.Top,
            Math.Max(0, size.Width - padding.Horizontal), Math.Max(0, size.Height - padding.Vertical)));
    }

    protected override bool DefaultFocusable => false;
    protected override bool DefaultPointerFocusable => false;
    protected override bool DefaultTabStop => false;
    protected override Color DefaultBackColor(Theme theme) => theme.Background;
    protected override Color DefaultForeColor(Theme theme) => theme.MutedForeground;
}
