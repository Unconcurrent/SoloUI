# Audio playback

Use `Application.Audio` from the running UI thread. It shares one default output between sound effects and players. Playback
opens the device on demand. A platform can expose audio output without exposing system media controls.
If an open device reports a failure, playback makes one replacement attempt and resubmits frames the device had yet to
confirm. A failed replacement reports a playback error.
The route closes after the last sound drains. A later sound opens it on demand. A desktop render owner can mix
already supplied PCM and confirm playback while the application dispatcher is busy. Playback events are coalesced
and delivered on the application dispatcher.
If native cleanup stays pending after rendering has stopped, playback can start a successor after a short grace period.
One previous owner can keep cleaning up on its original thread. If both owners are stuck closing, playback reports an
unavailable route until either owner finishes cleanup. A provider retains any in-flight native submission until it returns.

## Short sounds

Build a `SoundClip` with `SoundClip.FromPcm` or await `SoundClip.LoadAsync` once and retain the clip. Each play returns an
independent voice. A successful play means the voice was admitted. Its `Completion` result reports whether the clip played
or was stopped, or carries a playback error. `Stop` prevents further mixing of that voice. Samples already submitted to
the device can finish.

```csharp
var clip = SoundClip.FromPcm(new PcmFormat(48_000, 1), monoSamples);
var voice = await app.Audio.PlayAsync(clip, gain: 0.3f);
if (voice.IsSuccess)
{
    var completion = await voice.Value.Completion;
    // Inspect completion.IsSuccess and completion.Value before handling the result.
}
```

SoloTerm uses this path for terminal BEL. An embedded `TerminalControl` exposes a `Bell` event for the host to handle.

## A track or a PCM stream

Create an `AudioPlayer`, then use `LoadAsync` for an encoded stream or `LoadPcmAsync` for an `IPcmSource`. Loading leaves
the player ready for a separate play request. Borrowed input stays open. Pass `leaveOpen: false` to transfer ownership.
An input belongs to one player until it has been unloaded, its outstanding operations have settled, and its cleanup has finished.
For an owned input, that responsibility begins when the load reserves it. A canceled queued load releases the input.
Dispose the player asynchronously when the view or track owner retires.
Application shutdown cancels output and sources. A background output route closes on its own worker when cancellation
reaches it. Idle inputs and unopened transfers begin cleanup immediately. Pending source operations keep their input and borrowed buffer until they settle. Owned cleanup can then
finish after the dispatcher stops. Await player disposal in the window's `Closing` handler if cleanup must finish before
exit. Shutdown reports cleanup failures that have already settled. The same player disposal task reports later failures.
Stop cancels earlier Play requests, including one still waiting for the first decoded frames. When that first read is
still pending, Stop can complete while rewind or source cleanup waits for it. The callback retains its buffer and the
player serializes later source commands behind that cleanup. A deferred cleanup failure appears in the playback state.

```csharp
var created = app.Audio.CreatePlayer();
if (created.IsSuccess)
{
    var player = created.Value; // Retain and dispose this player with the view.
    var loaded = await player.LoadAsync(encodedStream, new AudioMetadata { Title = "Evening mix" });
    if (loaded.IsSuccess)
    {
        playbackBar.Player = player;
    }
}
```

### Streaming AAC

Call `await player.LoadStreamingAsync(address)` with an absolute HTTP or HTTPS URI and check the returned result before playing. `PlaybackBar` shows **Buffering…** while the player waits for compressed data. A custom view can read `player.IsBuffering` when `PlaybackChanged` fires.

Use a non-fragmented M4A file with mono or stereo AAC-LC, 1,024 samples per packet, a movie index up to 8 MiB and up to 512,000 packets. The player reads the index and requests compressed audio in ranges of up to 128 KiB. A seek starts one packet early to reconstruct the audio overlap. The player keeps the index and a bounded read buffer.

For fast starts, place the movie index first and enable HTTP byte ranges. If the server ignores ranges, the player reads forward and reopens the stream for a backward seek. In that case a file with its index at the end requires a sequential pass before playback. For cross-origin browser streams, allow the application origin and expose `Content-Range` on partial responses.

### PCM sources

A PCM source declares its sample rate and one or two interleaved channels. `ReadAsync` receives borrowed buffer memory
and returns a count of complete frames. Return zero at EOF and await data if availability is temporary. Observe
cancellation and stop using the buffer before returning. A seekable source reports the actual position where it landed.
By default, the player starts raw reads and seeks on the dispatcher. A source can opt into worker reads with
`SupportsBackgroundReads`. A prepared native route uses a worker for that source and for encoded input from a standard
`FileStream` or `MemoryStream`. Seeks and playback events still start on the dispatcher. Source acknowledgments and
resource disposal should be able to finish independently of it, including after application shutdown.
The player's position estimates consumed content. It stays distinct from the decoder cursor and stops advancing during
an underrun. `PlaybackBar` shows elapsed time and enables seeking when the duration is finite and the player can seek.
Set `ShowStop` to false to omit the Stop button. Use `Playback.Actions` to enable custom transport buttons.

The decoders accept mono or stereo integer PCM and float WAVE, seekable MP3, and seekable Ogg Vorbis. WAVE admits
8-, 16-, 24-, and 32-bit integers and IEEE float32. Start compressed streams at position zero. Use a seekable
memory stream for MP3 and Vorbis in the browser. On native hosts the synchronous compressed codec calls run on bounded
.NET tasks. Native compressed playback refills independently of clip preparation. It prepares an initial PCM reserve
based on the endpoint buffer, and a short stream starts with its available frames. A compressed stream must support serial
access from different threads. Cancellation prevents queued
jobs from starting. An in-progress codec or source call retains ownership until it returns.
A forward-only WAVE stream reads its data incrementally.
WAVE extensible uses the same PCM layouts for mono and stereo. The Vorbis adapter plays one logical stream per player.

## System transport controls

Call `RegisterMediaAsync` with your player and its window. Disposing the returned registration clears its published
session. The registration exposes the controls offered by that provider. Transport actions use the same player as the
on-screen bar. Supply a playlist callback if the app implements Next and Previous.
Check `MediaRegistration.MetadataFields` for title, artist, album, and artwork support. The system may render only some of
the fields it accepts.

- Windows uses shared WASAPI, follows the default multimedia output, and associates system transport controls with a shown window.
- X11 and Wayland share PulseAudio output, including PipeWire's Pulse service, and publish optional MPRIS controls.
  The native Pulse route opens, mixes, submits and closes on one on-demand output thread.
  Compressed decoding feeds the buffer separately, so a decoder stall does not hold the output thread.
- AppKit uses Core Audio and MediaPlayer. Its registration publishes text metadata and timeline data.
- The public SoloUI browser host uses Web Audio in a secure context with AudioWorklet support. Playback needs a
  trusted user gesture. Call Play from the input handler and retry after `AudioActivationRequiredException`.
  When the browser can initialize a worker, clips and streamed players share its mixer.
  For `LoadStreamingAsync`, the worker also requests and decodes the audio independently of page rendering. The worklet returns frames
  directly to the worker. A standard `MemoryStream` of up to 1 MiB starting at position zero supplies a snapshot
  for worker decoding. Larger inputs use incremental reads through the page decoder and feed the same worker mixer.
  The stream follows the caller's `leaveOpen` choice. Application PCM callbacks run on the page. A blocked callback
  can pause its own supply while independently supplied voices continue. Player events come from confirmed worker
  progress. Browsers where the worker cannot initialize use the page playback path.
  Web Audio output and browser Media Session are separate capabilities. The browser package consumer has a PCM
  clip and a streamed tone with optional Media Session controls.

Try the **Playback** page in the Component Showcase to hear an independent cue while a generated track plays and to operate the same
track through the on-screen bar and the operating system.
