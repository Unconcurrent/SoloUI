using System.Runtime.InteropServices.JavaScript;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    [JSImport("descriptions", _module)] internal static partial void Descriptions(int surface, nint address, int length);
    [JSImport("editorRevision", _module)]
    internal static partial void EditorRevision(int surface, int revision);

    [JSImport("scheduleDescriptions", _module)] internal static partial void ScheduleDescriptions(int surface);

    [JSExport]
    internal static void PublishDescriptions(int id) => Current?.Find(id)?.Descriptions?.PublishPending();

    [JSImport("settleEditor", _module)] internal static partial void SettleEditor(int surface);

    [JSExport]
    internal static string? SemanticName(int surface, int node) =>
        Current?.Find(surface)?.Descriptions?.FullName(node);

    [JSExport]
    internal static void ConsumeEditor(int id) => Current?.Find(id)?.Descriptions?.Flush(consume: true);

    [JSExport]
    internal static Task<bool> SemanticAction(int surface, int node, int action, string? value, bool trusted) =>
        Current?.Find(surface)?.Descriptions?.Action(node, action, value, trusted) ?? Task.FromResult(false);

    [JSExport]
    internal static bool SemanticPage(int surface, int node, int start) =>
        Current?.Find(surface)?.Descriptions?.Page(node, start) == true;

    [JSExport]
    internal static void SemanticConnection(int surface, bool connected)
    {
        var platform = Current;
        platform?.Find(surface)?.SemanticConnection(connected);
        platform?.Pump();
    }

    [JSExport]
    internal static void ReplaceText(int surface, int revision, int start, int length, string text)
    {
        var platform = Current;
        if (platform?.Find(surface) is not { } target || !target.TextState.Enabled ||
            target.TextState.Revision != revision || target.TextState.DocumentSelection is null ||
            start < 0 || length < 0 || start > int.MaxValue - length) { return; }
        target.Descriptions?.DeferEditor();
        platform.Enqueue(new(BrowserPlatform.EventKind.Text, target)
        { Revision = revision, Text = text, Replacement = new(new(start, length), text.Length) });
        platform.Pump();
    }

    [JSExport]
    internal static bool SelectText(int surface, int node, string revision, int anchor, int caret) =>
        Current?.Find(surface)?.Descriptions?.SelectText(node, revision, anchor, caret) == true;
}
