// Design: Toolbar.
// Look: ToolbarHeight high, Background fill, 1 px Border line at the bottom, FieldPadding left and right, items
//   SpacingUnit apart and vertically centred. Tool buttons are Ghost, icon only ControlHeight square with an IconSize
//   icon; a text action such as Run is a normal Button. Separators are 16 vertical lines with 4 on each side. A
//   flexible spacer pushes later items, such as a SearchBox, to the end. SPECIFICATION.md wins on any conflict; sizes
//   are logical units, colours are theme roles.
// Behaviour: Actions that do not fit appear in an overflow Menu opened by a Ghost chevrons-right button at the end.
//   Other controls flow into additional rows; separators never start or end a row. Tool buttons show their name
//   and shortcut as tooltip.

using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Arranges controls in a toolbar, wraps other content into additional rows, and presents excess actions in a menu.</summary>
public partial class Toolbar : Control
{
    private readonly ControlCollection _controls;
    private readonly Button _overflow;
    private readonly List<ButtonBase> _overflowed = [];
    private Menu? _menu;

    /// <summary>Creates a toolbar docked along the top.</summary>
    public Toolbar()
    {
        Dock = Edges.Top;
        _controls = new(this);
        _overflow = new OverflowButton(this)
        {
            Icon = Lucide.Get("chevrons-right"),
            Style = ButtonStyle.Ghost,
            ToolTipText = "More actions",
        };
        AddPart(_overflow, above: true);
        Composition.Add(new Visuals.PreparedFills(ResolveFace), CompositionLayer.Background);
    }

    /// <summary>Gets the ordered public items available to the toolbar designer.</summary>
    public static new DesignTable<Toolbar> DesignInfo { get; } =
        DesignTable.Extend<Toolbar>(Control.DesignInfo, static () => new Toolbar())
            .Collection<Control>(nameof(Controls), static toolbar => toolbar.Controls,
                static (toolbar, index, item) => toolbar.Controls.Insert(index, item),
                static (toolbar, index) => toolbar.Controls.RemoveAt(index))
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the controls arranged in toolbar order.</summary>
    public ControlCollection Controls { get => _controls; init => _controls.MoveFrom(value); }

    internal override bool KeepsContentFocusOnPress => true;

    internal bool CanProjectToolbar => GetType() == typeof(Toolbar) && _menu?.IsOpen != true &&
        CompositionIfAny?.Parts is [{ Part: Visuals.PreparedFills, Layer: CompositionLayer.Background }];

    internal static void PaintResizeFace(in PaintContext context, RectangleF bounds) => ResolveFace(bounds, context).Paint(context.Canvas);

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.FieldPadding, 0);

    /// <inheritdoc/>
    protected override void OnControlRemoved(Control control)
    {
        control.SetPresentationHidden(false);
        _menu?.Close();
        base.OnControlRemoved(control);
    }

    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var failures = base.ReleaseFrameworkState();
        if (_menu is { } menu)
        {
            _menu = null;
            failures.Capture(menu, static current => current.Dispose());
        }

        return failures;
    }

    internal bool ReadToolboxSpacer(int index, Rectangle clip, Dictionary<Control, Rectangle> bounds)
    {
        var size = LocalBounds.Size;
        float gap = EffectiveTheme.Metrics.SpacingUnit;
        float width = Math.Max(0, size.Width - Padding.Horizontal);
        if (_menu?.IsOpen == true || !HasStockToolboxRow()) { return false; }
        var (cut, reserved, excess, _) = ReadRowFit(width, gap);
        if (index >= cut) { return false; }
        int spacers = 1;
        for (int i = 0; i < cut; i++)
        {
            if (_controls[i] is Spacer) { spacers++; }
        }
        if (!ProjectToolboxSpacer(index, cut, clip, bounds, excess / spacers, gap)) { return false; }
        if (_overflowed.Count == 0) { return true; }
        var affordance = ProjectChildDeviceBounds(ItemSlot(_overflow, Padding.Left + width - reserved, reserved, size.Height));
        if (affordance.Width <= 0 || affordance.Height <= 0 || !clip.Contains(affordance)) { return false; }
        bounds.Add(_overflow, affordance);
        return true;
    }

    internal ButtonBase[] CaptureToolboxOverflow() => [.. _overflowed];

    internal bool MatchesToolboxOverflow(ButtonBase[] expected) =>
        _menu?.IsOpen != true && _overflowed.SequenceEqual(expected, ReferenceEqualityComparer.Instance);

    private bool HasStockToolboxRow()
    {
        foreach (var child in _controls)
        {
            if (!child.Visible || child.IsMeasureDirty || child.IsLayoutDirty ||
                child is not Spacer && (!child.IsStockDesignButton() || child.Margin != Thickness.Zero ||
                    child.MinimumSize != SizeF.Empty || child.MaximumSize != SizeF.Empty)) { return false; }
        }
        return true;
    }

    private bool ProjectToolboxSpacer(int index, int cut, Rectangle clip, Dictionary<Control, Rectangle> bounds,
        float share, float gap)
    {
        float x = Padding.Left;
        bool moves = false;
        for (int i = 0; i < cut; i++)
        {
            if (i == index) { x += share; }
            var child = _controls[i];
            if (child is Spacer) { x += share; continue; }
            float width = child.DesiredSize.Width;
            var proposed = ProjectChildDeviceBounds(ItemSlot(child, x, width, LocalBounds.Height));
            if (proposed != child.PhysicalBounds)
            {
                if (proposed.Width <= 0 || proposed.Height <= 0 || !clip.Contains(proposed) ||
                    !clip.Contains(child.PhysicalBounds)) { return false; }
                moves = true;
            }
            bounds.Add(child, proposed);
            x += width + gap;
        }
        return moves;
    }

    private ValueTask OpenOverflow(InvocationContext invocation)
    {
        if (Surface?.Host is not { } host || _overflowed.Count == 0)
        {
            return default;
        }

        var opener = new PopupOpener(_overflow);
        if (opener.TryToggle(invocation)) { return default; }
        _menu?.Dispose();
        var menu = new Menu();
        _menu = menu;
        foreach (var action in _overflowed)
        {
            var title = action is Button { Text.Length: > 0 } button ? button.Text : action.ToolTipText ?? action.Name;
            var item = new MenuItem(title.Replace("&", "&&", StringComparison.Ordinal))
            {
                Icon = (action as Button)?.Icon,
                Enabled = action.IsEnabledInTree,
                Checked = action is ToggleButton { Checked: true },
            };
            item.Click += (_, activation) => InvokeOverflow(action, activation.Invocation);
            menu.Controls.Add(item);
        }

        var result = menu.OpenAt(_overflow, _overflow.LocalBounds, PopupSide.Below,
            keyboard: invocation.Kind == InvocationKind.Key, invocation,
            opener: opener);
        return result.IsSuccess ? default : host.Application.ReportBuiltInFailureAsync(this, result.Error);
    }

    private sealed class OverflowButton(Toolbar owner) : Button(typeof(OverflowButton), typeof(OverflowButton))
    {
        internal override bool UsesDefaultTouchActivation => false;

        protected override void OnTouchGesture(in TouchGesture gesture) => RunTouchCommand(in gesture, owner.OpenOverflow);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button == PointerButton.Left)
            {
                e.Handled = true;
                return owner.OpenOverflow(e.Invocation);
            }
            return base.OnPointerDown(e);
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (e.Modifiers == KeyModifiers.None && e.Key is Key.Enter or Key.NumpadEnter or Key.Space)
            {
                e.Handled = true;
                return e.IsRepeat ? default : owner.OpenOverflow(e.Invocation);
            }
            return base.OnKeyDown(e);
        }
    }

    /// <summary>Shares the unused toolbar width with other spacers and pushes later items toward the end.</summary>
    public sealed class Spacer : Control
    {
        /// <summary>Gets the authoring data for a toolbar spacer.</summary>
        public static new DesignTable<Spacer> DesignInfo { get; } =
            DesignTable.Extend<Spacer>(Control.DesignInfo, static () => new Spacer()).Build();

        /// <inheritdoc/>
        public override DesignTable Design => DesignInfo;
    }

    private async ValueTask InvokeOverflow(ButtonBase action, InvocationContext invocation)
    {
        if (action.Parent == this && action.Visible && action.IsEnabledInTree && _overflowed.Contains(action))
        {
            await action.Press.InvokeFromPresenterAsync(invocation);
        }
    }

    private static Visuals.RectangleFills ResolveFace(in RectangleF bounds, in PaintContext context)
    {
        var theme = context.Theme;
        float width = theme.Metrics.BorderWidth;
        return new(new(bounds, theme.Background), new(new(bounds.X, bounds.Bottom - width, bounds.Width, width), theme.Border));
    }
}

