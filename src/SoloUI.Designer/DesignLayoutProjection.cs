using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

/// <summary>The ordinary geometry operation that an application can preview.</summary>
public enum DesignLayoutOperation
{
    /// <summary>Move an existing control.</summary>
    Move,
    /// <summary>Resize an existing control from a corner.</summary>
    Resize,
}

/// <summary>The settled state of one participant before applying a proposed layout.</summary>
public readonly struct DesignLayoutParticipant
{
    internal DesignLayoutParticipant(Control control, RectangleF bounds, Rectangle deviceBounds, SizeF available, SizeF desiredSize)
    {
        Control = control;
        Bounds = bounds;
        DeviceBounds = deviceBounds;
        Available = available;
        DesiredSize = desiredSize;
    }

    /// <summary>Gets the exact existing identity.</summary>
    public Control Control { get; }

    /// <summary>Gets the current logical bounds relative to the parent.</summary>
    public RectangleF Bounds { get; }

    /// <summary>Gets the current device bounds on the edited window.</summary>
    public Rectangle DeviceBounds { get; }

    /// <summary>Gets the last logical measure offer.</summary>
    public SizeF Available { get; }

    /// <summary>Gets the last settled desired size.</summary>
    public SizeF DesiredSize { get; }
}

/// <summary>A read-only snapshot and the ordinary request to preview.</summary>
public sealed class DesignLayoutRequest
{
    internal DesignLayoutRequest(DesignLayoutOperation operation, PointF location, SizeF? size, Edges edges,
        Rectangle? expectedBounds, bool rebaseAnchor, float scale, bool rootArranges, Control? measureBoundary,
        IReadOnlyList<DesignLayoutParticipant> participants)
    {
        Operation = operation;
        Location = location;
        Size = size;
        Edges = edges;
        ExpectedBounds = expectedBounds;
        RebaseAnchor = rebaseAnchor;
        Scale = scale;
        RootArranges = rootArranges;
        MeasureBoundary = measureBoundary;
        Participants = participants;
    }

    /// <summary>Gets the operation registered for this exact control.</summary>
    public DesignLayoutOperation Operation { get; }

    /// <summary>Gets the proposed authored location.</summary>
    public PointF Location { get; }

    /// <summary>Gets the proposed authored size for resize, or null for Move.</summary>
    public SizeF? Size { get; }

    /// <summary>Gets the dragged edges for resize.</summary>
    public Edges Edges { get; }

    /// <summary>Gets the constrained device bounds for resize, or null for Move.</summary>
    public Rectangle? ExpectedBounds { get; }

    /// <summary>Gets whether resize rebases the warm anchor placement.</summary>
    public bool RebaseAnchor { get; }

    /// <summary>Gets the scale of the original showing.</summary>
    public float Scale { get; }

    /// <summary>Gets whether the showing requires root arrangement.</summary>
    public bool RootArranges { get; }

    /// <summary>Gets the nearest owner to which incremental measurement propagates.</summary>
    public Control? MeasureBoundary { get; }

    /// <summary>Gets the complete participant list with each parent before its children.</summary>
    public IReadOnlyList<DesignLayoutParticipant> Participants { get; }
}

/// <summary>Prospective geometry and ordered local paint for the existing affected controls.</summary>
public sealed partial class DesignLayoutProjection
{
    private readonly Dictionary<Control, RectangleF> _placements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PaintBox, List<DesignPaintCommand>> _paint = new(ReferenceEqualityComparer.Instance);

    /// <summary>Adds the final logical bounds relative to the control's projected parent.</summary>
    public void Place(Control control, RectangleF bounds)
    {
        ArgumentNullException.ThrowIfNull(control);
        _placements.Add(control, bounds);
    }

    /// <summary>Adds a solid fill in the PaintBox's local coordinates, in drawing order.</summary>
    public void Fill(PaintBox control, RectangleF bounds, Color color) => AddPaint(control, new(bounds, color));

    /// <summary>Adds immutable fitted artwork in the same drawing order as local fills.</summary>
    /// <param name="control">The exact affected PaintBox.</param>
    /// <param name="icon">The shared artwork.</param>
    /// <param name="bounds">The finite local box with nonnegative dimensions.</param>
    /// <param name="tint">The resolved SVG currentColor. Explicit artwork colors remain visible.</param>
    /// <exception cref="ArgumentException"><paramref name="tint"/> is empty.</exception>
    public void DrawIcon(PaintBox control, Drawing.Icon icon, RectangleF bounds, Color tint)
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (tint.IsEmpty) { throw new ArgumentException("Resolve the icon tint before projection.", nameof(tint)); }
        AddPaint(control, new(bounds, tint, icon));
    }

    /// <summary>Adds an immutable sequence at the current position in the PaintBox drawing order.</summary>
    public void DrawSequence(PaintBox control, Drawing.DrawingSequence sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        AddPaint(control, new(default, default, Sequence: sequence));
    }

    private void AddPaint(PaintBox control, DesignPaintCommand command)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (!_paint.TryGetValue(control, out var commands)) { _paint.Add(control, commands = []); }
        commands.Add(command);
    }
}
