using QuickJS.Aot.Binding;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionView
{
    private readonly Dictionary<int, TabResource> _resources = [];
    private readonly Dictionary<byte[], Bitmap> _images = new(ReferenceEqualityComparer.Instance);
    private bool _activityQueued;
    private Dispatcher Dispatcher => dispatcher;
    private ExtensionRuntime Runtime => runtime;

    internal bool CanUseTabResources => IsLive && _inTab;

    internal string SetImage(int control, byte[]? asset)
    {
        if (FindControl(control) is not Image image)
            return ExtensionRuntime.ScriptFailure("invalid", "Use an Image belonging to this extension tab.");
        if (asset is null)
        {
            image.Source = null;
            return JsViewValues.Success;
        }
        if (!_images.TryGetValue(asset, out var bitmap))
        {
            var decoded = Bitmap.Decode(asset);
            if (!decoded.IsSuccess) return ExtensionRuntime.ScriptFailure("invalid", decoded.Error.Message);
            _images.Add(asset, bitmap = decoded.Value);
        }
        image.Source = bitmap;
        return JsViewValues.Success;
    }

    internal string AddTimer(int id, int milliseconds)
    {
        if (milliseconds < 1) return ExtensionRuntime.ScriptFailure("invalid", "Use a positive timer interval.");
        var timer = new TabTimer(this, id, Content, milliseconds);
        _resources.Add(id, timer);
        timer.Update(_mounted, _active);
        return JsViewValues.Success;
    }

    internal string AddAudio(int id, string path, byte[] asset, bool repeat, bool whileActive, float gain)
    {
        if (!float.IsFinite(gain) || gain is < 0 or > 1)
            return ExtensionRuntime.ScriptFailure("invalid", "Use a finite gain between zero and one.");
        var audio = new TabAudio(this, path, asset, repeat, whileActive, gain);
        _resources.Add(id, audio);
        audio.Update(_mounted, _active);
        return JsViewValues.Success;
    }

    internal async ValueTask<string> ReleaseResourceAsync(int id)
    {
        if (_resources.Remove(id, out var resource))
        {
            var retirement = resource.Retire();
            Runtime.TrackViewRetirement(retirement);
            await retirement;
        }
        return JsViewValues.Success;
    }

    private void UpdateResources()
    {
        foreach (var resource in _resources.Values) resource.Update(_mounted, _active);
    }

    private void ReleaseResources()
    {
        foreach (var resource in _resources.Values) runtime.TrackViewRetirement(resource.Retire());
        _resources.Clear();
        foreach (var image in _images.Values) image.Dispose();
        _images.Clear();
    }

    private void NotifyActivity()
    {
        if (_activityQueued) return;
        _activityQueued = true;
        Dispatcher.Post(async () =>
        {
            _activityQueued = false;
            if (!_mounted || !CanUseTabResources) return;
            await DeliverAsync("__extensionTabActivity", _view, _active);
        });
    }

    private async ValueTask DeliverAsync(string method, params object?[] args)
    {
        if (!CanUseTabResources) return;
        try { await Runtime.CallAsync(method, args); }
        catch (Exception error) when (ExtensionRuntime.IsLoadError(error) || error is OperationCanceledException)
        {
            ShowError(error);
        }
    }

    private abstract class TabResource
    {
        internal abstract void Update(bool mounted, bool active);
        internal abstract Task Retire();
    }

    private sealed class TabTimer : TabResource
    {
        private readonly UITimer _timer;
        private readonly ExtensionView _owner;
        private readonly int _id;

        internal TabTimer(ExtensionView owner, int id, Control anchor, int milliseconds)
        {
            _owner = owner;
            _id = id;
            _timer = new UITimer(anchor) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            _timer.Tick += Tick;
        }

        private ValueTask Tick(object sender, EventArgs args) => _owner.DeliverAsync("__extensionTabTick", _owner._view, _id);

        internal override void Update(bool mounted, bool active)
        {
            if (mounted && active) _timer.Start();
            else _timer.Stop();
        }

        internal override Task Retire()
        {
            _timer.Stop();
            _timer.Tick -= Tick;
            _timer.Owner.ReleaseTimer(_timer);
            return Task.CompletedTask;
        }
    }
}
