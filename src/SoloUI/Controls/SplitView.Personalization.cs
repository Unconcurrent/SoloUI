namespace SoloUI.Controls;

public partial class SplitView : IPersonalizedControl
{
    /// <summary>Gets the stable key for this split view within its window's personalization scope.</summary>
    public string? PersonalizationKey { get; init; }

    /// <summary>Gets whether an explicitly keyed split view restores and saves the user's splitter position.</summary>
    public bool PersistPersonalization { get; init; } = true;

    private string PersonalizationKind => IsHorizontal ? "split-horizontal" : "split-vertical";

    void IPersonalizedControl.RestorePersonalization(PersonalizationValue value)
    {
        if (value.Kind == PersonalizationKind && value.Splitter is float position && float.IsFinite(position) && position >= 0)
        {
            RequestSplitterPosition(position, authoring: false, declarationChanged: false);
        }
    }

    internal void SaveSplitterPersonalization(float initial)
    {
        if (!PersistPersonalization || PersonalizationKey is not { Length: > 0 } ||
            Window?.Host?.Application is not { Personalization: not null } app ||
            !_firstPane.IsShown || !_secondPane.IsShown) { return; }

        float position = ResolvePaneLayout(Padding.Inset(LocalBounds.Size)).Position;
        if (position != initial)
        {
            string kind = PersonalizationKind;
            app.SavePersonalization(this, _ => new(kind, Splitter: position));
        }
    }
}
