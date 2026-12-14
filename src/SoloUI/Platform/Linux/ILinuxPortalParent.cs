namespace SoloUI.Platform.Linux;

internal interface ILinuxPortalParent : IDisposable
{
    bool Ready { get; }
    long Deadline => long.MaxValue;
    string Identifier { get; }
    PlatformException? Failure { get; }
    void CheckDeadline() { }
}
