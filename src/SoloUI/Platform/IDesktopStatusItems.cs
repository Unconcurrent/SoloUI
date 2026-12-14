namespace SoloUI.Platform;

internal interface IDesktopStatusItems
{
    ValueTask<Result<IPlatformStatusItem, PlatformException>> CreateAsync(StatusItemSnapshot snapshot, Action<long, int> invoke);
}

internal interface IPlatformStatusItem : IDisposable
{
    Result<PlatformException> Update(StatusItemSnapshot snapshot);
}
