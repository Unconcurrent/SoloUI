namespace QuickJS.Aot.Binding;

public sealed record JsBindingMember(string Name, IReadOnlyList<string> Signatures);

public sealed record JsBindingType(
    string Name, IReadOnlyList<JsBindingMember> Members, Func<JsEngine, JsValue> Create, Type? ManagedType = null);

public sealed record JsBindingModule(
    string Name, string Declarations, IReadOnlyList<JsBindingType> Types);

/// <summary>Loads generated bindings on demand and lazily creates each exported type.</summary>
public sealed class JsBindingCatalog(JsEngine engine, IReadOnlyList<JsBindingModule> modules) : IDisposable
{
    private readonly Dictionary<string, JsValueManaged> _loaded = new(StringComparer.Ordinal);
    private bool _disposed;
    private bool _attached;

    public const string InspectionDeclarations = """
        export interface BindingMember {
          readonly name: string;
          readonly signatures: readonly string[];
        }
        export function namespaces(): readonly string[];
        export function types(namespace: string): readonly string[];
        export function members(namespace: string, name: string): readonly BindingMember[];
        """;

    public JsValue Require(string name)
    {
        VerifyAccess();
        if (!_attached)
        {
            engine.BindingResolver = ResolveManaged;
            _attached = true;
        }
        if (_loaded.TryGetValue(name, out var loaded)) return engine.From(loaded);

        using (engine.OpenScope())
        {
            var value = name == "dotnet" ? CreateInspectionModule() : CreateModule(FindModule(name));
            loaded = engine.Manage(value);
            _loaded.Add(name, loaded);
        }
        return engine.From(loaded);
    }

    private HostClass? ResolveManaged(Type requested)
    {
        foreach (var module in modules)
        {
            var type = module.Types.FirstOrDefault(type => type.ManagedType == requested);
            if (type is null) continue;
            using var scope = engine.OpenScope();
            _ = engine.GetProperty(Require(module.Name), type.Name);
            return engine.ClassFor(requested);
        }
        return null;
    }

    private JsBindingModule FindModule(string name) => modules.FirstOrDefault(module => module.Name == name)
        ?? throw new JsTypeError($"Unknown binding module '{name}'.");

    private JsValue CreateModule(JsBindingModule module)
    {
        var exports = engine.NewObject();
        foreach (var type in module.Types)
        {
            var load = engine.NewFunction($"get {type.Name}", _ =>
            {
                VerifyAccess();
                var value = type.Create(engine);
                engine.DefineConstant(exports, type.Name, value);
                return value;
            });
            engine.DefineAccessor(exports, type.Name, load, null);
            engine.Release(load);
        }
        return exports;
    }

    private JsValue CreateInspectionModule()
    {
        var inspection = engine.NewObject();
        AddFunction(inspection, "namespaces", _ => engine.FromArray(modules, module => engine.From(module.Name)), 0);
        AddFunction(inspection, "types", call =>
            engine.FromArray(FindModule(ReadArgument(call, 0)).Types, type => engine.From(type.Name)), 1);
        AddFunction(inspection, "members", call =>
        {
            var module = FindModule(ReadArgument(call, 0));
            var name = ReadArgument(call, 1);
            var type = module.Types.FirstOrDefault(type => type.Name == name)
                ?? throw new JsTypeError($"Unknown binding type '{name}' in '{module.Name}'.");
            return engine.FromArray(type.Members, CreateMemberDescription);
        }, 2);
        return inspection;
    }

    private JsValue CreateMemberDescription(JsBindingMember member)
    {
        var result = engine.NewObject();
        engine.SetProperty(result, "name", member.Name);
        engine.SetProperty(result, "signatures", engine.FromArray(member.Signatures, engine.From));
        return result;
    }

    private void AddFunction(JsValue target, string name, JsFunction callback, int length)
    {
        var function = engine.NewFunction(name, callback, length);
        engine.DefineConstant(target, name, function);
        engine.Release(function);
    }

    private static string ReadArgument(JsCall call, int index) =>
        call.Engine.IsString(call.Arg(index)) ? call.Engine.ToString(call.Arg(index))
            : throw new JsTypeError($"Expected a string argument at index {index}.");

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed || engine.IsDisposed, this);
        if (Environment.CurrentManagedThreadId != engine.OwnerThread)
            throw new InvalidOperationException("The binding catalog belongs to the QuickJS engine thread.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (!engine.IsDisposed) VerifyAccess();
        _disposed = true;
        if (_attached) engine.BindingResolver = null;
        foreach (var module in _loaded.Values) module.Dispose();
        _loaded.Clear();
    }
}
