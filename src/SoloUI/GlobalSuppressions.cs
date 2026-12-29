// Every diagnostic suppression of the SoloUI library, each with a precise target and its reason. Reviewer-approved only.
using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Design", "CA1000", Justification = "Static metadata discovers the factory for each closed TemporalPicker type.",
    Scope = "member", Target = "~P:SoloUI.Controls.TemporalPicker`1.DesignInfo")]

// The authoring contract discovers one immutable typed table and factory per closed GridCell type without constructing a control.
[assembly: SuppressMessage("Design", "CA1000", Justification = "Static metadata discovers the factory for each closed GridCell type.",
    Scope = "member", Target = "~P:SoloUI.Controls.GridCell`1.DesignInfo")]

// The event boundary of section 26: application code runs as turns here, and every exception it throws, synchronously or
// after an await, is reported through Application.UnhandledException; a throwing report handler still ends the application.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Event boundary reporting application exceptions.",
    Scope = "member", Target = "~M:SoloUI.EventBoundary.Run(SoloUI.PostedWork@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Event boundary reporting suspended handler failures.",
    Scope = "member", Target = "~M:SoloUI.EventBoundary.ObserveAsync(System.Threading.Tasks.ValueTask)~System.Threading.Tasks.Task")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "A failing exception handler must still end the application.",
    Scope = "member", Target = "~M:SoloUI.EventBoundary.Report(System.Exception)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "A failing suspended exception handler must still end the application.",
    Scope = "member",
    Target = "~M:SoloUI.EventBoundary.DecideLaterAsync(System.Threading.Tasks.ValueTask{System.Boolean},System.Exception)"
        + "~System.Threading.Tasks.Task")]

// The cleanup guarantee of section 26: every owed OnAttached and OnDetached runs and disposal finishes even when one
// throws; these sites record each exception and rethrow them afterwards, one unchanged or several as an aggregate.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: owed attach callbacks run, then rethrow.",
    Scope = "member",
    Target = "~M:SoloUI.Control.InvokeAttached(SoloUI.Window,SoloUI.CleanupFailures@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: owed detach callbacks run, then rethrow.",
    Scope = "member",
    Target = "~M:SoloUI.Control.InvokeDetached(SoloUI.Window,SoloUI.CleanupFailures@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: parent disposal finishes, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Control.DisposeCapturing~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: disposal finishes after the release hook throws.",
    Scope = "member", Target = "~M:SoloUI.Control.ReleaseOwnedCapturing~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Structural hooks: the tree change completes, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Control.NotifyStructure(SoloUI.Control,System.Boolean)~SoloUI.CleanupFailures")]

// The frame's event boundary: a control's paint is application code, and its exception is reported through
// Application.UnhandledException after retiring the incomplete frame.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Frame event boundary reporting paint exceptions.",
    Scope = "member",
    Target = "~M:SoloUI.WindowFrame.PaintLayer(SoloUI.Control,SoloUI.Drawing.Canvas,System.Single,SoloUI.DamageRegion,"
        + "System.Drawing.Rectangle,System.Drawing.Point,System.Boolean,System.Boolean)~System.Boolean")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Rollback owed during failed tooltip opening.",
    Scope = "member", Target = "~M:SoloUI.ToolTipPresenter.Show(System.Object,System.EventArgs)~System.Threading.Tasks.ValueTask")]

// The input event boundary: a routed input handler is application code, and a synchronous exception from it is reported
// like one thrown after an await, ending its route.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Input event boundary reporting synchronous handler exceptions.",
    Scope = "member", Target = "~M:SoloUI.Application.Route(SoloUI.WindowHost,SoloUI.WindowInput@)")]

// The native callback entry: original exceptions resume at managed dispatch, with their identity and stack.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Contain managed exceptions at the native ABI boundary.",
    Scope = "member",
    Target = "~M:SoloUI.Platform.Wayland.WaylandProxy.Dispatch(System.IntPtr,System.IntPtr,System.UInt32,"
        + "System.IntPtr,SoloUI.Platform.Wayland.WaylandArgument*)")]

// Approved native D-Bus watch/timeout entries preserve the first original
// exception and resume it unchanged from ordinary managed pumping.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Contain exceptions at the native D-Bus callback boundary.",
    Scope = "member", Target = "~M:SoloUI.Platform.Linux.DbusEventLoop.AddNative(System.IntPtr,System.IntPtr)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Contain exceptions at the native D-Bus callback boundary.",
    Scope = "member", Target = "~M:SoloUI.Platform.Linux.DbusEventLoop.RemoveNative(System.IntPtr,System.IntPtr)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Contain exceptions at the native D-Bus callback boundary.",
    Scope = "member", Target = "~M:SoloUI.Platform.Linux.DbusEventLoop.ToggleNative(System.IntPtr,System.IntPtr)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: the run ends and its platform ends, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Application.EndRunningAndRelease")]
[assembly: SuppressMessage("Performance", "CA1822", Justification = "The focus mode is a per-behavior query that editable text changes.",
    Scope = "member", Target = "~P:SoloUI.Text.TextEditingBehavior.TakesFocusOnlyBySelection")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Gesture cleanup: every candidate is told, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.InputRouter.EndCandidate(SoloUI.IDragCandidate)~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Gesture cleanup: the holder's press and capture both end, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.InputRouter.EndHolder(SoloUI.Control)~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Gesture cleanup: the claimer's press ends, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.InputRouter.CancelPress(SoloUI.Control)~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Gesture cleanup: native capture and hover end after a cursor hook throws.",
    Scope = "member", Target = "~M:SoloUI.InputRouter.ResolveCursorCapturing~SoloUI.CleanupFailures")]

// Approved native service cleanup boundaries finish every owned resource before reporting failures.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup: dispose every service resource, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Platform.Linux.LinuxServices.Dispose")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup: release services and native resources, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Platform.Wayland.WaylandPlatform.Dispose")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Route cleanup: the route ends once after a delivery throws, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.InputRouter.Drive~System.Threading.Tasks.ValueTask")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Route cleanup: the route ends once after a delivery throws, then rethrow.",
    Scope = "member",
    Target = "~M:SoloUI.InputRouter.DriveLaterAsync(System.Threading.Tasks.ValueTask,System.Int32)~System.Threading.Tasks.ValueTask")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: the window closes, its dialog completes, then rethrow.",
    Scope = "member", Target = "~M:SoloUI.Application.CloseCapturing(SoloUI.WindowHost)~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cleanup guarantee: the dialog result is delivered, then rethrow.",
    Scope = "member",
    Target = "~M:SoloUI.Window.DialogShowing.Settle(SoloUI.Result{SoloUI.DialogResult,SoloUI.PlatformException})")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Preserve the original run failure while completing native teardown.",
    Scope = "member", Target = "~M:SoloUI.Application.RunDesktopAndRetire(SoloUI.Window)~SoloUI.Result{System.Exception}")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Preserve the operation failure before its error presentation failure.",
    Scope = "member", Target = "~M:SoloUI.Application.ReportBuiltInFailureAsync(SoloUI.Control,System.Exception)"
        + "~System.Threading.Tasks.ValueTask")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Mark disposed even after framework cleanup fails.",
    Scope = "member", Target = "~M:SoloUI.Control.ReleaseFrameworkStateCapturing(SoloUI.CleanupFailures@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Retire and dispose every owned part even when an earlier release fails.",
    Scope = "member", Target = "~M:SoloUI.Control.DisposeOwnedPart(SoloUI.ControlPart,SoloUI.CleanupFailures@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Deliver other owed selection notifications when one delivery fails.",
    Scope = "member", Target = "~M:SoloUI.Control.PublishSelectionOrderChanges(SoloUI.CleanupFailures@)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Roll back owner input blocking when modal entry fails.",
    Scope = "member", Target = "~M:SoloUI.Window.BeginModal")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Retire a failed showing and retain the cause before cleanup failures.",
    Scope = "member", Target = "~M:SoloUI.Window.ShowDialogAsync(SoloUI.Window)"
        + "~System.Threading.Tasks.ValueTask{SoloUI.Result{SoloUI.DialogResult,SoloUI.PlatformException}}")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Attempt native unblock and restore keyboard input.",
    Scope = "member", Target = "~M:SoloUI.Window.EndModal")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Retire the popup chain and deliver all owed close callbacks.",
    Scope = "member", Target = "~M:SoloUI.Popup.CloseForCapturing(SoloUI.PopupCloseReason,System.Boolean)~SoloUI.CleanupFailures")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Preserve native disposal failure while finishing host retirement.",
    Scope = "member", Target = "~M:SoloUI.Application.DisposeNativeCapturing(SoloUI.WindowHost)~SoloUI.CleanupFailures")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Retire the failed window showing before rethrowing the original failure.",
    Scope = "member", Target = "~M:SoloUI.Application.ShowWindow(SoloUI.Window,SoloUI.Window,SoloUI.WindowHost,"
        + "SoloUI.Platform.IPlatformWindow,SoloUI.PlatformException@)~SoloUI.WindowShowing")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Retire the failed popup showing before rethrowing the original failure.",
    Scope = "member", Target = "~M:SoloUI.Popup.AcquirePopupShowing(SoloUI.Control,SoloUI.SurfaceRoot,SoloUI.WindowHost,"
        + "SoloUI.Platform.IPlatformSurface,SoloUI.WindowHost,SoloUI.Platform.PopupPlacement,"
        + "SoloUI.Platform.InputOrigin)~SoloUI.Result{SoloUI.PlatformException}")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Collect one owed cleanup step and let the owner finish the transaction.",
    Scope = "member", Target = "~M:SoloUI.CleanupFailures.Capture``1(``0,System.Action{``0})")]

// Native callback entries must return through their ABI and resume the original fault in managed teardown.
[assembly: SuppressMessage("Design", "CA1031", Justification = "Return through WndProc and preserve the fault for the owning Run.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsPlatform.WindowProcedure(System.IntPtr,System.UInt32,"
        + "System.UIntPtr,System.IntPtr)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Refuse OLE entry while preserving the original callback failure.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsOleTarget.DragEnter(System.IntPtr,System.UInt32,"
        + "SoloUI.Platform.Windows.Win32.Point,System.UInt32*)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Refuse OLE motion while preserving the original callback failure.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsOleTarget.DragOver(System.UInt32,"
        + "SoloUI.Platform.Windows.Win32.Point,System.UInt32*)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "End OLE hover without throwing through its native caller.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsOleTarget.DragLeave")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Return a refused OLE drop while retaining the original failure.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsOleTarget.Drop(System.IntPtr,System.UInt32,"
        + "SoloUI.Platform.Windows.Win32.Point,System.UInt32*)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Cancel the native OLE drag and preserve the managed callback fault.",
    Scope = "member", Target = "~M:SoloUI.Platform.Windows.WindowsOleSource.QueryContinueDrag(System.Int32,System.UInt32)")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Preserve the original managed fault without unwinding through Objective-C.",
    Scope = "member", Target = "~M:SoloUI.Platform.MacOS.MacPlatform.DispatchWindowCallback(System.IntPtr,"
        + "System.Action{SoloUI.Platform.MacOS.MacPlatform,SoloUI.Platform.MacOS.MacSurface})")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Preserve the fault and return safely through the Objective-C ABI.",
    Scope = "member", Target = "~M:SoloUI.Platform.MacOS.MacPlatform.DispatchSurfaceCallback``2(System.IntPtr,``0,"
        + "System.Func{SoloUI.Platform.MacOS.MacSurface,``0,``1},``1)")]

// Audio-only work may outlive the dispatcher so codecs and the Pulse route never wait on UI frames.
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Run one asynchronously parked native producer per player.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioCodecWork.RunPlaybackAsync("
        + "System.Func{System.Threading.Tasks.Task})")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Keep every native Pulse call on one non-UI thread.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioOutputLoop.RunAsync("
        + "System.Func{System.Threading.Tasks.Task},System.Action{System.Exception})")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Observe output worker faults and settle audio admission.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioOutputLoop.FinishAsync("
        + "System.Func{System.Threading.Tasks.Task},System.Action{System.Exception})")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Bound and schedule native synchronous codec calls.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioCodecWork.Native.RunAsync``1("
        + "System.Func{``0},System.Threading.CancellationToken)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Open audio input independently of dispatcher delivery.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioDecoders.OpenAsync("
        + "System.IO.Stream,System.Boolean,System.Threading.CancellationToken)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Finish WAVE header I/O after dispatcher shutdown.",
    Scope = "member", Target = "~M:SoloUI.Audio.WaveDecoder.OpenAsync("
        + "System.IO.Stream,System.UInt32,System.Boolean,System.Threading.CancellationToken)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Settle WAVE buffer I/O after dispatcher shutdown.",
    Scope = "member", Target = "~M:SoloUI.Audio.WaveDecoder.ReadAsync("
        + "System.Memory{System.Single},System.Threading.CancellationToken)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Retire audio input resources after dispatcher shutdown.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioInputLease.FinishRetirementAsync("
        + "SoloUI.Audio.AudioInputRetirement,"
        + "System.Threading.Tasks.Task{System.Threading.Tasks.Task},System.Threading.Tasks.Task)")]
[assembly: SuppressMessage("Usage", "VSTHRD003", Justification = "Join admitted audio I/O without dispatcher delivery.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioInputLease.FinishRetirementAsync("
        + "SoloUI.Audio.AudioInputRetirement,"
        + "System.Threading.Tasks.Task{System.Threading.Tasks.Task},System.Threading.Tasks.Task)")]
[assembly: SuppressMessage("Usage", "VSTHRD003", Justification = "Audio resource release is independent of the dispatcher.",
    Scope = "member", Target = "~P:SoloUI.Audio.AudioInputRetirement.Completion")]
[assembly: SuppressMessage("Usage", "VSTHRD003", Justification = "Join audio resource releases after the dispatcher exits.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioPlayer.FinishRetirementAsync(System.Threading.Tasks.TaskCompletionSource)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Finish audio resource disposal after dispatcher shutdown.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioInputLease.DisposeResourceAsync("
        + "System.IAsyncDisposable,SoloUI.Audio.AudioInputRetirement)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Retain each disposal failure and finish audio cleanup.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioInputLease.DisposeResourceAsync("
        + "System.IAsyncDisposable,SoloUI.Audio.AudioInputRetirement)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Release reader resources after dispatcher shutdown.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioPlayer.ReleaseReaderAsync("
        + "System.Threading.CancellationTokenSource,SoloUI.Audio.AudioReadBuffer,System.Threading.Tasks.Task,System.Threading.Tasks.Task)")]
[assembly: SuppressMessage("Usage", "VSTHRD003", Justification = "Join the context-free native producer before releasing its ring.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioPlayer.ReleaseReaderAsync("
        + "System.Threading.CancellationTokenSource,SoloUI.Audio.AudioReadBuffer,System.Threading.Tasks.Task,System.Threading.Tasks.Task)")]
[assembly: SuppressMessage("ApiDesign", "RS0030", Justification = "Refill native compressed PCM independently of the UI.",
    Scope = "member", Target = "~M:SoloUI.Audio.AudioReadBuffer.FillAsync("
        + "SoloUI.Audio.IPcmSource,System.Int32,System.Threading.CancellationToken)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Capture managed failures at the AppKit callback boundary.",
    Scope = "member", Target = "~M:SoloUI.Platform.MacOS.MacPlatform.PlatformChanged("
        + "System.IntPtr,System.IntPtr,System.IntPtr)")]
[assembly: SuppressMessage("Design", "CA1031", Justification = "Capture managed failures at the native notification callback boundary.",
    Scope = "member", Target = "~M:SoloUI.Platform.MacOS.MacPlatform.MacWindowCycle.Receive("
        + "System.IntPtr,System.IntPtr,System.IntPtr,System.IntPtr,System.IntPtr)")]

[assembly: SuppressMessage("Design", "CA1031", Justification = "Unmanaged WebView callback must report managed faults.",
    Scope = "member",
    Target = "~M:SoloUI.Platform.Windows.WebViewComHandler.Invoke("
        + "SoloUI.Platform.Windows.WebViewComHandler.Instance*,System.IntPtr,System.IntPtr)")]

// Vertex attributes follow the Three.js API shared with existing scene code.
[assembly: SuppressMessage("Naming", "CA1711", Justification = "Three.js names its typed vertex streams BufferAttribute.",
    Scope = "type", Target = "~T:SoloUI.Three.BufferAttribute")]
[assembly: SuppressMessage("Naming", "CA1711", Justification = "Three.js names its typed vertex streams BufferAttribute.",
    Scope = "type", Target = "~T:SoloUI.Three.BufferAttribute`1")]
[assembly: SuppressMessage("Naming", "CA1711", Justification = "Three.js names its typed vertex streams BufferAttribute.",
    Scope = "type", Target = "~T:SoloUI.Three.InstancedBufferAttribute`1")]
[assembly: SuppressMessage("Naming", "CA1711", Justification = "Three.js names its typed vertex streams BufferAttribute.",
    Scope = "type", Target = "~T:SoloUI.Three.Float32BufferAttribute")]
[assembly: SuppressMessage("Naming", "CA1711", Justification = "Matches the Three.js interleaved vertex attribute API.",
    Scope = "type", Target = "~T:SoloUI.Three.InterleavedBufferAttribute`1")]
