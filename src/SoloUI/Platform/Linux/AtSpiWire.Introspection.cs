using System.Text;

namespace SoloUI.Platform.Linux;

internal static partial class AtSpiWire
{
    internal static string Introspection(ControlDescription description, bool application, bool cache)
    {
        var xml = new StringBuilder("<node>");
        var interfaces = cache ? [Cache] : Interfaces(description, application);
        foreach (string contract in interfaces)
        {
            xml.Append("<interface name=\"").Append(contract).Append("\">");
            if (_contracts.TryGetValue(contract, out string? contents)) { xml.Append(contents); }
            xml.Append("<property name=\"version\" type=\"u\" access=\"read\"/></interface>");
        }
        xml.Append("""
            <interface name="org.freedesktop.DBus.Properties">
              <method name="Get"><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="v" direction="out"/></method>
              <method name="GetAll"><arg type="s" direction="in"/><arg type="a{sv}" direction="out"/></method>
              <method name="Set"><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="v" direction="in"/></method>
            </interface>
            <interface name="org.freedesktop.DBus.Introspectable">
              <method name="Introspect"><arg type="s" direction="out"/></method>
            </interface>
            <interface name="org.freedesktop.DBus.Peer"><method name="Ping"/></interface>
            </node>
            """);
        return xml.ToString();
    }

    private static readonly Dictionary<string, string> _contracts = new(StringComparer.Ordinal)
    {
        [Accessible] = """
            <property name="Name" type="s" access="read"/>
            <property name="Description" type="s" access="read"/>
            <property name="Parent" type="(so)" access="read"/>
            <property name="ChildCount" type="i" access="read"/>
            <property name="Locale" type="s" access="read"/>
            <property name="AccessibleId" type="s" access="read"/>
            <property name="HelpText" type="s" access="read"/>
            <method name="GetChildAtIndex"><arg type="i" direction="in"/><arg type="(so)" direction="out"/></method>
            <method name="GetChildren"><arg type="a(so)" direction="out"/></method>
            <method name="GetIndexInParent"><arg type="i" direction="out"/></method>
            <method name="GetRole"><arg type="u" direction="out"/></method>
            <method name="GetRoleName"><arg type="s" direction="out"/></method>
            <method name="GetLocalizedRoleName"><arg type="s" direction="out"/></method>
            <method name="GetState"><arg type="au" direction="out"/></method>
            <method name="GetAttributes"><arg type="a{ss}" direction="out"/></method>
            <method name="GetRelationSet"><arg type="a(ua(so))" direction="out"/></method>
            <method name="GetApplication"><arg type="(so)" direction="out"/></method>
            <method name="GetInterfaces"><arg type="as" direction="out"/></method>
            """,
        [Application] = """
            <property name="ToolkitName" type="s" access="read"/>
            <property name="Version" type="s" access="read"/>
            <property name="ToolkitVersion" type="s" access="read"/>
            <property name="AtspiVersion" type="s" access="read"/>
            <property name="Id" type="i" access="readwrite"/>
            <method name="GetLocale"><arg type="u" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetApplicationBusAddress"><arg type="s" direction="out"/></method>
            """,
        [Component] = """
            <method name="Contains"><arg type="i" direction="in"/><arg type="i" direction="in"/>
              <arg type="u" direction="in"/><arg type="b" direction="out"/></method>
            <method name="GetExtents"><arg type="u" direction="in"/><arg type="(iiii)" direction="out"/></method>
            <method name="GetPosition"><arg type="u" direction="in"/><arg type="i" direction="out"/><arg type="i" direction="out"/></method>
            <method name="GetSize"><arg type="i" direction="out"/><arg type="i" direction="out"/></method>
            <method name="GrabFocus"><arg type="b" direction="out"/></method>
            <method name="GetLayer"><arg type="u" direction="out"/></method>
            <method name="ScrollTo"><arg type="u" direction="in"/><arg type="b" direction="out"/></method>
            """,
        [Action] = """
            <property name="NActions" type="i" access="read"/>
            <method name="GetName"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetLocalizedName"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetDescription"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetKeyBinding"><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetActions"><arg type="a(sss)" direction="out"/></method>
            <method name="DoAction"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
            """,
        [Selection] = """
            <property name="NSelectedChildren" type="i" access="read"/>
            <method name="GetSelectedChild"><arg type="i" direction="in"/><arg type="(so)" direction="out"/></method>
            <method name="SelectChild"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
            <method name="IsChildSelected"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
            <method name="DeselectChild"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
            <method name="DeselectSelectedChild"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
            """,
        [Text] = """
            <property name="CharacterCount" type="i" access="read"/>
            <method name="GetText"><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="s" direction="out"/></method>
            <method name="GetCharacterAtOffset"><arg type="i" direction="in"/><arg type="i" direction="out"/></method>
            """,
        [EditableText] = """
            <method name="SetTextContents"><arg type="s" direction="in"/><arg type="b" direction="out"/></method>
            """,
        [Value] = """
            <property name="MinimumValue" type="d" access="read"/>
            <property name="MaximumValue" type="d" access="read"/>
            <property name="MinimumIncrement" type="d" access="read"/>
            <property name="CurrentValue" type="d" access="readwrite"/>
            <property name="Text" type="s" access="read"/>
            """,
        [Cache] = """
            <method name="GetItems"><arg type="a((so)(so)(so)iiassusau)" direction="out"/></method>
            <signal name="RemoveAccessible"><arg type="(so)"/></signal>
            """,
    };
}
