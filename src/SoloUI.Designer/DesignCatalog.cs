using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

/// <summary>The session's explicit catalog of built-in and application-authored types.</summary>
public sealed partial class DesignCatalog
{
    private readonly Dictionary<DesignTable, string> _names = [];
    private readonly List<ToolboxEntry> _toolbox = [];
    private readonly Dictionary<DesignTable, Func<Control>> _toolboxPreviews = new(ReferenceEqualityComparer.Instance);

    /// <summary>Creates the catalog with the built-in declarations.</summary>
    public DesignCatalog()
    {
        Register(Window.DesignInfo, "global::SoloUI.Window");
        Register(ButtonBase.DesignInfo, "global::SoloUI.ButtonBase");
        Register(Button.DesignInfo, "global::SoloUI.Controls.Button");
        Register(Label.DesignInfo, "global::SoloUI.Controls.Label");
        Register(Panel.DesignInfo, "global::SoloUI.Controls.Panel");
        Register(Grid.DesignInfo, "global::SoloUI.Controls.Grid");
        Register(StackPanel.DesignInfo, "global::SoloUI.Controls.StackPanel");
        Register(TextBox.DesignInfo, "global::SoloUI.Controls.TextBox");
        Register(TextArea.DesignInfo, "global::SoloUI.Controls.TextArea");
        Register(ComboBox.DesignInfo, "global::SoloUI.Controls.ComboBox");
        Register(MenuBar.DesignInfo, "global::SoloUI.Controls.MenuBar");
        Register(Menu.DesignInfo, "global::SoloUI.Controls.Menu");
        Register(MenuItem.DesignInfo, "global::SoloUI.Controls.MenuItem");
        RegisterOrdinaryControls();
        RegisterEvent<ButtonBase, ActivationEventArgs>(ButtonBase.DesignInfo, nameof(ButtonBase.Click),
            "global::SoloUI.Input.ActivationEventArgs");
        RegisterBuiltInStringEditor();
        RegisterEditor(static () =>
        {
            var editor = new NumericBox();
            return new CellEditorBinding<decimal>(editor, editor);
        });
        PrimitiveEditors.Register(this);
        _stockThemeEditor = _editors[typeof(Theme)];
        _stockDecimalEditor = _editors[typeof(decimal)];
        _stockShortcutEditor = _editors[typeof(Shortcut?)];
        _stockBooleanEditor = _editors[typeof(bool)];
        _stockPopupAdjustmentsEditor = _editors[typeof(PopupAdjustments)];
        _stockDoubleEditor = _editors[typeof(double)];
        _stockSingleEditor = _editors[typeof(float)];
        _stockFixedPaneEditor = _editors[typeof(FixedPane)];
        _stockNullableBooleanEditor = _editors[typeof(bool?)];
        _stockEdgesEditor = _editors[typeof(Edges)];
        _stockAlignmentEditor = _editors[typeof(Alignment)];
        _stockNullableAlignmentEditor = _editors[typeof(Alignment?)];
        _stockOrientationEditor = _editors[typeof(Orientation)];
        _stockSelectionModeEditor = _editors[typeof(SelectionMode)];
        _stockImageSizingEditor = _editors[typeof(Drawing.ImageSizing)];
        _stockWindowStateEditor = _editors[typeof(WindowState)];
        _stockSelectionBoundaryEditor = _editors[typeof(TextSelectionBoundary)];
        _stockSpacingEditor = _editors[typeof(float?)];
        _stockIntegerEditor = _editors[typeof(int)];
        _stockGridSeparatorsEditor = _editors[typeof(GridSeparators)];
        _stockNullableIntegerEditor = _editors[typeof(int?)];
        _stockGridTracksEditor = _editors[typeof(IReadOnlyList<GridLength>)];
        _stockThicknessEditor = _editors[typeof(Thickness)];
        _stockButtonStyleEditor = _editors[typeof(ButtonStyle)];
        _stockIconEditor = _editors[typeof(Drawing.Icon)];
        _stockCursorEditor = _editors[typeof(Cursor)];
        _stockStringEditor = _editors[typeof(string)];
        _stockStringListEditor = _editors[typeof(IReadOnlyList<string>)];
        _stockColorEditor = _editors[typeof(System.Drawing.Color)];
        _stockScrollModeEditor = _editors[typeof(ScrollMode)];
        _stockPointEditor = _editors[typeof(System.Drawing.PointF)];
        _stockSizeEditor = _editors[typeof(System.Drawing.SizeF)];
        _stockTextTrimmingEditor = _editors[typeof(TextTrimming)];
        _stockTextWrappingEditor = _editors[typeof(TextWrapping)];
        _stockDateValueEditor = _editors[typeof(ContinuousDateOnly)];
        _stockCultureEditor = _editors[typeof(System.Globalization.CultureInfo)];
        _stockChartConfigurationEditor = _editors[typeof((ChartPlot, ChartOptions))];
    }

    /// <summary>Registers the table and qualified C# type name used to recreate an authored type.</summary>
    public void Register<T>(DesignTable<T> table, string qualifiedType) where T : class
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedType);
        _names.Add(table, qualifiedType);
        if (table.CanCreate && !typeof(Window).IsAssignableFrom(typeof(T)))
        {
            int generic = qualifiedType.IndexOf('<', StringComparison.Ordinal);
            string name = generic < 0 ? qualifiedType : qualifiedType[..generic];
            _toolbox.Add(new(table, typeof(T), name[(name.LastIndexOf('.') + 1)..]));
        }
    }

    /// <summary>Registers a private interactive Toolbox preview for an already registered creatable table.</summary>
    /// <remarks>Return a fresh detached embeddable tree. The Toolbox owns an accepted preview for one visible visit.</remarks>
    public void RegisterToolboxPreview<T>(DesignTable<T> table, Func<Control> create) where T : class
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(create);
        if (!_toolbox.Any(entry => ReferenceEquals(entry.Table, table)))
        {
            throw new ArgumentException("Register a creatable Toolbox table before supplying its preview.", nameof(table));
        }
        _toolboxPreviews.Add(table, create);
    }

    internal Func<Control>? ReadToolboxPreview(DesignTable table) => _toolboxPreviews.GetValueOrDefault(table);

    internal string QualifiedType(DesignTable table) =>
        _names.TryGetValue(table, out string? name) ? name
            : throw new InvalidOperationException("Register the authored type before writing its design.");

    internal IReadOnlyList<ToolboxEntry> Toolbox => _toolbox;

    internal sealed record ToolboxEntry(DesignTable Table, Type Type, string DisplayName)
    {
        internal bool IsControl => typeof(Control).IsAssignableFrom(Type);
    }
}
