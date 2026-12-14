using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("QuickJS.Aot.Tests")]

namespace QuickJS.Aot;

/// <summary>
/// Exports a type to JavaScript through the source generator. On a class/struct/enum in your own
/// code: <c>[JsExport]</c>. For any other type, including BCL types and closed generics, at assembly
/// level: <c>[assembly: JsExport(typeof(System.IO.File))]</c>, <c>[assembly: JsExport(typeof(Progress&lt;int&gt;), Name = "ProgressOfInt")]</c>.
/// The generated code registers every public constructor, method, property and field it can bind,
/// statically, with no reflection at runtime.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface, AllowMultiple = true)]
public sealed class JsExportAttribute : Attribute
{
    public JsExportAttribute()
    {
    }

    public JsExportAttribute(Type type)
    {
        Type = type;
    }

    public Type? Type { get; }

    /// <summary>JS name of the class; defaults to the .NET name (generic arity suffixes are replaced by <c>Of&lt;Arg&gt;</c>).</summary>
    public string? Name { get; set; }

    /// <summary>Also define the class on the global object under this name.</summary>
    public string? GlobalName { get; set; }

    /// <summary>Optional member names to project. Include constructor to expose creation.</summary>
    public string[] Members { get; set; } = [];
}

/// <summary>Projects a native instance factory, selected properties and local events into a host-owned view.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class JsExportViewAttribute(Type type) : Attribute
{
    public Type Type { get; } = type;
    public string[] Properties { get; set; } = [];
    public string[] Events { get; set; } = [];
    public string? ChildCollection { get; set; }
    public string? ChildProperty { get; set; }
    public string[] ChildProperties { get; set; } = [];
}

/// <summary>Discovers public embeddable control types and projects the signatures supported by the view host.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class JsExportViewCatalogAttribute(Type root) : Attribute
{
    public Type Root { get; } = root;
    public Type[] Exclude { get; set; } = [];
}

/// <summary>Exports every public, non-generic type of a namespace found in the referenced assemblies: <c>[assembly: JsExportNamespace("System.IO")]</c>.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class JsExportNamespaceAttribute : Attribute
{
    public JsExportNamespaceAttribute(string ns)
    {
        Namespace = ns;
    }

    public string Namespace { get; }

    /// <summary>Restrict to types declared in this assembly (simple name), for example "System.Runtime".</summary>
    public string? Assembly { get; set; }

    /// <summary>Type names (simple or full) to leave out.</summary>
    public string[]? Exclude { get; set; }

    /// <summary>Include nested namespaces too.</summary>
    public bool Recursive { get; set; }
}

/// <summary>Leaves a member or type out of the generated bindings.</summary>
[AttributeUsage(AttributeTargets.All)]
public sealed class JsIgnoreAttribute : Attribute;

/// <summary>Names the generated registrar: <c>[assembly: JsExportOptions(Namespace = "MyApp", ClassName = "JsBindings")]</c> yields <c>MyApp.JsBindings.RegisterAll(engine)</c>.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class JsExportOptionsAttribute : Attribute
{
    public string? Namespace { get; set; }
    public string? ClassName { get; set; }
}
