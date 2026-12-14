using System.Drawing;

namespace SoloUI.Inspection;

/// <summary>An expected inspector refusal, including stale references and unavailable operations.</summary>
/// <param name="code">The stable machine-readable failure code.</param>
/// <param name="message">The reason the operation could not complete.</param>
public sealed class InspectorException(string code, string message) : Exception(message)
{
    /// <summary>Gets the machine-readable failure code.</summary>
    public string Code { get; } = code;
}

/// <summary>A session-scoped reference to a control or a realized keyed row.</summary>
public sealed class InspectorTarget
{
    internal InspectorTarget(InspectorSession session, int id, Control control)
    {
        Session = session;
        Id = id;
        Control = control;
        Attachment = control.Attachment;
    }

    /// <summary>Gets the reference used by this session's structured protocol.</summary>
    public int Id { get; }
    internal InspectorSession Session { get; }
    internal Control Control { get; }
    internal int Attachment { get; }
    internal Controls.ItemSource? Source { get; init; }
    internal long? Key { get; init; }
    internal int OrderVersion { get; init; }
    internal RectangleF RowBounds { get; init; }
    internal Controls.ItemView.InspectorRowIdentity Realization { get; init; }
}

/// <summary>A point or rectangle in surface logical units.</summary>
/// <param name="X">The horizontal origin.</param>
/// <param name="Y">The vertical origin.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct InspectorBounds(float X, float Y, float Width, float Height);

/// <summary>An immutable snapshot from SoloUI's own inspector, independent of accessibility providers.</summary>
public sealed class InspectorState
{
    /// <summary>Gets whether delivered input retired this reference. Other fields retain its last observed state.</summary>
    public bool Retired { get; private set; }

    internal InspectorState AsRetired()
    {
        var snapshot = (InspectorState)MemberwiseClone();
        snapshot.Retired = true;
        return snapshot;
    }

    /// <summary>Gets the session reference.</summary>
    public required int Target { get; init; }
    /// <summary>Gets the parent reference, or zero for a surface root.</summary>
    public int Parent { get; init; }
    /// <summary>Gets the authored name.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the control's CLR type name.</summary>
    public required string Kind { get; init; }
    /// <summary>Gets display text, masked when sensitive.</summary>
    public required string Text { get; init; }
    /// <summary>Gets the shared semantic role, independent of the CLR type.</summary>
    public string Role { get; init; } = "";
    /// <summary>Gets the shared associated popup role, including before it opens, or empty when absent.</summary>
    public string? PopupRole { get; init; }
    /// <summary>Gets the shared display name, masked when sensitive.</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>Gets the shared value, omitted when absent or sensitive.</summary>
    public string? Value { get; init; }
    /// <summary>Gets the shared semantic state flags.</summary>
    public ControlDescriptionState SemanticState { get; init; }
    /// <summary>Gets the shared supported semantic action flags.</summary>
    public ControlAction SemanticActions { get; init; }
    /// <summary>Gets the supported inspector operations.</summary>
    public required string[] Actions { get; init; }
    /// <summary>Gets the bounds relative to the containing surface.</summary>
    public InspectorBounds Bounds { get; init; }
    /// <summary>Gets the confirmed surface viewport.</summary>
    public InspectorBounds Viewport { get; init; }
    /// <summary>Gets the browser surface bounds in page CSS units, or null outside a browser.</summary>
    public InspectorBounds? PageBounds { get; init; }
    /// <summary>Gets the surface's physical pixels per logical unit.</summary>
    public float Scale { get; init; }
    /// <summary>Gets whether the control and its ancestors are visible.</summary>
    public bool Visible { get; init; }
    /// <summary>Gets whether the control and its ancestors are enabled.</summary>
    public bool Enabled { get; init; }
    /// <summary>Gets whether current visibility, enabled state, modality and routing permit input delivery.</summary>
    public bool InputAvailable { get; init; }
    /// <summary>Gets whether the control has keyboard focus.</summary>
    public bool Focused { get; init; }
    /// <summary>Gets whether the control permits focus requests.</summary>
    public bool Focusable { get; init; }
    /// <summary>Gets whether the realized record is selected.</summary>
    public bool Selected { get; init; }
    /// <summary>Gets the number of selected records in an item view.</summary>
    public int SelectedCount { get; init; }
    /// <summary>Gets the realized record key, when present.</summary>
    public long? RecordKey { get; init; }
    /// <summary>Gets the keyed focused record, when available.</summary>
    public long? FocusedRecordKey { get; init; }
    /// <summary>Gets whether the focused record intersects the current item viewport.</summary>
    public bool FocusedRecordVisible { get; init; }
    /// <summary>Gets the vertical scroll offset for an item view.</summary>
    public double ScrollOffset { get; init; }
    /// <summary>Gets the last scroll copy result and any reason for repair or repaint.</summary>
    public string? ScrollCopyResult { get; init; }
    /// <summary>Gets the effective theme row height.</summary>
    public float RowHeight { get; init; }
    /// <summary>Gets the latest successfully handed-off paint version.</summary>
    public ulong PresentedFrame { get; init; }
    /// <summary>Gets whether text and pixels are protected from inspection.</summary>
    public bool Sensitive { get; init; }
}

/// <summary>A captured presented frame, cropped and masked before PNG encoding.</summary>
/// <param name="Png">The encoded PNG bytes.</param>
/// <param name="Bounds">The crop in surface logical units.</param>
/// <param name="Scale">The physical pixels per logical unit.</param>
/// <param name="PresentedFrame">The successfully handed-off paint version.</param>
public sealed record InspectorCapture(byte[] Png, InspectorBounds Bounds, float Scale, ulong PresentedFrame);
