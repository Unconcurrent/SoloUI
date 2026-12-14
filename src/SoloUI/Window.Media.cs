using SoloUI.Drawing;

namespace SoloUI;

public partial class Window
{
    private Icon? _icon;

    /// <summary>Gets or sets the optional window artwork for the title bar.</summary>
    /// <remarks>Native decorations display it where supported by the backend and compositor.</remarks>
    public Icon? Icon
    {
        get => _icon;
        set
        {
            if (Set(ref _icon, value, Affects.Paint))
            {
                Host?.Surface?.SetIcon(value);
                if (_nativeCaption.Height > 0) { Invalidate(Affects.Measure); }
                _captionIcon?.Invalidate(Affects.Paint);
            }
        }
    }
}
