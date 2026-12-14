using System.Buffers;
using System.Text;
using System.Text.Json;
using QuickJS.Aot.Binding;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionView(ExtensionRuntime runtime, Dispatcher dispatcher, string? standaloneView = null)
    : IAsyncDisposable
{
    private sealed record Mounted(int Id, Control Control, JsViewType Type)
    {
        internal List<Mounted> Children { get; set; } = [];
        internal Dictionary<string, Action> Unsubscribe { get; } = new(StringComparer.Ordinal);
    }

    private readonly string _view = standaloneView ?? Guid.NewGuid().ToString("N");
    private (Control Content, ControlCollection Body)? _surface;
    private readonly Dictionary<int, Mounted> _controls = [];
    private Mounted? _root;
    private bool _opened;
    private bool _active;
    private bool _mounted;
    private bool _disposed;
    private readonly ExtensionContribution? _contribution;
    private readonly string? _directory;
    private readonly Guid _windowId;
    private readonly bool _inTab;
    private readonly Guid? _tabId;

    internal ExtensionView(LoadedExtension extension, ExtensionContribution contribution, string? directory,
        Guid windowId, Dispatcher dispatcher, Guid? tabId = null) : this(extension.Runtime, dispatcher)
    {
        Extension = extension;
        _contribution = contribution;
        _directory = directory;
        _windowId = windowId;
        _inTab = tabId is not null;
        _tabId = tabId;
    }

    internal LoadedExtension? Extension { get; }
    internal ExtensionContribution? Contribution => _contribution;
    internal bool IsOwnedWindow => standaloneView is not null;

    internal TabPage Page => _page ??= new() { Text = _contribution!.Title, Content = Content };
    private TabPage? _page;
    internal Control Content => ViewSurface.Content;
    private (Control Content, ControlCollection Body) ViewSurface => _surface ??= CreateSurface();

    private (Control, ControlCollection) CreateSurface()
    {
        if (_inTab)
        {
            var panel = new Panel();
            return (panel, panel.Controls);
        }

        var body = new StackPanel { Padding = new(12), Spacing = 8 };
        return (new ScrollView { Content = body }, body.Controls);
    }

    internal async ValueTask OpenAsync()
    {
        if (_opened || _disposed || !runtime.IsLive || _contribution is null) return;
        _opened = true;
        runtime.AddControlView(_view, this);
        ViewSurface.Body.Add(new Label { Text = "Opening extension…" });
        try
        {
            string origin = _directory is null ? "null" :
                $"{{\"state\":{{\"directory\":{{\"path\":\"{JsonEncodedText.Encode(_directory)}\"}}}}}}";
            string surface = _inTab ? "tab" : "settings";
            string tab = _tabId is Guid id ? $"\"{id}\"" : "null";
            string json = $"{{\"windowId\":\"{_windowId}\",\"tabId\":{tab},\"originPane\":{origin},\"surface\":\"{surface}\"}}";
            string response = await runtime.CallAsync("__extensionView", _view, _contribution.Id, json);
            if (!IsLive) return;
            using var tree = JsonDocument.Parse(response);
            var body = ViewSurface.Body;
            body[0].Dispose();
            _root = CreateControl(tree.RootElement);
            if (_root.Control is Popup) throw new InvalidDataException("Give a Popup to a PopupButton or return an ordinary control.");
            if (_inTab) _root.Control.Dock = Edges.Fill;
            body.Add(_root.Control);
            _mounted = true;
            UpdateResources();
            if (_inTab) NotifyActivity();
        }
        catch (Exception error) when (ExtensionRuntime.IsLoadError(error) || error is OperationCanceledException)
        {
            ReleaseControls();
            ShowError(error);
            await CloseScriptViewAsync();
        }
    }

    internal string OpenWindow(string descriptor)
    {
        using var tree = JsonDocument.Parse(descriptor);
        _root = CreateControl(tree.RootElement, windowRoot: true);
        var window = (Window)_root.Control;
        _opened = true;
        window.ShowingRetired = () => _ = DisposeAsync().AsTask();
        var shown = window.Show();
        if (!shown.IsSuccess) return ExtensionRuntime.ScriptFailure("unavailable", shown.Error.Message);
        if (window.Host is null) return ExtensionRuntime.ScriptFailure("retired", "The window closed before it could be shown.");
        _ = TreeOrder.FindFocusable(window, null, forward: true)?.Focus();
        return JsViewValues.Success;
    }

    internal void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        UpdateResources();
        if (_mounted && _inTab) NotifyActivity();
    }

    private bool IsLive => !_disposed && _surface?.Content.IsDisposed != true && runtime.IsLive;

    internal Control? FindControl(int id) => IsLive && _controls.TryGetValue(id, out var mounted) ? mounted.Control : null;

    internal string UseControl(int id, string? values)
    {
        if (!IsLive || !_controls.TryGetValue(id, out var mounted) || mounted.Control.IsDisposed)
            return ExtensionRuntime.ScriptFailure("retired", "This control's view has closed.");
        try
        {
            if (values is null) return "{\"ok\":true,\"value\":" + ReadProperties(mounted, null) + "}";
            using var options = JsonDocument.Parse(values);
            WriteProperties(mounted, options.RootElement);
            return "{\"ok\":true}";
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is FormatException or KeyNotFoundException)
        {
            return ExtensionRuntime.ScriptFailure("invalid", failure.Message);
        }
    }

    internal async ValueTask<string> CallControlAsync(int id, string method, string arguments)
    {
        if (!IsLive || !_controls.TryGetValue(id, out var mounted) || mounted.Control.IsDisposed)
            return ExtensionRuntime.ScriptFailure("retired", "This control's view has closed.");
        var action = mounted.Type.Actions.FirstOrDefault(candidate => candidate.Name == method);
        if (action is null) return ExtensionRuntime.ScriptFailure("invalid", $"Unknown action '{method}'.");
        try
        {
            using var values = JsonDocument.Parse(arguments);
            return await action.Invoke(mounted.Control, values.RootElement);
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is KeyNotFoundException or FormatException)
        {
            return ExtensionRuntime.ScriptFailure("invalid", failure.Message);
        }
    }

    internal string Listen(int id, string name, bool enabled)
    {
        if (!IsLive || !_controls.TryGetValue(id, out var mounted) || mounted.Control.IsDisposed)
            return ExtensionRuntime.ScriptFailure("retired", "This control's view has closed.");
        if (!enabled)
        {
            if (mounted.Unsubscribe.Remove(name, out var unsubscribe)) unsubscribe();
            return JsViewValues.Success;
        }
        var binding = mounted.Type.Events.FirstOrDefault(candidate => candidate.Name == name);
        if (binding is null) return ExtensionRuntime.ScriptFailure("invalid", $"Unknown event '{name}'.");
        Subscribe(mounted, binding);
        return JsViewValues.Success;
    }

    private void Subscribe(Mounted mounted, JsViewEvent binding)
    {
        if (mounted.Unsubscribe.ContainsKey(binding.Name)) return;
        mounted.Unsubscribe.Add(binding.Name, binding.Subscribe(mounted.Control, value => QueueEvent(mounted, binding, value)));
    }

    internal string SetChildren(int id, string children)
    {
        if (!IsLive || !_controls.TryGetValue(id, out var parent) || parent.Control.IsDisposed)
            return ExtensionRuntime.ScriptFailure("retired", "This control's view has closed.");
        if (parent.Type.Children is null && parent.Type.Slots.Count == 0)
            return ExtensionRuntime.ScriptFailure("invalid", "This control has no child slot.");
        var next = new List<Mounted>();
        var added = new List<Mounted>();
        try
        {
            using var document = JsonDocument.Parse(children);
            var nodes = document.RootElement;
            ValidateChildren(parent.Type, nodes.GetArrayLength());
            var seen = new HashSet<int>();
            foreach (var node in nodes.EnumerateArray())
            {
                var childId = node.GetProperty("id").GetInt32();
                if (!seen.Add(childId)) throw new InvalidDataException("A child can appear only once.");
                if (_controls.TryGetValue(childId, out var existing))
                {
                    if (!parent.Children.Contains(existing)) throw new InvalidDataException("A control already belongs to another parent.");
                    next.Add(existing);
                }
                else
                {
                    var child = CreateControl(node);
                    added.Add(child);
                    next.Add(child);
                }
            }
            ValidateNativeChildren(parent, next);
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is KeyNotFoundException or FormatException)
        {
            foreach (var child in added) Retire(child);
            return ExtensionRuntime.ScriptFailure("invalid", failure.Message);
        }

        ApplyChildren(parent, next);
        var keep = next.ToHashSet();
        foreach (var child in parent.Children)
        {
            if (!keep.Contains(child)) Retire(child);
        }
        parent.Children = next;
        return "{\"ok\":true}";
    }

    private static void ValidateNativeChildren(Mounted parent, List<Mounted> children)
    {
        if (parent.Type.Children?.Invoke(parent.Control) is TabPageCollection &&
            children.Any(child => child.Control is not TabPage))
            throw new InvalidDataException("TabView children must be TabPages.");
        if (parent.Control is not PopupButton && children.Any(child => child.Control is Popup))
            throw new InvalidDataException("Give a Popup to a PopupButton so the window can own its showing.");
        if (parent.Type.Children is null)
        {
            for (int index = 0; index < children.Count; index++)
                if (!parent.Type.Slots[index].Accepts(children[index].Control))
                    throw new InvalidDataException(
                        $"{children[index].Type.Name} is not supported in slot {index + 1} of {parent.Type.Name}.");
        }
    }

    private static void ApplyChildren(Mounted parent, List<Mounted> next)
    {
        var owner = parent.Control;
        switch (parent.Type.Children?.Invoke(owner))
        {
            case ControlCollection collection:
                ApplyCollection(child => collection.Remove(child), collection.IndexOf, collection.Insert, owner.MovePublicChild);
                return;
            case TabPageCollection pages:
                ApplyCollection(child => pages.Remove((TabPage)child), child => pages.IndexOf((TabPage)child),
                    (index, child) => pages.Insert(index, (TabPage)child), pages.Move);
                return;
        }

        var slots = parent.Type.Slots;
        // Detach departing children first, so a child can move between two native slots.
        for (int index = 0; index < slots.Count; index++)
        {
            var target = index < next.Count ? next[index].Control : null;
            if (slots[index].Read(owner) != target) slots[index].Write(owner, null);
        }
        for (int index = 0; index < next.Count; index++)
        {
            var target = next[index].Control;
            if (slots[index].Read(owner) != target) slots[index].Write(owner, target);
        }

        void ApplyCollection(Action<Control> remove, Func<Control, int> indexOf, Action<int, Control> insert, Action<int, int> move)
        {
            var keep = next.ToHashSet();
            foreach (var child in parent.Children)
                if (!keep.Contains(child)) remove(child.Control);
            for (int index = 0; index < next.Count; index++)
            {
                var control = next[index].Control;
                int old = indexOf(control);
                if (old < 0) insert(index, control);
                else if (old != index) move(old, index);
            }
        }
    }

    private Mounted CreateControl(JsonElement node, bool windowRoot = false)
    {
        int id = node.GetProperty("id").GetInt32();
        if (_controls.ContainsKey(id)) throw new InvalidDataException("A child can appear only once.");
        if (!ExtensionBindings.Views.TryGetValue(node.GetProperty("type").GetString()!, out var type))
            throw new InvalidDataException("The extension returned an unknown generated control type.");
        var children = node.GetProperty("children");
        ValidateChildren(type, children.GetArrayLength());
        var control = (Control)type.Create();
        var mounted = new Mounted(id, control, type);
        _controls.Add(id, mounted);
        try
        {
            if (windowRoot != (control is Window))
                throw new InvalidDataException("Use a Window as the root of showWindow and controls inside its child tree.");
            var next = new List<Mounted>();
            try
            {
                foreach (var child in children.EnumerateArray())
                    next.Add(CreateControl(child));
                ValidateNativeChildren(mounted, next);
                ApplyChildren(mounted, next);
            }
            finally { mounted.Children = next; }
            WriteProperties(mounted, node.GetProperty("options"));
            if (control is TabView tabs) TrackNestedTabClose(mounted, tabs);
            var events = node.GetProperty("events");
            foreach (var name in events.EnumerateArray())
            {
                var binding = type.Events.FirstOrDefault(candidate => name.ValueEquals(candidate.Name));
                if (binding is null) throw new InvalidDataException($"Unknown event {name} for {type.Name}.");
                Subscribe(mounted, binding);
            }
            return mounted;
        }
        catch
        {
            Retire(mounted);
            throw;
        }
    }

    private static void ValidateChildren(JsViewType type, int count)
    {
        if (type.Children is not null || count <= type.Slots.Count) return;
        throw new InvalidDataException($"A {type.Name} cannot contain {count} children.");
    }

    private void TrackNestedTabClose(Mounted parent, TabView tabs)
    {
        tabs.TabClosed += Closed;
        parent.Unsubscribe.Add("", () => tabs.TabClosed -= Closed);

        ValueTask Closed(object sender, TabClosedEventArgs args)
        {
            var child = parent.Children.FirstOrDefault(entry => entry.Control == args.Page);
            if (child is null) return default;
            parent.Children.Remove(child);
            Retire(child);
            dispatcher.Post(async () =>
            {
                if (!IsLive) return;
                try { await runtime.CallAsync("__extensionNativeRemove", _view, parent.Id, child.Id); }
                catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException)
                {
                    ShowError(failure);
                }
            });
            return default;
        }
    }

    private static void WriteProperties(Mounted mounted, JsonElement updates)
    {
        foreach (var update in updates.EnumerateObject())
        {
            var property = mounted.Type.Properties.FirstOrDefault(property => property.Name == update.Name);
            if (property?.Write is not { } write)
                throw new InvalidDataException($"{mounted.Type.Name}.{update.Name} is not writable.");
            write(mounted.Control, update.Value);
        }
    }

    private static string ReadProperties(Mounted mounted, IReadOnlyList<string>? names,
        Action<Utf8JsonWriter, object>? writeArguments = null, object? arguments = null)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        foreach (var property in mounted.Type.Properties)
        {
            if (names is not null && !names.Contains(property.Name)) continue;
            writer.WritePropertyName(property.Name);
            property.Read(writer, mounted.Control);
        }
        if (writeArguments is not null && arguments is not null)
        {
            writer.WriteStartObject("args");
            writeArguments(writer, arguments);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private void QueueEvent(Mounted mounted, JsViewEvent binding, object values)
    {
        if (!IsLive) return;
        string state;
        try
        {
            state = binding.Properties.Count == 0 && binding.ReadArguments is null ? "{}" :
                ReadProperties(mounted, binding.Properties, binding.ReadArguments, values);
        }
        catch (InvalidOperationException error)
        {
            ShowError(error);
            return;
        }
        dispatcher.Post(async () =>
        {
            if (!IsLive || !_controls.ContainsKey(mounted.Id)) return;
            try { await runtime.CallAsync("__extensionControlEvent", _view, mounted.Id, binding.Name, state); }
            catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException)
            {
                ShowError(failure);
            }
        });
    }

    private void ShowError(Exception failure)
    {
        if (!IsLive) return;
        var label = new Label { Text = ExtensionSettings.FormatFailure(failure), Wrapping = TextWrapping.Wrap };
        if (_root?.Control is Window window)
        {
            label.Dock = Edges.Bottom;
            window.Controls.Add(label);
        }
        else ViewSurface.Body.Add(label);
    }

    private void ReleaseControls()
    {
        if (_root is { } root) Retire(root);
        _root = null;
        _mounted = false;
        ReleaseResources();
        runtime.RemoveControlView(_view);
    }

    private void Retire(Mounted mounted)
    {
        if (mounted.Control is Menu menu) menu.Close();
        foreach (var slot in mounted.Type.Slots)
            if (slot.Read(mounted.Control) is not null) slot.Write(mounted.Control, null);
        foreach (var child in mounted.Children) Retire(child);
        foreach (var unsubscribe in mounted.Unsubscribe.Values) unsubscribe();
        _controls.Remove(mounted.Id);
        mounted.Control.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_root?.Control is Window window) window.ShowingRetired = null;
        ReleaseControls();
        _surface?.Content.Dispose();
        await CloseScriptViewAsync();
    }

    private async ValueTask CloseScriptViewAsync()
    {
        if (!_opened || !runtime.IsLive) return;
        try { await runtime.CallAsync("__extensionCloseView", _view); }
        catch (Exception error) when (ExtensionRuntime.IsLoadError(error) || error is OperationCanceledException) { }
    }
}
