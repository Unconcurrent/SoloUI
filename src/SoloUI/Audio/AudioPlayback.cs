namespace SoloUI.Audio;

/// <summary>Describes a player's current transport state.</summary>
public enum AudioPlaybackState
{
    /// <summary>No source is loaded.</summary>
    Empty,
    /// <summary>A source is loaded and stopped.</summary>
    Ready,
    /// <summary>The player is producing audio or waiting for its first samples.</summary>
    Playing,
    /// <summary>The source is paused.</summary>
    Paused,
    /// <summary>The current source ended.</summary>
    Ended,
    /// <summary>The current operation failed.</summary>
    Failed,
}

/// <summary>Reports the player's state, audible position estimate, and timeline capabilities together.</summary>
public sealed class AudioPlayback
{
    internal AudioPlayback(AudioPlaybackState state, TimeSpan position, TimeSpan? duration, bool canSeek, Exception? error)
    {
        State = state;
        Position = position;
        Duration = duration;
        CanSeek = canSeek;
        Error = error;
    }
    internal bool RemoteBuffering { get; init; }

    /// <summary>Gets the state.</summary>
    public AudioPlaybackState State { get; }
    /// <summary>Gets the estimated position of played content.</summary>
    public TimeSpan Position { get; }
    /// <summary>Gets the duration when the source supplies one.</summary>
    public TimeSpan? Duration { get; }
    /// <summary>Gets whether repositioning is available.</summary>
    public bool CanSeek { get; }
    /// <summary>Gets the transport commands currently available for this item.</summary>
    public MediaAction Actions
    {
        get
        {
            var actions = State switch
            {
                AudioPlaybackState.Empty => MediaAction.None,
                AudioPlaybackState.Ready => MediaAction.Play,
                AudioPlaybackState.Playing => MediaAction.Pause | MediaAction.Stop,
                AudioPlaybackState.Paused => MediaAction.Play | MediaAction.Stop,
                _ => CanSeek ? MediaAction.Play | MediaAction.Stop : MediaAction.Stop,
            };
            return CanSeek ? actions | MediaAction.Seek : actions;
        }
    }
    /// <summary>Gets a playback failure when present.</summary>
    public Exception? Error { get; }
}

/// <summary>Supplies display metadata for a loaded audio item.</summary>
public sealed class AudioMetadata
{
    /// <summary>Gets or sets the title at construction.</summary>
    public string? Title { get; init; }
    /// <summary>Gets or sets the artist at construction.</summary>
    public string? Artist { get; init; }
    /// <summary>Gets or sets the album at construction.</summary>
    public string? Album { get; init; }
    /// <summary>Gets or sets an optional absolute artwork URL at construction.</summary>
    public Uri? Artwork { get; init; }
}

/// <summary>Identifies the playback actions a system media session supports.</summary>
[Flags]
public enum MediaAction
{
    /// <summary>No system transport actions are available.</summary>
    None = 0,
    /// <summary>Start or resume.</summary>
    Play = 1,
    /// <summary>Pause.</summary>
    Pause = 2,
    /// <summary>Stop.</summary>
    Stop = 4,
    /// <summary>Seek to a position.</summary>
    Seek = 8,
    /// <summary>Advance to the next item.</summary>
    Next = 16,
    /// <summary>Return to the previous item.</summary>
    Previous = 32,
}

/// <summary>Identifies the metadata fields an operating-system media registration can publish.</summary>
[Flags]
public enum MediaMetadataFields
{
    /// <summary>No metadata fields are available.</summary>
    None = 0,
    /// <summary>The track title.</summary>
    Title = 1,
    /// <summary>The artist name.</summary>
    Artist = 2,
    /// <summary>The album name.</summary>
    Album = 4,
    /// <summary>An artwork URL.</summary>
    Artwork = 8,
}

/// <summary>Describes a well-formed audio request that the playback route could not fulfill.</summary>
public sealed class AudioUnavailableException : Exception
{
    /// <summary>Creates an audio failure with a description and optional cause.</summary>
    public AudioUnavailableException(string message, Exception? innerException = null) : base(message, innerException) { }
}

/// <summary>Indicates that the browser needs a trusted user gesture before playback.</summary>
public sealed class AudioActivationRequiredException : Exception
{
    /// <summary>Creates an activation failure.</summary>
    public AudioActivationRequiredException() : base("Audio requires an active browser playback context.") { }
}
