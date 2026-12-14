namespace SoloUI.Platform;

internal sealed record DesktopSessionToken(string Desktop, string Id);

// The application owns the saved window and decides whether this showing still belongs to it.
internal sealed class DesktopWindowSession(Guid windowId, DesktopSessionToken? token, Func<bool> retain, Action changed)
{
    internal Guid WindowId { get; } = windowId;
    internal DesktopSessionToken? Token { get; private set; } = token;
    internal bool Retain => retain();

    internal void UpdateToken(DesktopSessionToken? value)
    {
        if (Token == value) { return; }
        Token = value;
        changed();
    }
}
