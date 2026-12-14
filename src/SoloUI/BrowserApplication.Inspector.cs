using System.Diagnostics;
using SoloUI.Inspection;
using SoloUI.Platform.Browser;

namespace SoloUI;

public sealed partial class BrowserApplication
{
    private InspectorSession? _inspector;

    /// <summary>Exposes the public inspector to a development browser's DevTools client.</summary>
    /// <remarks>
    /// The call is omitted unless the consumer defines SOLOUI_INSPECTOR, normally through SoloUIEnableInspector=true.
    /// It exposes no accessibility provider and starts no server. Dispose the browser application to retire attachment.
    /// </remarks>
    [Conditional("SOLOUI_INSPECTOR")]
    public void EnableInspector()
    {
        Application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inspector is not null) { return; }
        _inspector = new InspectorSession(Application);
        BrowserInterop.AttachInspector(ProcessInspector);
    }

    private void ProcessInspector(string request, int reference) => Application.Dispatcher.Post(async () =>
    {
        if (_inspector is not { } inspector) { return; }
        string result = await inspector.ExecuteAsync(request);
        if (_inspector == inspector) { BrowserInterop.ReplyInspector(reference, result); }
    });

    private void RetireInspector()
    {
        if (_inspector is null) { return; }
        BrowserInterop.DetachInspector();
        _inspector.Dispose();
        _inspector = null;
    }
}
