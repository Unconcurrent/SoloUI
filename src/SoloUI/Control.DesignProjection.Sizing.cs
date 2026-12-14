using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public partial class Control
{
    internal sealed partial class DesignProjection
    {
        private SizeF Measure(Control control, SizeF available)
        {
            if (!control.Visible) { return SizeF.Empty; }
            var request = RequestedSize(control);
            // Changing the owned bars during arrange can leave a fixed view measure-dirty with settled content.
            bool stockResize = request is not null &&
                (control is ScrollView { CanProjectScrollResize: true } or TextField { CanProjectEditorResize: true } ||
                    control is SplitView split && CanResizeStockSplit(split) || control.HasFixedItemResizePaint);
            if (!_valid || control.IsLayoutDirty || (control.IsMeasureDirty && !stockResize) ||
                control._usesScrollPlacement && !CanProjectScrolledMeasure(control))
            {
                _valid = false;
                return SizeF.Empty;
            }
            if (MeasureToolboxAppend(control, available) is { } appended) { return appended; }
            if (control == _firstColumnTable && control is TableView table)
            {
                var offer = control.MeasureRoom(available, table.Margin, table.Size);
                return _desired[table] = control.MeasureResult(table.MeasureFirstColumn(offer), table.Margin, _scale, table.Size);
            }
            if (MeasureOwnedResize(control, available, request) is { } resized) { return resized; }
            if (!IsPlainPanel(control)) { return MeasureLeaf(control, available); }

            var margin = control.Margin;
            var padding = control.Padding;
            var panelSize = request ?? control.Size;
            var room = control.MeasureRoom(available, margin, panelSize);
            var pass = new DockPass(this, default);
            var content = DockAnchorLayout.Measure(control, padding.Inset(room), ref pass);
            var desired = control.MeasureResult(padding.Outset(content), margin, _scale, panelSize);
            _desired[control] = desired;
            return desired;
        }

        private static bool CanProjectScrolledMeasure(Control control)
        {
            for (var ancestor = control; ancestor is not null && ancestor._usesScrollPlacement; ancestor = ancestor.Parent)
            {
                if (ancestor.HasProjectedScrollResizeSlot) { return true; }
            }
            return false;
        }

        private SizeF? MeasureOwnedResize(Control control, SizeF available, SizeF? request)
        {
            if (control is TabView tabs && _size.HasValue && (request.HasValue || ProjectsDescendant(tabs)) &&
                CanResizeStockTabs(tabs))
            {
                return MeasureTabResize(tabs, available, request ?? tabs.Size);
            }
            if (control is SplitView split && _size.HasValue && CanResizeStockSplit(split) &&
                (request.HasValue || ProjectsDescendant(split)))
            {
                return MeasureSplitResize(split, available, request ?? split.Size);
            }
            if (request is { Width: > 0, Height: > 0 } itemSize && control.HasFixedItemResizePaint)
            {
                return _desired[control] = control.MeasureResult(SizeF.Empty, control.Margin, _scale, itemSize);
            }
            if (_size is not null && control is TitleBar { CanProjectCaption: true } caption)
            {
                var authored = request ?? caption.Size;
                var room = caption.MeasureRoom(available, caption.Margin, authored);
                var measured = caption.MeasureCaption(room, MeasureGridChild);
                return _desired[caption] = caption.MeasureResult(measured, caption.Margin, _scale, authored);
            }
            return _size is null ? null : MeasureManagedResize(control, available, request);
        }

        private SizeF? MeasureManagedResize(Control control, SizeF available, SizeF? request)
        {
            if (control is StackPanel { CanProjectStack: true } stack &&
                (request.HasValue || ProjectsDescendant(stack) || stack._lastAvailable != available))
            {
                return MeasureStack(stack, available, request ?? stack.Size);
            }
            if (control is Toolbar { CanProjectToolbar: true } toolbar)
            {
                return MeasureToolbarResize(toolbar, available, request ?? toolbar.Size);
            }
            if (control is ScrollView view && (request.HasValue || ProjectsDescendant(view)) &&
                MeasureScrollResize(view, available, request ?? view.Size) is { } scroll)
            {
                return scroll;
            }
            if (control is StatusBar { CanProjectStatus: true } status)
            {
                return MeasureStatusResize(status, available, request ?? status.Size);
            }
            if (control is GroupBox { CanProjectGroup: true } group)
            {
                var authored = request ?? group.Size;
                var room = group.MeasureRoom(available, group.Margin, authored);
                var measured = group.MeasureGroup(room, MeasureGridChild);
                return _desired[group] = group.MeasureResult(measured, group.Margin, _scale, authored);
            }
            return null;
        }

        private SizeF? MeasureToolboxAppend(Control control, SizeF available)
        {
            if (_appendView is { } view && ReferenceEquals(control, view)) { return MeasureTabAppend(view, available); }
            if (_appendStatus is { } status && ReferenceEquals(control, status)) { return MeasureStatusAppend(status, available); }
            if (_appendMenuBar is { } bar && ReferenceEquals(control, bar))
            {
                return _desired[bar] = bar.MeasureResult(bar.MeasureTitles(measure: false, _appendTitleWidth),
                    bar.Margin, _scale, bar.Size);
            }
            return null;
        }

        private SizeF MeasureLeaf(Control control, SizeF available)
        {
            var request = RequestedSize(control);
            if (request is null && control._lastAvailable == available) { return control.DesiredSize; }
            return MeasureGridMember(control, available, request) ?? MeasureStockLeaf(control, available, request);
        }

        private SizeF MeasureStockLeaf(Control control, SizeF available, SizeF? request)
        {
            var margin = control.Margin;
            var size = request ?? control.Size;
            var room = control.MeasureRoom(available, margin, size);
            if (control.CanProjectComposedLeaf)
            {
                return _desired[control] = control.MeasureResult(control.MeasureProjectedLeaf(room), margin, _scale, size);
            }
            if (request is not null && MeasureStockResize(control, room) is { } stock)
            {
                return _desired[control] = control.MeasureResult(stock, margin, _scale, size);
            }
            if (control is Button button && button.IsStockDesignButton() &&
                control.Surface?.Host?.Frame.TextRenderer is { } buttonRenderer)
            {
                var result = button.MeasureButton(room, buttonRenderer);
                return _desired[control] = control.MeasureResult(result, margin, _scale, size);
            }

            if (request is { Width: > 0, Height: > 0 } && control is ScrollView { CanProjectScrollResize: true })
            {
                return _desired[control] = control.MeasureResult(SizeF.Empty, margin, _scale, size);
            }

            if (control is TextBox { HasStockDesignMoveLayout: true } ||
                _size.HasValue && control is TextField { CanProjectEditorResize: true })
            {
                var editor = (TextField)control;
                return _desired[control] = control.MeasureResult(editor.MeasureDesignMoveField(room), margin, _scale, size);
            }
            // A fixed-size leaf measures in its requested room even when the outer offer changes.
            if (request is null && control.HasExplicitSize && control.Children.IsEmpty) { return control.DesiredSize; }
            if (MeasureStockCaption(control, available, size) is { } caption) { return _desired[control] = caption; }

            _valid = false;
            return SizeF.Empty;
        }

        private static SizeF? MeasureStockCaption(Control control, SizeF available, SizeF size)
        {
            if (control.Surface?.TextRenderer is not { } renderer) { return null; }
            return control switch
            {
                Label label when label.HasStockDesignMoveLayout || label.HasStockStatusSegmentLayout =>
                    MeasureProjectedLabel(label, available, size, renderer),
                LinkLabel link => MeasureProjectedText(link, link.ResizeCaption, available, size, renderer),
                _ => null,
            };
        }

        private static SizeF? MeasureStockResize(Control control, SizeF room) => control switch
        {
            ChartControl { CanProjectChart: true } chart => chart.MeasureChart(room),
            Slider { CanProjectResize: true } slider => slider.MeasureDesignResize(room),
            ChoiceControl { CanProjectChoice: true } choice => choice.MeasureChoiceResize(room),
            ScrollBar { CanProjectStandaloneBar: true } bar => bar.ResizeNaturalSize,
            ItemView { HasFixedItemResizePaint: true } items => items.MeasureResizeViewport(room),
            VirtualItemsView { CanProjectEmptyViewport: true } view => view.MeasureResizeViewport(room),
            MenuBar { CanProjectTitleAppend: true } bar => bar.MeasureTitles(measure: false),
            _ => null,
        };
    }
}
