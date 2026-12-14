using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class GeometryReadout : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly StackPanel _section;
        private readonly Label _bounds = new() { Name = "SettledGeometryBounds", Wrapping = TextWrapping.Wrap };
        private readonly Label _authority = new() { Name = "SettledGeometryAuthority", Wrapping = TextWrapping.Wrap };
        private readonly Label _limits = new() { Name = "SettledGeometryLimits", Wrapping = TextWrapping.Wrap };
        private readonly Label _resizeWidth = new() { Name = "InspectorResizeWidth", Wrapping = TextWrapping.Wrap };
        private readonly Label _resizeHeight = new() { Name = "InspectorResizeHeight", Wrapping = TextWrapping.Wrap };
        private Presentation _shown;

        internal GeometryReadout(DesignerSession session, Control target, StackPanel section)
        {
            _session = session;
            _target = target;
            _section = section;
            Controls.Add(_bounds);
            Controls.Add(_authority);
            Controls.Add(_limits);
            Controls.Add(_resizeWidth);
            Controls.Add(_resizeHeight);
            section.Controls.Add(this);
            Show(Read());
        }

        internal bool NeedsRefresh => _session.IsInspectorControlCurrent(_target, this, _section) && Read() != _shown;

        internal void Refresh()
        {
            if (NeedsRefresh) { Show(Read()); }
        }

        private Presentation Read()
        {
            var resize = _session.ResolveResize(_target);
            if (_target.Surface is { } surface && ReferenceEquals(_target, surface.Root))
            {
                SizeF? confirmed = surface.Host is { IsConfigured: true } host ? host.Configuration.Size : null;
                return new(true, null, confirmed, null, false, SizeF.Empty, resize);
            }
            if (!_target.IsVisibleInTree || _target.SettledAlignment == AlignmentArrangement.None)
            {
                return default(Presentation) with { Resize = resize };
            }
            var minimum = _target.MinimumSize;
            var maximum = _target.MaximumSize;
            bool managedPosition = _target.SettledDock is null && _target.Parent is { } parent &&
                (parent.GetType() == typeof(StackPanel) || parent.GetType() == typeof(Grid));
            var overrides = new SizeF(
                maximum.Width > 0 && minimum.Width > maximum.Width ? minimum.Width : 0,
                maximum.Height > 0 && minimum.Height > maximum.Height ? minimum.Height : 0);
            return new(false, _target.Bounds, null, _target.SettledDock, managedPosition, overrides, resize);
        }

        private void Show(Presentation state)
        {
            _shown = state;
            _bounds.Text = state.IsSurfaceRoot
                ? state.Confirmed is { } size
                    ? "Surface confirmed: " + FormatSize(size)
                    : "Awaiting surface confirmation"
                : state.Bounds is { } bounds
                    ? FormattableString.Invariant($"Arranged: X {bounds.X:0.##}, Y {bounds.Y:0.##}, ") + FormatSize(bounds.Size)
                    : "No arranged bounds";
            ShowOptional(_authority, state.Dock switch
            {
                Edges.Fill => "Dock Fill supplies position and both size axes.",
                Edges.Top or Edges.Bottom => $"Dock {state.Dock} supplies position and width.",
                Edges.Left or Edges.Right => $"Dock {state.Dock} supplies position and height.",
                _ when state.IsSurfaceRoot && _target is Window => "Location is stored. The surface sets bounds.",
                _ when state.ManagedPosition => "Location is stored. The parent lays out this child.",
                _ => string.Empty,
            });
            _resizeWidth.Text = state.Resize.Width.Describe("Width");
            _resizeHeight.Text = state.Resize.Height.Describe("Height");
            var limits = state.MinimumOverrides;
            ShowOptional(_limits, (limits.Width > 0, limits.Height > 0) switch
            {
                (true, true) => FormattableString.Invariant($"Minimum overrides both maxima: {limits.Width:R} × {limits.Height:R}."),
                (true, false) => FormattableString.Invariant($"Minimum takes precedence for width: {limits.Width:R}."),
                (false, true) => FormattableString.Invariant($"Minimum takes precedence for height: {limits.Height:R}."),
                _ => string.Empty,
            });
        }

        private static void ShowOptional(Label label, string text)
        {
            label.Text = text;
            label.Visible = text.Length != 0;
        }

        private static string FormatSize(SizeF size) => FormattableString.Invariant($"{size.Width:0.##} × {size.Height:0.##}");

        private readonly record struct Presentation(bool IsSurfaceRoot, RectangleF? Bounds, SizeF? Confirmed, Edges? Dock,
            bool ManagedPosition, SizeF MinimumOverrides, ResizeDecision Resize);
    }
}
