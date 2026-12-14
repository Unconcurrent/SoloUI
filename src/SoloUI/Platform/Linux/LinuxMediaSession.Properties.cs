using SoloUI.Audio;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxMediaSession
{
    private static readonly string[] _rootProperties =
        ["Identity", "CanQuit", "CanRaise", "HasTrackList", "SupportedUriSchemes", "SupportedMimeTypes"];
    private static readonly string[] _playerProperties =
        ["PlaybackStatus", "LoopStatus", "Rate", "Shuffle", "Metadata", "Volume", "Position", "MinimumRate",
            "MaximumRate", "CanGoNext", "CanGoPrevious", "CanPlay", "CanPause", "CanSeek", "CanControl"];

    private bool ReadPropertyCall(string? method, ref DbusReader reader, ref DbusWriter writer)
    {
        if (!reader.TryString(out string contract) || contract is not (_root or _player)) { return false; }
        if (method == "GetAll") { return WriteProperties(ref writer, contract, changedOnly: false); }
        return method == "Get" && reader.TryString(out string name) && WriteProperty(ref writer, contract, name);
    }

    private void SendPropertiesChanged()
    {
        using var message = DbusMessage.CreateSignal(_path, _properties, "PropertiesChanged");
        if (message is null) { return; }
        var writer = message.Append();
        if (writer.String(_player) && WriteProperties(ref writer, _player, changedOnly: true) && WriteEmptyStrings(ref writer))
        {
            _ = bus.Send(message);
        }
    }

    private bool WriteProperties(ref DbusWriter writer, string contract, bool changedOnly)
    {
        if (!writer.Open('a', "{sv}\0"u8, out var array)) { return false; }
        try
        {
            foreach (string name in contract == _root ? _rootProperties : _playerProperties)
            {
                if (changedOnly && name == "Position") { continue; }
                if (!array.Open('e', [], out var entry)) { return false; }
                try
                {
                    if (!entry.String(name) || !WriteProperty(ref entry, contract, name) || !array.Close(ref entry)) { return false; }
                }
                finally { if (entry.IsOpen) { array.Abandon(ref entry); } }
            }
            return writer.Close(ref array);
        }
        finally { if (array.IsOpen) { writer.Abandon(ref array); } }
    }

    private bool WriteProperty(ref DbusWriter writer, string contract, string name)
    {
        ReadOnlySpan<byte> type = (contract, name) switch
        {
            (_root, "Identity") or (_player, "PlaybackStatus" or "LoopStatus") => "s\0"u8,
            (_root, "SupportedUriSchemes" or "SupportedMimeTypes") => "as\0"u8,
            (_root, "CanQuit" or "CanRaise" or "HasTrackList") => "b\0"u8,
            (_player, "Shuffle" or "CanGoNext" or "CanGoPrevious" or "CanPlay" or "CanPause" or "CanSeek" or "CanControl") => "b\0"u8,
            (_player, "Volume" or "Rate" or "MinimumRate" or "MaximumRate") => "d\0"u8,
            (_player, "Position") => "x\0"u8,
            (_player, "Metadata") => "a{sv}\0"u8,
            _ => [],
        };
        if (type.IsEmpty || !writer.Open('v', type, out var value)) { return false; }
        try
        {
            bool written = name switch
            {
                "Identity" => value.String("SoloUI"),
                "PlaybackStatus" => value.String(_playback?.State switch
                {
                    AudioPlaybackState.Playing => "Playing",
                    AudioPlaybackState.Paused => "Paused",
                    _ => "Stopped",
                }),
                "LoopStatus" => value.String("None"),
                "SupportedUriSchemes" or "SupportedMimeTypes" => WriteEmptyStrings(ref value),
                "Rate" or "Volume" or "MinimumRate" or "MaximumRate" => value.Double(1),
                "Position" => value.Int64((_playback?.Position.Ticks ?? 0) / 10),
                "Metadata" => WriteMetadata(ref value),
                "CanGoNext" => value.Boolean(Can(MediaAction.Next)),
                "CanGoPrevious" => value.Boolean(Can(MediaAction.Previous)),
                "CanPlay" => value.Boolean(Can(MediaAction.Play)),
                "CanPause" => value.Boolean(Can(MediaAction.Pause)),
                "CanSeek" => value.Boolean(Can(MediaAction.Seek)),
                "CanControl" => value.Boolean(_actions != MediaAction.None),
                _ => value.Boolean(false),
            };
            return written && writer.Close(ref value);
        }
        finally { if (value.IsOpen) { writer.Abandon(ref value); } }
    }

    private bool WriteMetadata(ref DbusWriter writer)
    {
        if (!writer.Open('a', "{sv}\0"u8, out var entries)) { return false; }
        try
        {
            if (_playback is { State: not AudioPlaybackState.Empty } playback)
            {
                if (!MetadataEntry(ref entries, "mpris:trackid", "o\0"u8, Track) ||
                    playback.Duration is { } duration && !MetadataEntry(ref entries, "mpris:length", "x\0"u8, "", duration.Ticks / 10) ||
                    _metadata?.Title is { } title && !MetadataEntry(ref entries, "xesam:title", "s\0"u8, title) ||
                    _metadata?.Artist is { } artist && !MetadataEntry(ref entries, "xesam:artist", "as\0"u8, artist) ||
                    _metadata?.Album is { } album && !MetadataEntry(ref entries, "xesam:album", "s\0"u8, album) ||
                    _metadata?.Artwork is { } art && !MetadataEntry(ref entries, "mpris:artUrl", "s\0"u8, art.AbsoluteUri))
                {
                    return false;
                }
            }
            return writer.Close(ref entries);
        }
        finally { if (entries.IsOpen) { writer.Abandon(ref entries); } }
    }

    private static bool MetadataEntry(ref DbusWriter writer, string name, ReadOnlySpan<byte> type, string content, long number = 0)
    {
        if (!writer.Open('e', [], out var entry)) { return false; }
        try
        {
            if (!entry.String(name) || !entry.Open('v', type, out var value)) { return false; }
            try
            {
                string text = content.Replace('\0', '\uFFFD');
                bool written = type[0] switch
                {
                    (byte)'s' => value.String(text),
                    (byte)'o' => value.ObjectPath(text),
                    (byte)'x' => value.Int64(number),
                    _ => WriteStringArray(ref value, text),
                };
                return written && entry.Close(ref value) && writer.Close(ref entry);
            }
            finally { if (value.IsOpen) { entry.Abandon(ref value); } }
        }
        finally { if (entry.IsOpen) { writer.Abandon(ref entry); } }
    }

    private static bool WriteEmptyStrings(ref DbusWriter writer) =>
        writer.Open('a', "s\0"u8, out var strings) && writer.Close(ref strings);

    private static bool WriteStringArray(ref DbusWriter writer, string text)
    {
        if (!writer.Open('a', "s\0"u8, out var strings)) { return false; }
        try { return strings.String(text) && writer.Close(ref strings); }
        finally { if (strings.IsOpen) { writer.Abandon(ref strings); } }
    }
}
