using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI;

public abstract partial class Control
{
    private bool IsStockDesignPanel()
    {
        var type = GetType();
        if (type == typeof(Panel)) { return true; }
        if (this is not Panel || HasVisualComposition) { return false; }

        // Cache virtual dispatch per type. Composition can change independently on every instance.
        var authorities = InheritedPanelAuthority.Types;
        if (!authorities.TryGetValue(type, out var authority))
        {
            authority = authorities.GetValue(type, _ => new InheritedPanelAuthority(UsesPanelLayout() && UsesPanelPaint()));
        }
        return authority.IsStock;
    }

    private bool UsesPanelLayout() =>
        ((Func<SizeF, SizeF>)MeasureCore).Method.DeclaringType == typeof(Panel) &&
        ((Action<SizeF>)ArrangeCore).Method.DeclaringType == typeof(Panel) &&
        ((Func<ThemeMetrics, Thickness>)DefaultMargin).Method.DeclaringType == typeof(Control) &&
        ((Func<ThemeMetrics, Thickness>)DefaultPadding).Method.DeclaringType == typeof(Control) &&
        UsesControlGetter<Alignment>(InheritedPanelAuthority.HorizontalAlignment) &&
        UsesControlGetter<Alignment>(InheritedPanelAuthority.VerticalAlignment);

    private bool UsesPanelPaint() =>
        ((PaintCallback)OnPaint).Method.DeclaringType == typeof(Control) &&
        ((PaintCallback)OnPaintBackground).Method.DeclaringType == typeof(Control) &&
        ((Func<Theme, Color>)DefaultBackColor).Method.DeclaringType == typeof(Panel) &&
        ((Func<Theme, Color>)DefaultForeColor).Method.DeclaringType == typeof(Control) &&
        ((Func<Theme, Font?>)DefaultFont).Method.DeclaringType == typeof(Control) &&
        UsesControlGetter<bool>(InheritedPanelAuthority.BackgroundOnly);

    // Resolve the framework accessor statically for trimming, then bind the virtual slot on the actual instance.
    private bool UsesControlGetter<T>(MethodInfo? getter) =>
        getter?.CreateDelegate<Func<T>>(this).Method.DeclaringType == typeof(Control);

    private sealed record InheritedPanelAuthority(bool IsStock)
    {
        internal static readonly ConditionalWeakTable<Type, InheritedPanelAuthority> Types = new();
        internal static readonly MethodInfo? HorizontalAlignment = ReadGetter(nameof(DefaultHorizontalAlignment));
        internal static readonly MethodInfo? VerticalAlignment = ReadGetter(nameof(DefaultVerticalAlignment));
        internal static readonly MethodInfo? BackgroundOnly = ReadGetter(nameof(PaintsOnlyBackground));

        private static MethodInfo? ReadGetter(string name) =>
            typeof(Control).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetMethod;
    }
}
