namespace SoloUI.Export;

/// <summary>A fresh document root and its ordered, non-overlapping vertical flow blocks.</summary>
/// <remarks>Declare the controls that contain the document content in reading order.</remarks>
public sealed record ExportFlowDocument(Control Root, IReadOnlyList<ExportFlowBlock> Blocks);

/// <summary>Declares legal page breaks for one control in a flow document.</summary>
/// <param name="Control">The participating control within the document.</param>
/// <param name="Breaks">The permitted internal break points.</param>
/// <param name="BreakBefore">Starts this block on a new page when content precedes it.</param>
/// <param name="KeepWithNext">Keeps the last fragment with the next nonempty block's first fragment.</param>
/// <param name="KeepTogether">Keeps all fragments of this block on the same page.</param>
/// <param name="RepeatHeader">Uses the first visible table row as a header on each continuation page.</param>
public sealed record ExportFlowBlock(Control Control, ExportFlowBreaks Breaks = ExportFlowBreaks.Block,
    bool BreakBefore = false, bool KeepWithNext = false, bool KeepTogether = false, bool RepeatHeader = false);

/// <summary>Identifies the layout boundaries at which a flow block can split.</summary>
public enum ExportFlowBreaks
{
    /// <summary>The control is indivisible.</summary>
    Block,
    /// <summary>A standard, untrimmed text visual can split between its shaped lines.</summary>
    ParagraphLines,
    /// <summary>A vertical StackPanel of fully realized row controls can split between its rows.</summary>
    TableRows
}
