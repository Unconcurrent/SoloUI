using System.Collections.ObjectModel;
using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Displays a route and lets the user invoke its ancestors, using a menu when space is limited.</summary>
public sealed class BreadcrumbBar : Control
{
    private readonly UIEvent<BreadcrumbInvokedEventArgs> _invoked;
    private readonly Label _leaf = new() { VerticalTextAlignment = Alignment.Center, TextSelectable = false };
    private readonly OverflowButton _overflow;
    private ReadOnlyCollection<BreadcrumbSegment> _segments = Array.AsReadOnly<BreadcrumbSegment>([]);
    private Button[] _ancestors = [];
    private Menu? _menu;
    private int _firstVisible;

    /// <summary>Creates an empty breadcrumb bar.</summary>
    public BreadcrumbBar()
    {
        _invoked = new(this);
        _overflow = new(this) { Text = "…", Style = ButtonStyle.Secondary };
        AddPart(_overflow, above: true);
        AddPart(_leaf, above: true);
        _overflow.SetPresentationHidden(true);
    }

    /// <summary>Gets the design metadata for the bar. Routes are supplied by application code.</summary>
    public static new DesignTable<BreadcrumbBar> DesignInfo { get; } =
        DesignTable.Extend<BreadcrumbBar>(Control.DesignInfo, static () => new BreadcrumbBar())
            .CodeOnly(nameof(Segments), "Breadcrumb routes are supplied by application code.")
            .Event<BreadcrumbInvokedEventArgs>(nameof(SegmentInvoked), static (bar, handler) => bar.SegmentInvoked += handler,
                static (bar, handler) => bar.SegmentInvoked -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the route from the root to the current leaf. Assignment copies the list.</summary>
    /// <exception cref="ArgumentException">A segment is null or two segment keys compare equal.</exception>
    public IReadOnlyList<BreadcrumbSegment> Segments
    {
        get => _segments;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            VerifyMutable();
            if (ReferenceEquals(value, _segments)) { return; }
            var keys = new HashSet<object>();
            var route = value.ToArray();
            foreach (var segment in route)
            {
                if (segment is null || !keys.Add(segment.Key))
                {
                    throw new ArgumentException("Breadcrumb segments must have distinct keys.", nameof(value));
                }
            }

            SetRoute(Array.AsReadOnly(route));
        }
    }

    /// <summary>Occurs when the user invokes an ancestor in the current route.</summary>
    public event UIHandler<BreadcrumbInvokedEventArgs>? SegmentInvoked
    {
        add => _invoked.Add(value);
        remove => _invoked.Remove(value);
    }

    private void SetRoute(ReadOnlyCollection<BreadcrumbSegment> route)
    {
        var old = _ancestors;
        var ancestors = NewAncestors(route);
        _segments = route;
        _ancestors = ancestors;
        _firstVisible = 0;
        RetireMenu();
        foreach (var button in old)
        {
            if (button.Parent == this) { RemovePart(button); }
            button.Dispose();
        }
        if (!ReferenceEquals(route, _segments)) { return; }

        _leaf.Text = route.Count == 0 ? string.Empty : route[^1].Text;
        foreach (var button in ancestors)
        {
            if (!ReferenceEquals(route, _segments)) { return; }
            AddPart(button, above: true);
        }
        Invalidate(Affects.Measure | Affects.Paint);
    }

    private Button[] NewAncestors(ReadOnlyCollection<BreadcrumbSegment> route)
    {
        var ancestors = new Button[Math.Max(0, route.Count - 1)];
        for (int index = 0; index < ancestors.Length; index++)
        {
            var segment = route[index];
            var button = new Button { Text = segment.Text, Style = ButtonStyle.Ghost };
            button.Click += (_, e) => Invoke(route, segment, e.Invocation);
            ancestors[index] = button;
        }
        return ancestors;
    }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available)
    {
        var metrics = EffectiveTheme.Metrics;
        var offer = new SizeF(float.PositiveInfinity, metrics.ControlHeight);
        var leaf = _leaf.Measure(offer);
        _overflow.Measure(offer);
        float width = leaf.Width + Padding.Horizontal;
        foreach (var button in _ancestors) { width += button.Measure(offer).Width + metrics.SpacingUnit; }
        return new SizeF(width, metrics.ControlHeight + Padding.Vertical);
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        var padding = Padding;
        float width = Math.Max(0, size.Width - padding.Horizontal);
        float height = Math.Max(0, size.Height - padding.Vertical);
        float gap = EffectiveTheme.Metrics.SpacingUnit;
        float leaf = Math.Min(width, _leaf.DesiredSize.Width);
        int first = FitAncestors(width - leaf, gap);
        float x = padding.Left;
        _overflow.SetPresentationHidden(first == 0);
        if (first != 0)
        {
            float overflow = Math.Min(width / 2, _overflow.DesiredSize.Width);
            gap = Math.Min(gap, (width - overflow) / 2);
            float remaining = width - overflow - gap;
            leaf = Math.Min(remaining, leaf);
            first = FitAncestors(remaining - leaf, gap);
            _overflow.ArrangeExact(new(x, padding.Top, overflow, height));
            x += overflow + gap;
        }
        else
        {
            _overflow.ArrangeExact(RectangleF.Empty);
        }

        ArrangeRoute(first, x, padding.Top, height, gap, leaf);
    }

    private int FitAncestors(float room, float gap)
    {
        int first = _ancestors.Length;
        while (first > 0)
        {
            float needed = _ancestors[first - 1].DesiredSize.Width + gap;
            if (needed > room) { break; }
            room -= needed;
            first--;
        }
        return first;
    }

    private void ArrangeRoute(int first, float x, float y, float height, float gap, float leaf)
    {
        bool changed = _firstVisible != first;
        _firstVisible = first;
        var route = _segments;
        for (int index = 0; index < _ancestors.Length; index++)
        {
            var button = _ancestors[index];
            button.SetPresentationHidden(index < first);
            if (!ReferenceEquals(route, _segments)) { return; }
            if (index < first)
            {
                button.ArrangeExact(RectangleF.Empty);
                continue;
            }
            float width = button.DesiredSize.Width;
            button.ArrangeExact(new(x, y, width, height));
            x += width + gap;
        }
        _leaf.ArrangeExact(new(x, y, leaf, height));
        if (changed) { RetireMenu(); }
    }

    private ValueTask OpenOverflow(InvocationContext invocation)
    {
        if (_firstVisible == 0 || Surface?.Host is not { } host || !_overflow.CanTakeInput)
        {
            return default;
        }
        var opener = new PopupOpener(_overflow);
        if (opener.TryToggle(invocation)) { return default; }

        var route = _segments;
        int first = _firstVisible;
        _ = _overflow.Focus();
        if (!ReferenceEquals(route, _segments) || first != _firstVisible ||
            !_overflow.CanTakeInput || Surface?.Host != host) { return default; }
        var menu = new Menu();
        _menu = menu;
        var duplicateCaptions = route.GroupBy(segment => segment.Text, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        for (int index = 0; index < first; index++)
        {
            var segment = route[index];
            string text = segment.Text.Replace("&", "&&", StringComparison.Ordinal);
            var item = new MenuItem(duplicateCaptions.Contains(segment.Text) ? $"{text} (level {index + 1})" : text);
            item.Click += (_, e) => _menu == menu ? Invoke(route, segment, e.Invocation) : default;
            menu.Controls.Add(item);
        }

        var result = menu.OpenAt(_overflow, _overflow.LocalBounds, PopupSide.Below, invocation.Kind == InvocationKind.Key,
            invocation, shown: popup => popup.Closed += (_, _) =>
            {
                if (_menu == menu) { RetireMenu(); }
                return default;
            }, opener: opener);
        if (result.IsSuccess || _menu != menu) { return default; }
        RetireMenu();
        return host.Application.ReportBuiltInFailureAsync(this, result.Error);
    }

    private ValueTask Invoke(ReadOnlyCollection<BreadcrumbSegment> route, BreadcrumbSegment segment, InvocationContext invocation) =>
        ReferenceEquals(route, _segments) && CanTakeInput ? _invoked.InvokeAsync(new(segment, invocation)) : default;

    private void RetireMenu()
    {
        var menu = _menu;
        _menu = null;
        menu?.Dispose();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        RetireMenu();
        base.OnDetached(window);
    }

    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var failures = base.ReleaseFrameworkState();
        failures.Capture(this, static bar => bar.RetireMenu());
        _segments = Array.AsReadOnly<BreadcrumbSegment>([]);
        _ancestors = [];
        return failures;
    }

    private sealed class OverflowButton(BreadcrumbBar owner) : Button(typeof(OverflowButton))
    {
        internal override bool UsesDefaultTouchActivation => false;

        protected override void OnTouchGesture(in TouchGesture gesture) => RunTouchCommand(in gesture, owner.OpenOverflow);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Button != PointerButton.Left) { return base.OnPointerDown(e); }
            e.Handled = true;
            return owner.OpenOverflow(e.Invocation);
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (e.Key is not (Key.Space or Key.Enter or Key.NumpadEnter or Key.Down) || e.Modifiers != KeyModifiers.None)
            {
                return base.OnKeyDown(e);
            }
            e.Handled = true;
            return e.IsRepeat ? default : owner.OpenOverflow(e.Invocation);
        }
    }
}
