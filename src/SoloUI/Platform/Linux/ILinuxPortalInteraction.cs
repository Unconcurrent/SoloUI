namespace SoloUI.Platform.Linux;

// The service owner pumps native interactions between framework turns and ends
// them before disposing their shared request transport and display connection.
internal interface ILinuxPortalInteraction : IDisposable
{
    bool Finished { get; }

    long Deadline => long.MaxValue;

    void Pump();

    void End(PlatformException failure);
}
