using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private readonly Dictionary<Type, Func<object?, bool, PropertyEditor>> _editors = [];
    private readonly Func<object?, bool, PropertyEditor> _stockThemeEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockDecimalEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockShortcutEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockBooleanEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockPopupAdjustmentsEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockDoubleEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockSingleEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockFixedPaneEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockNullableBooleanEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockEdgesEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockAlignmentEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockNullableAlignmentEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockOrientationEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockSelectionModeEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockImageSizingEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockWindowStateEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockSelectionBoundaryEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockSpacingEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockIntegerEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockGridSeparatorsEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockNullableIntegerEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockGridTracksEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockThicknessEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockButtonStyleEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockIconEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockCursorEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockStringEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockStringListEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockColorEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockScrollModeEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockPointEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockSizeEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockTextTrimmingEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockTextWrappingEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockDateValueEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockCultureEditor;
    private readonly Func<object?, bool, PropertyEditor> _stockChartConfigurationEditor;

    /// <summary>Registers a typed property editor using the same draft contract as a table cell.</summary>
    public void RegisterEditor<T>(Func<CellEditorBinding<T>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        RegisterEditor(factory, static initial => initial is T typed ? typed : new Initial<T>(default).Value);
    }

    /// <summary>Registers a typed editor that owns the revision of its submitted draft.</summary>
    /// <param name="factory">Creates one displayed control and its editor.</param>
    /// <param name="readDraftRevision">
    /// Reads the editor's current draft revision on the UI thread. Advance it on every draft change,
    /// including private state changes and restores of earlier values. Keep it stable during validation
    /// and when presenting an error.
    /// </param>
    /// <remarks>
    /// The designer uses this revision to reject results that finish after the submitted draft changes.
    /// Changes raised by a control's value notification or completed action are applied live.
    /// For changes outside those routes, raise a <see cref="ValueChangeEvent{TArgs}"/> on a control in the editor tree.
    /// The ordinary registration observes value-change notifications from the editor's control tree.
    /// </remarks>
    public void RegisterEditor<T>(Func<CellEditorBinding<T>> factory, Func<CellEditorBinding<T>, long> readDraftRevision)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(readDraftRevision);
        RegisterEditor(factory, static initial => initial is T typed ? typed : new Initial<T>(default).Value,
            readDraftRevision: readDraftRevision);
    }

    private void RegisterEditor<T>(Func<CellEditorBinding<T>> factory, Func<object?, T> initialize,
        Func<CellEditorBinding<T>, long>? readDraftRevision = null)
    {
        _editors[typeof(T)] = (initial, _) =>
        {
            var binding = factory();
            binding.Editor.Value = initialize(initial);
            return new CellPropertyEditor<T>(binding, false, readDraftRevision is null ? null : () => readDraftRevision(binding));
        };
    }

    private void RegisterBuiltInStringEditor()
    {
        _editors[typeof(string)] = static (initial, multiline) =>
        {
            if (multiline)
            {
                var area = new TextArea();
                return CreateBuiltInStringEditor(area, area, initial);
            }
            var box = new TextBox();
            return CreateBuiltInStringEditor(box, box, initial);
        };
    }

    private static CellPropertyEditor<string> CreateBuiltInStringEditor(Control control, ICellEditor<string> editor, object? initial)
    {
        editor.Value = initial as string ?? string.Empty;
        return new(new(control, editor), true, null);
    }

    internal bool HasEditor(Type valueType) => _editors.ContainsKey(valueType);

    internal bool UsesStockThemeEditor => ReferenceEquals(_editors[typeof(Theme)], _stockThemeEditor);
    internal bool UsesStockDecimalEditor => ReferenceEquals(_editors[typeof(decimal)], _stockDecimalEditor);
    internal bool UsesStockPopupAdjustmentsEditor =>
        ReferenceEquals(_editors[typeof(PopupAdjustments)], _stockPopupAdjustmentsEditor);
    internal bool UsesStockBooleanEditor => ReferenceEquals(_editors[typeof(bool)], _stockBooleanEditor);
    internal bool UsesStockDoubleEditor => ReferenceEquals(_editors[typeof(double)], _stockDoubleEditor);
    internal bool UsesStockSingleEditor => ReferenceEquals(_editors[typeof(float)], _stockSingleEditor);
    internal bool UsesStockFixedPaneEditor => ReferenceEquals(_editors[typeof(FixedPane)], _stockFixedPaneEditor);
    internal bool UsesStockNullableBooleanEditor => ReferenceEquals(_editors[typeof(bool?)], _stockNullableBooleanEditor);

    internal bool UsesStockEdgesEditor => ReferenceEquals(_editors[typeof(Edges)], _stockEdgesEditor);
    internal bool UsesStockAlignmentEditor => ReferenceEquals(_editors[typeof(Alignment)], _stockAlignmentEditor);
    internal bool UsesStockNullableAlignmentEditor =>
        ReferenceEquals(_editors[typeof(Alignment?)], _stockNullableAlignmentEditor);
    internal bool UsesStockOrientationEditor => ReferenceEquals(_editors[typeof(Orientation)], _stockOrientationEditor);
    internal bool UsesStockImageSizingEditor => ReferenceEquals(_editors[typeof(Drawing.ImageSizing)], _stockImageSizingEditor);
    internal bool UsesStockWindowStateEditor => ReferenceEquals(_editors[typeof(WindowState)], _stockWindowStateEditor);
    internal bool UsesStockSelectionBoundaryEditor =>
        ReferenceEquals(_editors[typeof(TextSelectionBoundary)], _stockSelectionBoundaryEditor);
    internal bool UsesStockSpacingEditor => ReferenceEquals(_editors[typeof(float?)], _stockSpacingEditor);
    internal bool UsesStockIntegerEditor => ReferenceEquals(_editors[typeof(int)], _stockIntegerEditor);
    internal bool UsesStockShortcutEditor => ReferenceEquals(_editors[typeof(Shortcut?)], _stockShortcutEditor);
    internal bool UsesStockScrollModeEditor => ReferenceEquals(_editors[typeof(ScrollMode)], _stockScrollModeEditor);
    internal bool UsesStockSelectionModeEditor => ReferenceEquals(_editors[typeof(SelectionMode)], _stockSelectionModeEditor);
    internal bool UsesStockGridSeparatorsEditor => ReferenceEquals(_editors[typeof(GridSeparators)], _stockGridSeparatorsEditor);
    internal bool UsesStockNullableIntegerEditor => ReferenceEquals(_editors[typeof(int?)], _stockNullableIntegerEditor);
    internal bool UsesStockGridTracksEditor => ReferenceEquals(_editors[typeof(IReadOnlyList<GridLength>)], _stockGridTracksEditor);

    internal bool UsesStockThicknessEditor => ReferenceEquals(_editors[typeof(Thickness)], _stockThicknessEditor);
    internal bool UsesStockButtonStyleEditor => ReferenceEquals(_editors[typeof(ButtonStyle)], _stockButtonStyleEditor);
    internal bool UsesStockIconEditor => ReferenceEquals(_editors[typeof(Drawing.Icon)], _stockIconEditor);
    internal bool UsesStockCursorEditor => ReferenceEquals(_editors[typeof(Input.Cursor)], _stockCursorEditor);
    internal bool UsesStockStringEditor => ReferenceEquals(_editors[typeof(string)], _stockStringEditor);
    internal bool UsesStockStringListEditor => ReferenceEquals(_editors[typeof(IReadOnlyList<string>)], _stockStringListEditor);
    internal bool UsesStockColorEditor => ReferenceEquals(_editors[typeof(System.Drawing.Color)], _stockColorEditor);
    internal bool UsesStockPointEditor => ReferenceEquals(_editors[typeof(PointF)], _stockPointEditor);
    internal bool UsesStockSizeEditor => ReferenceEquals(_editors[typeof(SizeF)], _stockSizeEditor);
    internal bool UsesStockTextTrimmingEditor => ReferenceEquals(_editors[typeof(TextTrimming)], _stockTextTrimmingEditor);
    internal bool UsesStockTextWrappingEditor => ReferenceEquals(_editors[typeof(TextWrapping)], _stockTextWrappingEditor);
    internal bool UsesStockDateValueEditor => ReferenceEquals(_editors[typeof(ContinuousDateOnly)], _stockDateValueEditor);
    internal bool UsesStockCultureEditor => ReferenceEquals(_editors[typeof(System.Globalization.CultureInfo)], _stockCultureEditor);
    internal bool UsesStockChartConfigurationEditor =>
        ReferenceEquals(_editors[typeof((ChartPlot, ChartOptions))], _stockChartConfigurationEditor);

    internal PropertyEditor? CreateEditor(Type valueType, object? value, bool multiline) =>
        _editors.TryGetValue(valueType, out var factory) ? factory(value, multiline) : null;

    private readonly struct Initial<T>(T? value)
    {
        [AllowNull]
        internal readonly T Value = value;
    }
}

internal abstract class PropertyEditor
{
    internal Action? DraftAccepted { get; set; }
    internal abstract Control Control { get; }
    internal abstract string ErrorText { set; }
    internal abstract bool LiveText { get; }
    internal abstract Func<long>? DraftRevision { get; }
    internal abstract ValueTask<Result<object?, Exception>> CommitAsync();
    internal abstract void ResetDraft(object? value);
    internal virtual void Accept(IDesignValue declaration, object instance) { }
}

internal interface IInspectorDraft<T>
{
    void Accept(T value);
}

internal sealed class CellPropertyEditor<T>(CellEditorBinding<T> binding, bool liveText, Func<long>? draftRevision) : PropertyEditor
{
    internal override Control Control => binding.Control;
    internal override string ErrorText { set => binding.Editor.ErrorText = value; }
    internal override bool LiveText => liveText;
    internal override Func<long>? DraftRevision => draftRevision;

    internal override void ResetDraft(object? value)
    {
        binding.Editor.Value = DesignValueType.Read<T>(value);
        DraftAccepted?.Invoke();
    }

    internal override void Accept(IDesignValue declaration, object instance)
    {
        if (binding.Editor is IInspectorDraft<T> draft && declaration.TryReadDeclared(instance, out var value) && value is T typed)
        {
            draft.Accept(typed);
        }
        DraftAccepted?.Invoke();
    }

    internal override async ValueTask<Result<object?, Exception>> CommitAsync()
    {
        var result = await binding.Editor.CommitAsync();
        return result.IsSuccess ? new Result<object?, Exception>(result.Value) : new(result.Error);
    }
}
