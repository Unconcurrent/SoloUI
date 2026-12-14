using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed partial class LinuxStatusItem
{
    private static readonly (string Name, string Type)[] _itemProperties =
    [
        ("Category", "s"), ("Id", "s"), ("Title", "s"), ("Status", "s"), ("WindowId", "u"),
        ("IconName", "s"), ("IconPixmap", "a(iiay)"), ("OverlayIconName", "s"), ("OverlayIconPixmap", "a(iiay)"),
        ("AttentionIconName", "s"), ("AttentionIconPixmap", "a(iiay)"), ("AttentionMovieName", "s"),
        ("ToolTip", "(sa(iiay)ss)"), ("ItemIsMenu", "b"), ("Menu", "o"),
        ("IconThemePath", "s"),
    ];

    private static readonly (string Name, string Type)[] _menuProperties =
        [("Version", "u"), ("TextDirection", "s"), ("Status", "s"), ("IconThemePath", "as")];

    private void MethodCall(DbusMessage request)
    {
        bool menu = request.Path == _menuPath;
        if (!menu && request.Path != _path) { return; }
        var reader = request.Read();
        using var reply = request.CreateReply();
        if (reply is null) { return; }
        var writer = reply.Append();
        var contract = request.Interface;
        var member = request.Member;

        bool handled = contract switch
        {
            _properties => PropertyRequest(menu, member, ref reader, ref writer),
            _menuInterface when menu => MenuRequest(member, ref reader, ref writer),
            _kde or _freedesktop when !menu => MenuItemRequest(member, ref reader),
            "org.freedesktop.DBus.Peer" when member == "Ping" => true,
            _ => false,
        };
        if (handled) { _ = _bus.Send(reply); }
        else
        {
            using var failure = request.CreateMethodError();
            if (failure is not null) { _ = _bus.Send(failure); }
        }
    }

    private bool MenuItemRequest(string? member, ref DbusReader reader)
    {
        if (member is not ("Activate" or "SecondaryActivate" or "ContextMenu")
            || !reader.TryInt32(out _) || !reader.TryInt32(out _)) { return false; }
        if (_watcherOwner is not null && member is ("Activate" or "SecondaryActivate")) { _invoke(_snapshot.Version, 0); }
        // The status host owns the native context menu presented from the Menu property.
        return true;
    }

    private bool PropertyRequest(bool menu, string? member, ref DbusReader reader, ref DbusWriter writer)
    {
        if (!reader.TryString(out string contract)
            || (menu ? contract != _menuInterface : contract is not (_kde or _freedesktop))) { return false; }
        var candidates = menu ? _menuProperties : _itemProperties;
        if (member == "GetAll")
        {
            return Container(ref writer, 'a', "{sv}\0"u8, (ref DbusWriter values) =>
            {
                foreach (var (name, type) in candidates)
                {
                    if (!NamedProperty(ref values, name, type, (ref DbusWriter value) => Property(menu, name, ref value)))
                    {
                        return false;
                    }
                }
                return true;
            });
        }
        if (member != "Get" || !reader.TryString(out string property)) { return false; }
        foreach (var (name, type) in candidates)
        {
            if (name == property)
            {
                return Container(ref writer, 'v', Encode(type), (ref DbusWriter value) => Property(menu, name, ref value));
            }
        }
        return false;
    }

    private bool Property(bool menu, string name, ref DbusWriter writer)
    {
        if (menu)
        {
            return name switch
            {
                "Version" => writer.UInt32(3),
                "TextDirection" => writer.String("ltr"),
                "Status" => writer.String("normal"),
                "IconThemePath" => Empty(ref writer, "s\0"u8),
                _ => false,
            };
        }
        return name switch
        {
            "Category" => writer.String("ApplicationStatus"),
            "Id" => writer.String(AppDomain.CurrentDomain.FriendlyName),
            "Title" => writer.String(_snapshot.Title),
            "Status" => writer.String("Active"),
            "WindowId" => writer.UInt32(0),
            "ItemIsMenu" => writer.Boolean(false),
            "Menu" => writer.ObjectPath(_menuPath),
            "IconPixmap" => WriteIcon(ref writer),
            "ToolTip" => Container(ref writer, 'r', [], (ref DbusWriter tip) =>
                tip.String(string.Empty) && Empty(ref tip, "(iiay)\0"u8) && tip.String(_snapshot.Title) && tip.String(string.Empty)),
            "OverlayIconPixmap" or "AttentionIconPixmap" => Empty(ref writer, "(iiay)\0"u8),
            _ => writer.String(string.Empty),
        };
    }

    private bool WriteIcon(ref DbusWriter writer) => Container(ref writer, 'a', "(iiay)\0"u8, (ref DbusWriter icons) =>
        Container(ref icons, 'r', [], (ref DbusWriter icon) => icon.Int32(32) && icon.Int32(32) && icon.Bytes(_argb)));

    private bool MenuRequest(string? member, ref DbusReader reader, ref DbusWriter writer)
    {
        switch (member)
        {
            case "GetLayout":
                return LayoutRequest(ref reader, ref writer);
            case "GetGroupProperties":
                if (!reader.TryContainer(out var ids) || !reader.TryContainer(out _)) { return false; }
                return GroupProperties(ref writer, ids);
            case "GetProperty":
                if (!reader.TryInt32(out int id) || !reader.TryString(out string name) || FindMenuCommand(id) is not { } item)
                {
                    return false;
                }
                return MenuProperty(ref writer, item.Command, name);
            case "AboutToShow":
                return reader.TryInt32(out _) && writer.Boolean(false);
            case "AboutToShowGroup":
                return reader.TryContainer(out _) && Empty(ref writer, "i\0"u8) && Empty(ref writer, "i\0"u8);
            case "Event":
                return MenuEvent(ref reader);
            case "EventGroup":
                if (!reader.TryContainer(out var events)) { return false; }
                while (events.TryContainer(out var occurrence)) { _ = MenuEvent(ref occurrence); }
                return Empty(ref writer, "i\0"u8);
            default:
                return false;
        }
    }

    private bool LayoutRequest(ref DbusReader reader, ref DbusWriter writer)
    {
        if (!reader.TryInt32(out int parent) || !reader.TryInt32(out int depth) || !reader.TryContainer(out _)) { return false; }
        if (parent == 0) { return writer.UInt32(_revision) && Layout(ref writer, parent, null, depth != 0); }
        return FindMenuCommand(parent) is { } command
            && writer.UInt32(_revision) && Layout(ref writer, parent, command.Command, false);
    }

    private bool MenuEvent(ref DbusReader reader)
    {
        if (!reader.TryInt32(out int id) || !reader.TryString(out string action)
            || !reader.TryContainer(out _) || !reader.TryUInt32(out _)) { return false; }
        if (_watcherOwner is not null && action == "clicked" && FindMenuCommand(id) is { Command.Enabled: true } item)
        {
            _invoke(_snapshot.Version, item.Command.Id);
        }
        return true;
    }

    private MenuCommand? FindMenuCommand(int id)
    {
        foreach (var command in _menu.Commands)
        {
            if (command.NativeId == id) { return command; }
        }
        return null;
    }

    private bool GroupProperties(ref DbusWriter writer, DbusReader ids) =>
        Container(ref writer, 'a', "(ia{sv})\0"u8, (ref DbusWriter group) =>
        {
            if (ids.Type == 0)
            {
                foreach (var command in _menu.Commands)
                {
                    if (!WriteGroupItem(ref group, command)) { return false; }
                }
                return true;
            }
            while (ids.TryInt32(out int id))
            {
                if (FindMenuCommand(id) is { } command && !WriteGroupItem(ref group, command)) { return false; }
            }
            return true;
        });

    private static bool WriteGroupItem(ref DbusWriter writer, MenuCommand item) =>
        Container(ref writer, 'r', [], (ref DbusWriter node) => node.Int32(item.NativeId) && MenuProperties(ref node, item.Command));

    private bool Layout(ref DbusWriter writer, int id, DesktopStatusCommand? command, bool children) =>
        Container(ref writer, 'r', [], (ref DbusWriter node) => node.Int32(id) && MenuProperties(ref node, command)
            && (!children ? Empty(ref node, "v\0"u8)
                : Container(ref node, 'a', "v\0"u8, (ref DbusWriter list) =>
                {
                    foreach (var item in _menu.Commands)
                    {
                        if (!Container(ref list, 'v', "(ia{sv}av)\0"u8,
                            (ref DbusWriter value) => Layout(ref value, item.NativeId, item.Command, false))) { return false; }
                    }
                    return true;
                })));

    private static bool MenuProperties(ref DbusWriter writer, DesktopStatusCommand? command) =>
        Container(ref writer, 'a', "{sv}\0"u8, (ref DbusWriter values) => command is { } item
            ? NamedProperty(ref values, "label", "s", (ref DbusWriter label) => label.String(item.Text))
                && NamedProperty(ref values, "enabled", "b", (ref DbusWriter enabled) => enabled.Boolean(item.Enabled))
            : NamedProperty(ref values, "children-display", "s", static (ref DbusWriter display) => display.String("submenu")));

    private static bool MenuProperty(ref DbusWriter writer, DesktopStatusCommand item, string name) => name switch
    {
        "label" => Container(ref writer, 'v', "s\0"u8, (ref DbusWriter label) => label.String(item.Text)),
        "enabled" => Container(ref writer, 'v', "b\0"u8, (ref DbusWriter enabled) => enabled.Boolean(item.Enabled)),
        _ => false,
    };

    private static bool NamedProperty(ref DbusWriter parent, string name, string signature, Write write) =>
        Container(ref parent, 'e', [], (ref DbusWriter entry) =>
            entry.String(name) && Container(ref entry, 'v', Encode(signature), write));

    private static bool Empty(ref DbusWriter parent, ReadOnlySpan<byte> signature) =>
        Container(ref parent, 'a', signature, static (ref DbusWriter _) => true);

    private static bool Container(ref DbusWriter parent, int type, ReadOnlySpan<byte> signature, Write write)
    {
        if (!parent.Open(type, signature, out var child)) { return false; }
        try { return write(ref child) && parent.Close(ref child); }
        finally { if (child.IsOpen) { parent.Abandon(ref child); } }
    }
}
