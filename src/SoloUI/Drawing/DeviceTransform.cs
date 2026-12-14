namespace SoloUI.Drawing;

internal readonly record struct DeviceTransform(double A, double B, double C, double D, double E, double F)
{
    internal static DeviceTransform Identity => new(1, 0, 0, 1, 0, 0);
    internal DevicePoint Apply(DevicePoint point) => new((A * point.X) + (C * point.Y) + E,
        (B * point.X) + (D * point.Y) + F);
    internal bool IsFinite => double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C)
        && double.IsFinite(D) && double.IsFinite(E) && double.IsFinite(F);

    internal static DeviceTransform Multiply(DeviceTransform outer, DeviceTransform inner) => new(
        (outer.A * inner.A) + (outer.C * inner.B), (outer.B * inner.A) + (outer.D * inner.B),
        (outer.A * inner.C) + (outer.C * inner.D), (outer.B * inner.C) + (outer.D * inner.D),
        (outer.A * inner.E) + (outer.C * inner.F) + outer.E, (outer.B * inner.E) + (outer.D * inner.F) + outer.F);
}
