using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsPlatform
{
    private (nint Identity, DragData? Data) _toolboxObject;

    internal ToolboxObject TrackToolboxObject(nint identity, DragData data)
    {
        if (data.Toolbox is null) { return default; }
        if (_toolboxObject.Identity != 0)
        {
            throw new InvalidOperationException("A local toolbox transfer is already running.");
        }
        _toolboxObject = (identity, data);
        return new(this, identity);
    }

    // This is the actual live COM data object handed to OLE on this STA. A foreign or marshalled object with no exact
    // identity match has no authoring receipt, independent of its advertised formats or payload.
    internal DragData? ToolboxData(nint identity) =>
        identity != 0 && _toolboxObject.Identity == identity ? _toolboxObject.Data : null;

    internal readonly struct ToolboxObject(WindowsPlatform platform, nint identity) : IDisposable
    {
        public void Dispose()
        {
            if (identity != 0 && platform._toolboxObject.Identity == identity)
            {
                platform._toolboxObject = default;
            }
        }
    }
}
