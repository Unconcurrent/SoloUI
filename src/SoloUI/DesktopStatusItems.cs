using SoloUI.Drawing;
using SoloUI.Platform;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI;

/// <summary>A command in a desktop status item's menu.</summary>
/// <param name="Id">The stable positive ID delivered when the command is invoked.</param>
/// <param name="Text">The menu label.</param>
/// <param name="Enabled">Whether the item can be invoked.</param>
public readonly record struct DesktopStatusCommand(int Id, string Text, bool Enabled = true);

/// <summary>The icon, tooltip and menu offered to the desktop.</summary>
public sealed class DesktopStatusItemOptions
{
    /// <summary>Creates the options with the artwork shown by the desktop.</summary>
    public DesktopStatusItemOptions(Icon icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        Icon = icon;
    }

    /// <summary>Gets the artwork shown by the desktop.</summary>
    public Icon Icon { get; }

    /// <summary>Gets the tooltip or status title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the commands in menu order.</summary>
    public IReadOnlyList<DesktopStatusCommand> Menu { get; init; } = [];

    internal StatusItemSnapshot Snapshot(long version)
    {
        ArgumentNullException.ThrowIfNull(Title);
        ArgumentNullException.ThrowIfNull(Menu);
        var menu = Menu.ToArray();
        var ids = new HashSet<int>();
        foreach (var command in menu)
        {
            if (command.Id <= 0 || !ids.Add(command.Id) || string.IsNullOrWhiteSpace(command.Text)
                || command.Text.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Each status item command needs a unique positive ID and a nonempty label.");
            }
        }
        if (Title.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("A status item title cannot contain a null character.");
        }
        return new(Icon, Title, menu, version);
    }
}

/// <summary>The status items registered by this application.</summary>
public sealed class DesktopStatusItems
{
    private readonly Application _application;
    private readonly HashSet<DesktopStatusItem> _live = [];

    internal DesktopStatusItems(Application application) => _application = application;

    /// <summary>Registers a status item, or returns the desktop's refusal.</summary>
    /// <param name="options">The icon, tooltip and menu.</param>
    /// <param name="invoked">Receives a command ID on the UI thread, or zero for primary activation.</param>
    public async ValueTask<Result<DesktopStatusItem, PlatformException>> CreateAsync(
        DesktopStatusItemOptions options, Action<int> invoked)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(invoked);
        var snapshot = options.Snapshot(1);
        if (_application.RunningServices.StatusItems is not { } provider)
        {
            return new(new PlatformException("Desktop status items are unavailable."));
        }

        var item = new DesktopStatusItem(_application, invoked, snapshot);
        var created = await provider.CreateAsync(snapshot, item.PostInvocation);
        if (!created.IsSuccess) { return new(created.Error); }
        item.Attach(created.Value);
        _live.Add(item);
        return new(item);
    }

    internal void Forget(DesktopStatusItem item) => _live.Remove(item);

    internal void End()
    {
        var failures = default(CleanupFailures);
        foreach (var item in _live) { failures.Capture(item, static item => item.Retire()); }
        _live.Clear();
        failures.ThrowIfAny();
    }
}

/// <summary>An application-owned icon and menu in the desktop's status area.</summary>
public sealed class DesktopStatusItem : IDisposable
{
    private readonly Application _application;
    private Action<int>? _invoked;
    private StatusItemSnapshot? _snapshot;
    private IPlatformStatusItem? _native;

    internal DesktopStatusItem(Application application, Action<int> invoked, StatusItemSnapshot snapshot)
    {
        _application = application;
        _invoked = invoked;
        _snapshot = snapshot;
    }

    internal void Attach(IPlatformStatusItem native) => _native = native;

    /// <summary>Updates the icon, tooltip and menu on the registered item.</summary>
    public Result<PlatformException> Update(DesktopStatusItemOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _application.ThrowIfNotOwningThread();
        var previous = _snapshot ?? throw new ObjectDisposedException(nameof(DesktopStatusItem));
        var native = _native ?? throw new ObjectDisposedException(nameof(DesktopStatusItem));
        var next = options.Snapshot(checked(previous.Version + 1));
        var updated = native.Update(next);
        if (updated.IsSuccess) { _snapshot = next; }
        return updated;
    }

    /// <summary>Removes the icon and retires pending menu actions.</summary>
    public void Dispose()
    {
        _application.ThrowIfNotOwningThread();
        _application.StatusItems.Forget(this);
        Retire();
    }

    internal void Retire()
    {
        var native = _native;
        _native = null;
        _invoked = null;
        _snapshot = null;
        native?.Dispose();
    }

    internal void PostInvocation(long version, int id) =>
        _application.Posts.Post(new PostedWork(() => Invoke(version, id)));

    private void Invoke(long version, int id)
    {
        if (_native is null || _snapshot is not { } snapshot || snapshot.Version != version) { return; }
        if (id == 0 || snapshot.Menu.Any(item => item.Id == id && item.Enabled)) { _invoked?.Invoke(id); }
    }
}

internal sealed record StatusItemSnapshot(Icon Icon, string Title, DesktopStatusCommand[] Menu, long Version)
{
    internal Bitmap Render(int edge) => Icon.Render(edge);
}
