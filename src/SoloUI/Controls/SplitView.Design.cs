namespace SoloUI.Controls;

public partial class SplitView
{

    internal int DesignFixedPaneRevision { get; private set; }
    internal int DesignOrientationRevision { get; private set; }
    internal int DesignPositionRevision { get; private set; }
    internal int DesignExternalPositionRevision { get; private set; }
    internal bool HasVisibleSplitter => _splitter.Visible && _firstPane.IsShown && _secondPane.IsShown;

    internal SplitPane DesignPane(bool first) => first ? _firstPane : _secondPane;

    internal DesignSplitterPosition ReadDesignSplitter() => new(_declaredPosition, _splitterIntent);

    internal void SetDesignSplitter(float? declaration) => SetPositionDeclaration(declaration, authoring: true);

    internal void RestoreDesignSplitter(DesignSplitterPosition state)
    {
        VerifyMutable();
        _declaredPosition = state.Declaration;
        // Retain the intent while a pane is hidden, including a pending request that equals today's settled pixel.
        _splitterIntent = state.Intent;
        Invalidate(Affects.Measure | Affects.Paint);
        NoteSplitterIntent(authoring: true);
    }

    private void NoteSplitterIntent(bool authoring)
    {
        DesignPositionRevision++;
        if (!authoring) { DesignExternalPositionRevision++; }
        NotifyDesignSplitView();
    }

    private void NotifyDesignSplitView() => Window?.ActiveDesignSurface?.SplitViewChanged?.Invoke(this);

    internal readonly record struct SplitterIntent(float Value, float Room, bool Settled);

    internal readonly record struct DesignSplitterPosition(float? Declaration, SplitterIntent Intent);
}
