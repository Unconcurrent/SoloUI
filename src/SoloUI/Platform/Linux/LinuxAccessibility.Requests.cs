using System.Globalization;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private void Handle(DbusMessage request)
    {
        bool root = request.Path == RootPath;
        bool cache = request.Path == "/org/a11y/atspi/cache";
        var node = root || cache ? null : Find(request.Path);
        if (!root && !cache && node is null) { Error(request, "UnknownObject", "This accessible reference has retired."); return; }
        try
        {
            var description = node?.Describe() ?? RootDescription;
            if (!SupportsInterface(request.Interface, description, root, cache))
            { Error(request, "NotSupported", "This native interface is not advertised by the current description."); return; }
            _requestConsumer = _registered ? ConsumerFor(request.Sender) : null;
            if ((root || cache) && _requestConsumer is { } consumer) { consumer.Application = true; ReconcileObservation(); }
            if (node is not null) { Export(node); }
            var reader = request.Read();
            if (node is not null && TryAction(request, node, description, ref reader)) { return; }
            using var reply = request.CreateReply();
            if (reply is null) { return; }
            var writer = reply.Append();
            bool success = request.Interface switch
            {
                AtSpiWire.Properties => Properties(request, node, description, root, cache, ref writer),
                AtSpiWire.Accessible when !cache => Accessible(request.Member, node, description, ref reader, ref writer),
                AtSpiWire.Application when root => request.Member switch
                {
                    "GetLocale" => reader.TryUInt32(out _) && writer.String(CultureInfo.CurrentUICulture.Name),
                    "GetApplicationBusAddress" => writer.String(string.Empty),
                    _ => false,
                },
                AtSpiWire.Component when node is not null => Component(request.Member, node, ref reader, ref writer),
                AtSpiWire.Action when node is not null => ActionQuery(request.Member, description, ref reader, ref writer),
                AtSpiWire.Selection when node is not null => SelectionQuery(request.Member, node, ref reader, ref writer),
                AtSpiWire.Text when node is not null => TextQuery(request.Member, description, ref reader, ref writer),
                AtSpiWire.Cache when cache => request.Member == "GetItems" && CacheItems(ref writer),
                "org.freedesktop.DBus.Peer" => request.Member == "Ping",
                "org.freedesktop.DBus.Introspectable" => request.Member == "Introspect" &&
                    writer.String(AtSpiWire.Introspection(description, root, cache)),
                _ => false,
            };
            if (success) { _ = Send(reply); }
            else { Error(request, "NotSupported", "This accessible request is unsupported or its arguments are unavailable."); }
        }
        catch (ObjectDisposedException)
        {
            if (node is not null) { Retire(node); }
            Error(request, "UnknownObject", "The accessible element or indexed record has retired.");
        }
        catch (KeyNotFoundException) { Error(request, "UnknownObject", "The indexed record has retired."); }
        catch (NotSupportedException error) { Error(request, "NotSupported", error.Message); }
        catch (ArgumentOutOfRangeException error) { Error(request, "InvalidArgs", error.Message); }
        finally { _requestConsumer = null; }
    }

    private static bool SupportsInterface(string? contract, ControlDescription description, bool root, bool cache) =>
        contract is null || !contract.StartsWith("org.a11y.atspi.", StringComparison.Ordinal) ||
        (cache ? contract == AtSpiWire.Cache : AtSpiWire.Interfaces(description, root).Contains(contract));

    private static ControlDescription RootDescription => new()
    {
        Name = AppDomain.CurrentDomain.FriendlyName,
        Role = ControlRole.Group,
        State = ControlDescriptionState.Visible | ControlDescriptionState.Enabled,
    };

    private void Error(DbusMessage request, string kind, string detail)
    {
        using var error = request.CreateError("org.freedesktop.DBus.Error." + kind, detail);
        if (error is not null) { _ = Send(error); }
    }

    private bool Reference(ref DbusWriter writer, AtSpiNode? node)
    {
        if (node is null) { return AtSpiWire.Reference(ref writer, string.Empty, NullPath); }
        Export(node);
        return AtSpiWire.Reference(ref writer, BusName, node.Path);
    }

    private bool ParentReference(ref DbusWriter writer, AtSpiNode? node) => node is null
        ? AtSpiWire.Reference(ref writer, RegistryName, RegistryPath)
        : node.IsWindow ? AtSpiWire.Reference(ref writer, BusName, RootPath) : Reference(ref writer, node.Parent());

    private bool Accessible(string? method, AtSpiNode? node, ControlDescription description,
        ref DbusReader reader, ref DbusWriter writer) => method switch
        {
            "GetChildAtIndex" => reader.TryInt32(out int index) &&
            Reference(ref writer, node is null ? WindowAt(index) : node.Child(index)),
            "GetChildren" => Children(ref writer, node),
            "GetIndexInParent" => writer.Int32(node?.IndexInParent() ?? -1),
            "GetRole" => writer.UInt32(node is null ? 75 : AtSpiWire.Role(description).Id),
            "GetRoleName" or "GetLocalizedRoleName" => writer.String(node is null ? "application" : AtSpiWire.Role(description).Name),
            "GetState" => AtSpiWire.States(ref writer, AtSpiWire.State(description)),
            "GetInterfaces" => AtSpiWire.Strings(ref writer, AtSpiWire.Interfaces(description, node is null)),
            "GetRelationSet" => AtSpiWire.Empty(ref writer, "(ua(so))\0"u8),
            "GetAttributes" => Attributes(ref writer, node),
            "GetApplication" => AtSpiWire.Reference(ref writer, BusName, RootPath),
            _ => false,
        };

    private bool Children(ref DbusWriter writer, AtSpiNode? node)
    {
        int count = node?.ChildCount() ?? WindowCount;
        if (count > AtSpiWire.ChildrenLimit)
        { throw new NotSupportedException("Use ChildCount and indexed GetChildAtIndex for this large child source."); }
        if (!writer.Open('a', "(so)\0"u8, out var children)) { return false; }
        try
        {
            for (int i = 0; i < count; i++) { if (!Reference(ref children, node is null ? WindowAt(i) : node.Child(i))) { return false; } }
            return writer.Close(ref children);
        }
        finally { if (children.IsOpen) { writer.Abandon(ref children); } }
    }

    private static bool Attributes(ref DbusWriter writer, AtSpiNode? node)
    {
        if (!writer.Open('a', "{ss}\0"u8, out var entries)) { return false; }
        try
        {
            if (node?.Key is { } key)
            {
                if (!entries.Open('e', [], out var entry)) { return false; }
                try
                {
                    if (!entry.String("record-key") || !entry.String(key.ToString(CultureInfo.InvariantCulture)) ||
                        !entries.Close(ref entry)) { return false; }
                }
                finally { if (entry.IsOpen) { entries.Abandon(ref entry); } }
            }
            return writer.Close(ref entries);
        }
        finally { if (entries.IsOpen) { writer.Abandon(ref entries); } }
    }
}
