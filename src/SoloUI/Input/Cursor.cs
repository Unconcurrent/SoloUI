using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Input;

/// <summary>
/// A pointer image: one of the named system cursors, drawn by the system in the user's cursor theme, or a custom image.
/// </summary>
/// <remarks>
/// Assign a cursor to a control's <c>Cursor</c> property. The named cursors are shared instances and compare by reference.
/// A cursor is immutable.
/// </remarks>
public sealed class Cursor
{
    internal static Cursor NativeChild { get; } = new(SystemCursor.Arrow, "Native child");

    private readonly byte[]? _pixels;

    private Cursor(SystemCursor kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    private Cursor(byte[] pixels, int pixelWidth, int pixelHeight, SizeF size, PointF hotSpot)
    {
        Kind = SystemCursor.Custom;
        Name = "Custom";
        _pixels = pixels;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        Size = size;
        HotSpot = hotSpot;
    }

    /// <summary>Gets the normal arrow, the window's default cursor.</summary>
    public static Cursor Arrow { get; } = new(SystemCursor.Arrow, nameof(Arrow));

    /// <summary>Gets the text insertion beam, over editable or selectable text.</summary>
    public static Cursor IBeam { get; } = new(SystemCursor.IBeam, nameof(IBeam));

    /// <summary>Gets the pointing hand, over links.</summary>
    public static Cursor Hand { get; } = new(SystemCursor.Hand, nameof(Hand));

    /// <summary>Gets the busy indicator that still allows clicking, shown over a Busy control.</summary>
    public static Cursor Progress { get; } = new(SystemCursor.Progress, nameof(Progress));

    /// <summary>Gets the busy indicator meaning nothing can be clicked.</summary>
    public static Cursor Wait { get; } = new(SystemCursor.Wait, nameof(Wait));

    /// <summary>Gets the thin cross for precise positioning.</summary>
    public static Cursor Crosshair { get; } = new(SystemCursor.Crosshair, nameof(Crosshair));

    /// <summary>Gets the four-way arrow for moving an object.</summary>
    public static Cursor Move { get; } = new(SystemCursor.Move, nameof(Move));

    /// <summary>Gets the sign that the action under the pointer is not allowed.</summary>
    public static Cursor NotAllowed { get; } = new(SystemCursor.NotAllowed, nameof(NotAllowed));

    /// <summary>Gets the open hand, over something that can be dragged.</summary>
    public static Cursor Grab { get; } = new(SystemCursor.Grab, nameof(Grab));

    /// <summary>Gets the closed hand, while dragging.</summary>
    public static Cursor Grabbing { get; } = new(SystemCursor.Grabbing, nameof(Grabbing));

    /// <summary>Gets the left-right arrow, for resizing horizontally, such as a column edge.</summary>
    public static Cursor ResizeHorizontal { get; } = new(SystemCursor.ResizeHorizontal, nameof(ResizeHorizontal));

    /// <summary>Gets the up-down arrow, for resizing vertically, such as a row divider.</summary>
    public static Cursor ResizeVertical { get; } = new(SystemCursor.ResizeVertical, nameof(ResizeVertical));

    /// <summary>Gets the diagonal arrow between the top-left and bottom-right corners.</summary>
    public static Cursor ResizeTopLeftBottomRight { get; } = new(SystemCursor.ResizeTopLeftBottomRight, nameof(ResizeTopLeftBottomRight));

    /// <summary>Gets the diagonal arrow between the top-right and bottom-left corners.</summary>
    public static Cursor ResizeTopRightBottomLeft { get; } = new(SystemCursor.ResizeTopRightBottomLeft, nameof(ResizeTopRightBottomLeft));

    internal static Cursor Alias { get; } = new(SystemCursor.Alias, nameof(Alias));
    internal static Cursor Cell { get; } = new(SystemCursor.Cell, nameof(Cell));
    internal static Cursor Copy { get; } = new(SystemCursor.Copy, nameof(Copy));
    internal static Cursor Help { get; } = new(SystemCursor.Help, nameof(Help));
    internal static Cursor NoDrop { get; } = new(SystemCursor.NoDrop, nameof(NoDrop));
    internal static Cursor VerticalText { get; } = new(SystemCursor.VerticalText, nameof(VerticalText));
    internal static Cursor ZoomIn { get; } = new(SystemCursor.ZoomIn, nameof(ZoomIn));
    internal static Cursor ZoomOut { get; } = new(SystemCursor.ZoomOut, nameof(ZoomOut));
    internal static Cursor ResizeEast { get; } = new(SystemCursor.ResizeEast, nameof(ResizeEast));
    internal static Cursor ResizeNorth { get; } = new(SystemCursor.ResizeNorth, nameof(ResizeNorth));
    internal static Cursor ResizeNorthEast { get; } = new(SystemCursor.ResizeNorthEast, nameof(ResizeNorthEast));
    internal static Cursor ResizeNorthWest { get; } = new(SystemCursor.ResizeNorthWest, nameof(ResizeNorthWest));
    internal static Cursor ResizeSouth { get; } = new(SystemCursor.ResizeSouth, nameof(ResizeSouth));
    internal static Cursor ResizeSouthEast { get; } = new(SystemCursor.ResizeSouthEast, nameof(ResizeSouthEast));
    internal static Cursor ResizeSouthWest { get; } = new(SystemCursor.ResizeSouthWest, nameof(ResizeSouthWest));
    internal static Cursor ResizeWest { get; } = new(SystemCursor.ResizeWest, nameof(ResizeWest));

    /// <summary>Gets which system cursor this is, or <see cref="SystemCursor.Custom"/>, for the platform layer.</summary>
    internal SystemCursor Kind { get; }

    /// <summary>Gets a custom cursor's extent in logical units; empty for a system cursor.</summary>
    internal SizeF Size { get; }

    /// <summary>Gets a custom cursor's active point in logical units, measured from its top-left corner.</summary>
    internal PointF HotSpot { get; }

    /// <summary>Gets the width in pixels of a custom cursor's image snapshot; 0 for a system cursor.</summary>
    internal int PixelWidth { get; }

    /// <summary>Gets the height in pixels of a custom cursor's image snapshot; 0 for a system cursor.</summary>
    internal int PixelHeight { get; }

    /// <summary>Gets a custom cursor's image snapshot, premultiplied BGRA8 in sRGB encoding, tightly packed; empty otherwise.</summary>
    internal ReadOnlySpan<byte> Pixels => _pixels;

    /// <summary>Gets the cursor's name, for diagnostics.</summary>
    internal string Name { get; }

    /// <summary>Creates a custom cursor showing <paramref name="image"/> at <paramref name="size"/>.</summary>
    /// <param name="image">
    /// The cursor image. The cursor copies it, so disposing or changing the bitmap afterwards never affects the cursor.
    /// A larger image at the same <paramref name="size"/> stays sharp on high-density displays.
    /// </param>
    /// <param name="size">The cursor's extent in logical units, like all other geometry.</param>
    /// <param name="hotSpot">The point that touches the target, in logical units from the top-left corner, inside the extent.</param>
    /// <returns>The cursor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="image"/> is disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="size"/> is not positive and finite, or <paramref name="hotSpot"/> lies outside it.
    /// </exception>
    /// <remarks>
    /// The window renders the snapshot at its scale, scaling extent and hot spot together and rounding the hot spot to whole
    /// physical pixels.
    /// </remarks>
    public static Cursor FromBitmap(Bitmap image, SizeF size, PointF hotSpot)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!(size.Width > 0f && size.Height > 0f && float.IsFinite(size.Width) && float.IsFinite(size.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "A cursor size must be positive and finite.");
        }

        // Edge case: NaN fails every comparison, so a NaN hot spot is rejected here as well.
        if (!(hotSpot.X >= 0f && hotSpot.Y >= 0f && hotSpot.X < size.Width && hotSpot.Y < size.Height))
        {
            throw new ArgumentOutOfRangeException(nameof(hotSpot), hotSpot, "The hot spot must lie inside the cursor.");
        }

        // Reading the pixels of a disposed bitmap throws ObjectDisposedException.
        var pixels = image.Pixels.ToArray();
        return new Cursor(pixels, image.Width, image.Height, size, hotSpot);
    }

    /// <summary>Returns the cursor's name.</summary>
    /// <returns>The name, such as <c>IBeam</c>.</returns>
    public override string ToString() => Name;
}

/// <summary>The kinds of pointer image the platform layer shows.</summary>
internal enum SystemCursor
{
    /// <summary>A custom cursor from a bitmap and hot spot, added with the bitmap type.</summary>
    Custom,

    /// <summary>The normal arrow.</summary>
    Arrow,

    /// <summary>The text insertion beam.</summary>
    IBeam,

    /// <summary>The pointing hand.</summary>
    Hand,

    /// <summary>The busy indicator that allows clicking.</summary>
    Progress,

    /// <summary>The busy indicator that blocks clicking.</summary>
    Wait,

    /// <summary>The thin cross.</summary>
    Crosshair,

    /// <summary>The four-way arrow.</summary>
    Move,

    /// <summary>The not-allowed sign.</summary>
    NotAllowed,

    /// <summary>The open hand.</summary>
    Grab,

    /// <summary>The closed hand.</summary>
    Grabbing,

    /// <summary>The left-right arrow.</summary>
    ResizeHorizontal,

    /// <summary>The up-down arrow.</summary>
    ResizeVertical,

    /// <summary>The top-left to bottom-right diagonal arrow.</summary>
    ResizeTopLeftBottomRight,

    /// <summary>The top-right to bottom-left diagonal arrow.</summary>
    ResizeTopRightBottomLeft,

    Alias,
    Cell,
    Copy,
    Help,
    NoDrop,
    VerticalText,
    ZoomIn,
    ZoomOut,
    ResizeEast,
    ResizeNorth,
    ResizeNorthEast,
    ResizeNorthWest,
    ResizeSouth,
    ResizeSouthEast,
    ResizeSouthWest,
    ResizeWest,
}
