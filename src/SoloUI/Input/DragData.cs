using SoloUI.Text;

namespace SoloUI.Input;

/// <summary>The data carried by a drag: text or a list of files.</summary>
/// <remarks>
/// Data dragged in from another program announces its kind when the drag enters, but its content is
/// transferred only when it is dropped. Until then <see cref="Text"/> and <see cref="Files"/> are
/// <see langword="null"/> while <see cref="HasText"/> or <see cref="HasFiles"/> already report the kind.
/// </remarks>
public sealed class DragData
{
    /// <summary>Creates drag data carrying <paramref name="text"/>.</summary>
    /// <param name="text">The text to drag.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public DragData(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
        HasText = true;
    }

    /// <summary>Creates drag data carrying the absolute paths in <paramref name="files"/>.</summary>
    /// <param name="files">The absolute file paths to drag. The list is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> or one of its paths is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="files"/> is empty or contains a relative path.</exception>
    public DragData(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new ArgumentException("A file drag needs at least one path.", nameof(files));
        }

        var copy = new string[files.Count];
        for (var index = 0; index < copy.Length; index++)
        {
            var path = files[index];
            ArgumentNullException.ThrowIfNull(path, nameof(files));
            if (!Path.IsPathFullyQualified(path))
            {
                throw new ArgumentException("Dragged file paths must be absolute.", nameof(files));
            }

            copy[index] = path;
        }

        Files = copy;
        HasFiles = true;
    }

    private DragData(bool hasText, bool hasFiles)
    {
        HasText = hasText;
        HasFiles = hasFiles;
    }

    internal DragData(ToolboxDrag transfer) => Toolbox = transfer;

    internal DragData(string text, TextMoveSource move) : this(text) => TextMove = move;

    internal ToolboxDrag? Toolbox { get; }
    internal TextMoveSource? TextMove { get; }

    /// <summary>Gets whether the drag carries text.</summary>
    public bool HasText { get; }

    /// <summary>Gets whether the drag carries files.</summary>
    public bool HasFiles { get; }

    /// <summary>Gets the dragged text, or <see langword="null"/> when there is none or it is not transferred yet.</summary>
    public string? Text { get; }

    /// <summary>Gets the dragged absolute file paths, or <see langword="null"/> when there are none or not transferred yet.</summary>
    public IReadOnlyList<string>? Files { get; }

    /// <summary>Creates the announcement of data from another program whose content arrives on drop.</summary>
    internal static DragData Announced(bool hasText, bool hasFiles) => new(hasText, hasFiles);
}
