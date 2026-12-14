using QuickJS.Aot;
using QuickJS.Aot.Binding;
using QuickJS.Aot.Generated;
using SoloUI;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;
using SoloUI.Terminal;

[assembly: JsExport(typeof(File))]
[assembly: JsExport(typeof(Path))]
[assembly: JsExport(typeof(Directory))]
[assembly: JsExport(typeof(System.Math))]
[assembly: JsExport(typeof(System.Convert), Members = ["FromBase64String", "ToBase64String", "ToHexString", "FromHexString"])]
[assembly: JsExport(typeof(System.Uri), Members = ["constructor", "AbsoluteUri", "AbsolutePath", "Scheme", "Host", "Port", "ToString"])]
[assembly: JsExport(typeof(System.Text.StringBuilder), Members = ["constructor", "Append", "AppendLine", "Clear", "Length", "ToString"])]
[assembly: JsExport(typeof(System.Text.RegularExpressions.Regex), Members = ["constructor", "IsMatch", "Replace", "Split", "Escape"])]
[assembly: JsExport(typeof(MemoryStream), Members = ["constructor", "Length", "Position", "ReadByte", "WriteByte", "WriteAsync", "ToArray",
    "Seek", "Dispose", "DisposeAsync"])]
[assembly: JsExport(typeof(FileStream), Members = ["Length", "Position", "Name", "ReadByte", "WriteByte", "WriteAsync",
    "FlushAsync", "Seek", "Close", "Dispose", "DisposeAsync"])]
[assembly: JsExportViewCatalog(typeof(Control), Exclude = [typeof(Window), typeof(Popup), typeof(ContextMenu),
    typeof(TitleBar), typeof(TerminalControl)])]
[assembly: JsExportView(typeof(ComboBox), Events = ["SelectionChanged:SelectedIndex,SelectedItem"])]
[assembly: JsExportView(typeof(CheckBox), Events = ["CheckedChanged:IsChecked"])]
[assembly: JsExportView(typeof(MenuItem), ChildProperties = [nameof(MenuItem.Submenu)])]
[assembly: JsExportView(typeof(TabView), ChildCollection = nameof(TabView.Pages))]
[assembly: JsExportView(typeof(SplitView), ChildProperties = [nameof(SplitView.First), nameof(SplitView.Second)])]
[assembly: JsExportView(typeof(ListView), Events = ["SelectionChanged:FocusedIndex,SelectedCount"])]
[assembly: JsExportView(typeof(PopupButton), ChildProperties = [nameof(PopupButton.Popup)])]
[assembly: JsExportView(typeof(Popup), ChildCollection = nameof(Popup.Controls),
    Properties = [nameof(Popup.IsOpen), nameof(Popup.GrabsInput), nameof(Popup.Adjustments), nameof(Popup.Padding), nameof(Popup.Size)],
    Events = [nameof(Popup.Opened), nameof(Popup.Closed)])]
[assembly: JsExportView(typeof(Window), ChildCollection = nameof(Window.Controls),
    Properties = [nameof(Window.Title), nameof(Window.Size), nameof(Window.MinimumSize), nameof(Window.MaximumSize),
        nameof(Window.Padding), nameof(Window.State), nameof(Window.IsActive)],
    Events = [nameof(Window.Closing), "StateChanged:State", "ActivationChanged:IsActive"])]
[assembly: JsExportView(typeof(TerminalSlot), Properties = [nameof(TerminalSlot.SessionId), nameof(TerminalSlot.MinimumSize),
    nameof(TerminalSlot.Size), nameof(TerminalSlot.IsAttached)])]

namespace SoloUI.Terminal.Extensions;

internal static class ExtensionBindings
{
    internal static IReadOnlyDictionary<string, JsViewType> Views { get; } =
        JsViews.Types.ToDictionary(type => type.Module + "." + type.Name, StringComparer.Ordinal);

    internal static IReadOnlyList<JsBindingModule> Modules { get; } = JsBindings.Modules.Concat(
        JsViews.Types.GroupBy(type => type.Module).Select(group => new JsBindingModule(group.Key,
            "import type { Control, MaybePromise, Result, ControlSubscription } from \"soloterm\";\n" +
            string.Join("\n", group.SelectMany(type => type.Aliases).Distinct(StringComparer.Ordinal)
                .Concat(group.Select(type => type.Declaration))),
            group.Select(type => type.Binding).ToArray()))).ToArray();

    internal static void AddDeclarations(Dictionary<string, string> declarations)
    {
        foreach (var module in Modules)
            declarations.Add($"__host/dotnet/{NamespaceName(module)}.d.ts", AsAmbient(module.Name, module.Declarations));
        declarations.Add("__host/dotnet/index.d.ts", AsAmbient("dotnet", JsBindingCatalog.InspectionDeclarations));
    }

    internal static string AuthoringDirectory
    {
        get
        {
            if (OperatingSystem.IsMacOS())
            {
                var resource = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "extensions"));
                if (Directory.Exists(resource)) return resource;
            }
            return Path.Combine(AppContext.BaseDirectory, "extensions");
        }
    }

    internal static void WriteDeclarations(string path)
    {
        string dotnet = Path.Combine(path, "dotnet");
        Directory.CreateDirectory(dotnet);
        File.WriteAllText(Path.Combine(path, "soloterm.d.ts"), ExtensionRuntime.ReadResource("soloterm.d.ts"));
        File.WriteAllText(Path.Combine(path, "script.d.ts"), ExtensionRuntime.ReadResource("script.d.ts"));
        File.WriteAllText(Path.Combine(dotnet, "index.d.ts"), JsBindingCatalog.InspectionDeclarations);
        foreach (var module in Modules)
            File.WriteAllText(Path.Combine(dotnet, $"{NamespaceName(module)}.d.ts"), module.Declarations);
    }

    private static string NamespaceName(JsBindingModule module) => module.Name["dotnet:".Length..];

    private static string AsAmbient(string name, string declarations) => $"declare module \"{name}\" {{\n{declarations}\n}}";
}
