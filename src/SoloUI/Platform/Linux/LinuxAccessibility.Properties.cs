using System.Globalization;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private static readonly string[] _accessibleProperties =
        ["Name", "Description", "Parent", "ChildCount", "Locale", "AccessibleId", "HelpText"];
    private static readonly string[] _applicationProperties = ["ToolkitName", "Version", "ToolkitVersion", "AtspiVersion", "Id"];
    private static readonly string[] _valueProperties = ["MinimumValue", "MaximumValue", "MinimumIncrement", "CurrentValue", "Text"];

    private bool Properties(DbusMessage request, AtSpiNode? node, ControlDescription description, bool root, bool cache,
        ref DbusWriter writer)
    {
        var reader = request.Read();
        if (!reader.TryString(out string contract)) { return false; }
        if (cache ? contract != AtSpiWire.Cache : !AtSpiWire.Interfaces(description, root).Contains(contract)) { return false; }
        if (request.Member == "Set")
        {
            if (!root || contract != AtSpiWire.Application || !reader.TryString(out string name) || name != "Id" ||
                !reader.TryContainer(out var value) || !value.TryInt32(out int id)) { return false; }
            ApplicationId = id;
            if (!_registered && request.Sender is { } sender) { RegistryName = sender; }
            return true;
        }
        if (request.Member == "Get")
        {
            return reader.TryString(out string property) &&
                Property(ref writer, node, description, contract, property, root, cache);
        }
        if (request.Member != "GetAll") { return false; }
        string[] properties = contract switch
        {
            AtSpiWire.Accessible when !cache => _accessibleProperties,
            AtSpiWire.Application when root => _applicationProperties,
            AtSpiWire.Action when node is not null => ["NActions"],
            AtSpiWire.Selection when description.Records is not null => ["NSelectedChildren"],
            AtSpiWire.Value when description.Range is not null => _valueProperties,
            AtSpiWire.Text when description.Value is not null || description.Role == ControlRole.Text => ["CharacterCount"],
            _ => ["version"],
        };
        if (!writer.Open('a', "{sv}\0"u8, out var array)) { return false; }
        try
        {
            foreach (string name in properties)
            {
                if (!array.Open('e', [], out var entry)) { return false; }
                try
                {
                    if (!entry.String(name) || !Property(ref entry, node, description, contract, name, root, cache) ||
                        !array.Close(ref entry)) { return false; }
                }
                finally { if (entry.IsOpen) { array.Abandon(ref entry); } }
            }
            return writer.Close(ref array);
        }
        finally { if (array.IsOpen) { writer.Abandon(ref array); } }
    }

    private bool Property(ref DbusWriter writer, AtSpiNode? node, ControlDescription description, string contract,
        string name, bool root, bool cache)
    {
        ReadOnlySpan<byte> type = (contract, name) switch
        {
            (_, "version" or "InterfaceVersion") => "u\0"u8,
            (AtSpiWire.Accessible, "Parent") => "(so)\0"u8,
            (AtSpiWire.Accessible, "ChildCount") or (AtSpiWire.Application, "Id") or
                (AtSpiWire.Action, "NActions") or (AtSpiWire.Selection, "NSelectedChildren") or
                (AtSpiWire.Text, "CharacterCount") => "i\0"u8,
            (AtSpiWire.Value, not "Text") => "d\0"u8,
            _ => "s\0"u8,
        };
        if (!writer.Open('v', type, out var value)) { return false; }
        try
        {
            bool written = name == "version" ? value.UInt32(1) : contract switch
            {
                AtSpiWire.Accessible when !cache => name switch
                {
                    "Name" => value.String(AtSpiWire.Clean(description.Name)),
                    "Description" or "HelpText" => value.String(string.Empty),
                    "Locale" => value.String(CultureInfo.CurrentUICulture.Name),
                    "AccessibleId" => value.String(node?.Key?.ToString(CultureInfo.InvariantCulture) ?? node?.Control.Name ?? ""),
                    "ChildCount" => value.Int32(node?.ChildCount() ?? WindowCount),
                    "Parent" => ParentReference(ref value, node),
                    "version" => value.UInt32(1),
                    _ => false,
                },
                AtSpiWire.Application when root => name switch
                {
                    "ToolkitName" => value.String("SoloUI"),
                    "AtspiVersion" => value.String("2.1"),
                    "Version" or "ToolkitVersion" => value.String("1.0"),
                    "Id" => value.Int32(ApplicationId),
                    "InterfaceVersion" => value.UInt32(1),
                    _ => false,
                },
                AtSpiWire.Action when name == "NActions" => value.Int32(AtSpiWire.ActionCount(description.Actions)),
                AtSpiWire.Selection when name == "NSelectedChildren" && description.Records is { } records =>
                    value.Int32(records.SelectedCount),
                AtSpiWire.Value when description.Range is { } range => name switch
                {
                    "MinimumValue" => value.Double(range.Minimum),
                    "MaximumValue" => value.Double(range.Maximum),
                    "MinimumIncrement" => value.Double(range.SmallChange),
                    "CurrentValue" => value.Double(range.Value),
                    "Text" => value.String(AtSpiWire.Clean(description.Value ?? "")),
                    _ => false,
                },
                AtSpiWire.Text when name == "CharacterCount" => value.Int32(AtSpiText.Length(AtSpiText.Content(description))),
                _ => name == "version" && value.UInt32(1),
            };
            return written && writer.Close(ref value);
        }
        finally { if (value.IsOpen) { writer.Abandon(ref value); } }
    }
}
