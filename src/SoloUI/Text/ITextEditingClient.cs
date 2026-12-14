using System.Drawing;

namespace SoloUI.Text;

internal interface ITextEditingClient
{
    string Text { get; }
    Font TextFont { get; }
    RectangleF TextBounds { get; }
    Alignment HorizontalTextAlignment { get; }
    Alignment VerticalTextAlignment { get; }
    TextWrapping Wrapping { get; }
    TextTrimming Trimming { get; }
    bool TextSelectable { get; }
}
