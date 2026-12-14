namespace SoloUI.Platform;

internal interface IMimeClipboard
{
    bool SupportsPrimary { get; }
    ValueTask<Result<IReadOnlyDictionary<string, byte[]>, Exception>> ReadAsync(bool primary, IReadOnlyList<string> formats);
    Result<ClipboardUnavailableException> Set(bool primary, IReadOnlyDictionary<string, byte[]> formats);
}
