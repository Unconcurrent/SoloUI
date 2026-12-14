using SoloUI.Platform;

namespace SoloUI.Audio;

internal interface IAudioServiceHost
{
    IAudioOutputProvider? Output { get; }
    IMediaSessionProvider? Media { get; }
    IAudioOutput? ActiveOutput { get; set; }
    void VerifyAccess();
    void VerifyOwnerThread();
    bool Owns(Window window);
    void Post(PostedWork work);
    void WakePlaybackProgress();
    bool RunPlaybackProgress(in PostedWork work);
    void Cancel();
}

internal sealed class ApplicationAudioHost(Application application) : IAudioServiceHost
{
    public IAudioOutputProvider? Output => application.RunningServices.AudioOutput;
    public IMediaSessionProvider? Media => application.RunningServices.MediaSession;
    public IAudioOutput? ActiveOutput
    {
        get => application.ActiveAudioOutput;
        set => application.ActiveAudioOutput = value;
    }

    public void VerifyAccess() => _ = application.RunningServices;
    public void VerifyOwnerThread() => application.ThrowIfNotOwningThread();
    public bool Owns(Window window) => window.Host is { IsRetiring: false } host && host.Application == application;
    public void Post(PostedWork work) => application.Posts.TryPost(work);
    public void WakePlaybackProgress() => application.Wake();
    public bool RunPlaybackProgress(in PostedWork work) => application.RunAudioPlaybackProgress(work);
    public void Cancel() => application.CancelAudio();
}
