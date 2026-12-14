using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    internal static DesignMember ToolboxButtonText { get; } =
        Button.DesignInfo.Members.Single(member => member.Name == nameof(Button.Text));
    internal static DesignMember ToolboxButtonSize { get; } =
        Control.DesignInfo.Members.Single(member => member.Name == nameof(Control.Size));

    private readonly Dictionary<DesignTable, ToolboxButtonPlacement> _toolboxButtonPlacements =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Allows the exact registered button type to use explicit startup values for a rendered StackPanel append.</summary>
    /// <param name="table">The exact registered type, using the ordinary Button layout and paint.</param>
    /// <param name="text">The caption for a new placement.</param>
    /// <param name="size">The positive logical size for a new placement.</param>
    /// <remarks>
    /// The draggable specimen uses the parameterless constructor. Its destination appearance must agree with the authored factory.
    /// Use ordinary attach, detach and disposal behavior. The optional interactive Try recipe remains independent.
    /// </remarks>
    public void RegisterToolboxButtonPlacement<T>(DesignTable<T> table, string text, SizeF size) where T : Button, new()
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!(size.Width > 0 && size.Height > 0 && float.IsFinite(size.Width) && float.IsFinite(size.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Supply a finite positive placement size.");
        }
        if (!_toolbox.Any(entry => ReferenceEquals(entry.Table, table)))
        {
            throw new ArgumentException("Register the exact creatable Toolbox table first.", nameof(table));
        }
        if (!table.Contains(ToolboxButtonText) || !table.Contains(ToolboxButtonSize))
        {
            throw new ArgumentException("The exact table must inherit the ordinary button caption and control size.", nameof(table));
        }
        _toolboxButtonPlacements.Add(table, new(text, size, static () => new T()));
    }

    internal ToolboxButtonPlacement? ReadToolboxButtonPlacement(DesignTable table) =>
        _toolboxButtonPlacements.TryGetValue(table, out var placement) ? placement : null;

    internal readonly record struct ToolboxButtonPlacement(string Text, SizeF Size, Func<Button> CreateSpecimen);
}
