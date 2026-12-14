namespace SoloUI.Platform.X11;

// The backend transfers these copied bytes and map into selection ownership.
// They are never backed by application-mutable storage.
internal sealed record X11SelectionPayload(uint Owner, uint Timestamp, uint Sequence, IReadOnlyDictionary<uint, byte[]> Formats,
    Action<X11TextPublication>? PublishedText);

internal readonly record struct X11TextPublication(uint Requestor, uint Target, uint Timestamp, uint Sequence);
