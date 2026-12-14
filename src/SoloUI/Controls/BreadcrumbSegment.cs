using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>An immutable route segment supplied to a <see cref="BreadcrumbBar"/>.</summary>
public sealed class BreadcrumbSegment
{
    /// <summary>Creates a segment with a stable key and display text.</summary>
    public BreadcrumbSegment(object key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        Key = key;
        Text = text;
    }

    /// <summary>Gets the application identity. Keys in a route must be distinct.</summary>
    public object Key { get; }

    /// <summary>Gets the segment's display text. Duplicate captions are permitted.</summary>
    public string Text { get; }
}

/// <summary>Identifies an invoked breadcrumb ancestor.</summary>
public sealed class BreadcrumbInvokedEventArgs : EventArgs
{
    internal BreadcrumbInvokedEventArgs(BreadcrumbSegment segment, InvocationContext invocation)
    {
        Segment = segment;
        Invocation = invocation;
    }

    /// <summary>Gets the exact segment selected from the current route.</summary>
    public BreadcrumbSegment Segment { get; }

    /// <summary>Gets the input that invoked the segment.</summary>
    public InvocationContext Invocation { get; }
}
