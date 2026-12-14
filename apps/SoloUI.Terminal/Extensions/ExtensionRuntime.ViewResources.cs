using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private void BindViewResources(JsEngine engine, ExtensionPackage package)
    {
        engine.SetGlobalFunction("__extensionImage", call =>
        {
            var path = call.Engine.ToString(call.Arg(2));
            var view = call.Engine.ToString(call.Arg(0));
            int control = call.Engine.ToInt32(call.Arg(1));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page =>
                new(page.SetImage(control, path.Length == 0 ? null : ReadAsset(path)))));

            byte[] ReadAsset(string name) => package.ReadBytes(name) ??
                throw new FileNotFoundException($"Package file '{name}' was not found.");
        }, 3);
        engine.SetGlobalFunction("__extensionViewTimer", call =>
        {
            string view = call.Engine.ToString(call.Arg(0));
            int id = call.Engine.ToInt32(call.Arg(1));
            int milliseconds = call.Engine.ToInt32(call.Arg(2));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page => new(page.AddTimer(id, milliseconds))));
        }, 3);
        engine.SetGlobalFunction("__extensionViewAudio", call =>
        {
            string view = call.Engine.ToString(call.Arg(0));
            int id = call.Engine.ToInt32(call.Arg(1));
            string path = call.Engine.ToString(call.Arg(2));
            bool repeat = call.Engine.ToBoolean(call.Arg(3));
            bool whileActive = call.Engine.ToBoolean(call.Arg(4));
            float gain = (float)call.Engine.ToDouble(call.Arg(5));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page => package.ReadBytes(path) is { } bytes
                ? new(page.AddAudio(id, path, bytes, repeat, whileActive, gain))
                : new(ScriptFailure("unavailable", $"Package file '{path}' was not found."))));
        }, 6);
        engine.SetGlobalFunction("__extensionViewAudioState", call =>
        {
            string view = call.Engine.ToString(call.Arg(0));
            int id = call.Engine.ToInt32(call.Arg(1));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page => new(page.GetAudioState(id))));
        }, 2);
        engine.SetGlobalFunction("__extensionRetryViewAudio", call =>
        {
            string view = call.Engine.ToString(call.Arg(0));
            int id = call.Engine.ToInt32(call.Arg(1));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page => new(page.RetryAudio(id))));
        }, 2);
        engine.SetGlobalFunction("__extensionReleaseViewResource", call =>
        {
            string view = call.Engine.ToString(call.Arg(0));
            int id = call.Engine.ToInt32(call.Arg(1));
            return call.Engine.FromValueTask(UseViewResourcesAsync(view, page => page.ReleaseResourceAsync(id)));
        }, 2);
    }

    private ValueTask<string> UseViewResourcesAsync(string view, Func<ExtensionView, ValueTask<string>> operation) =>
        OnScriptUiAsync(async () =>
        {
            if (!_controlViews.TryGetValue(view, out var page) || !page.CanUseTabResources)
                return ScriptFailure("retired", "This extension tab has closed.");
            try { return await operation(page); }
            catch (FileNotFoundException error) { return ScriptFailure("unavailable", error.Message); }
            catch (InvalidDataException error) { return ScriptFailure("invalid", error.Message); }
        });
}
