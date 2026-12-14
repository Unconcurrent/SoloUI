namespace SoloUI.Drawing;

/// <summary>The integral pixel origin of a control's canvas.</summary>
internal readonly record struct PhysicalPoint(long X, long Y)
{
    internal bool IsWide => X is < int.MinValue or > int.MaxValue || Y is < int.MinValue or > int.MaxValue;

    internal double AddX(double value) => LayoutRounding.AddPhysical(value, X);

    internal double AddY(double value) => LayoutRounding.AddPhysical(value, Y);

    internal DevicePoint Add(DevicePoint point) => new(AddX(point.X), AddY(point.Y));
}
