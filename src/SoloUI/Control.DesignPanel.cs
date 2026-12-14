using System.Drawing;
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
        ((Func<Alignment>)DefaultHorizontalAlignment).Method.DeclaringType == typeof(Control) &&
        ((Func<Alignment>)DefaultVerticalAlignment).Method.DeclaringType == typeof(Control);

    private bool UsesPanelPaint() =>
        ((PaintCallback)OnPaint).Method.DeclaringType == typeof(Control) &&
        ((PaintCallback)OnPaintBackground).Method.DeclaringType == typeof(Control) &&
        ((Func<Theme, Color>)DefaultBackColor).Method.DeclaringType == typeof(Panel) &&
        ((Func<Theme, Color>)DefaultForeColor).Method.DeclaringType == typeof(Control) &&
        ((Func<Theme, Font?>)DefaultFont).Method.DeclaringType == typeof(Control) &&
        ((Func<bool>)PaintsOnlyBackground).Method.DeclaringType == typeof(Control);

    private sealed record InheritedPanelAuthority(bool IsStock)
    {
        internal static readonly ConditionalWeakTable<Type, InheritedPanelAuthority> Types = new();
    }
}
