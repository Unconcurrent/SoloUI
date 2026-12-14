using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private void RegisterOrdinaryControls()
    {
        Register(Popup.DesignInfo, "global::SoloUI.Popup");
        Register(ChartControl.DesignInfo, "global::SoloUI.Controls.ChartControl");
        Register(Chart.DesignInfo, "global::SoloUI.Controls.Chart");
        Register(BarChart.DesignInfo, "global::SoloUI.Controls.BarChart");
        Register(CheckBox.DesignInfo, "global::SoloUI.Controls.CheckBox");
        Register(ContextMenu.DesignInfo, "global::SoloUI.Controls.ContextMenu");
        Register(DatePicker.DesignInfo, "global::SoloUI.Controls.DatePicker");
        Register(GroupBox.DesignInfo, "global::SoloUI.Controls.GroupBox");
        Register(Image.DesignInfo, "global::SoloUI.Controls.Image");
        Register(LinkLabel.DesignInfo, "global::SoloUI.Controls.LinkLabel");
        Register(NumericBox.DesignInfo, "global::SoloUI.Controls.NumericBox");
        Register(PaintBox.DesignInfo, "global::SoloUI.Controls.PaintBox");
        Register(ProgressBar.DesignInfo, "global::SoloUI.Controls.ProgressBar");
        Register(RadioButton.DesignInfo, "global::SoloUI.Controls.RadioButton");
        Register(ScrollBar.DesignInfo, "global::SoloUI.Controls.ScrollBar");
        Register(ScrollView.DesignInfo, "global::SoloUI.Controls.ScrollView");
        Register(SearchBox.DesignInfo, "global::SoloUI.Controls.SearchBox");
        Register(Separator.DesignInfo, "global::SoloUI.Controls.Separator");
        Register(Slider.DesignInfo, "global::SoloUI.Controls.Slider");
        Register(SplitView.DesignInfo, "global::SoloUI.Controls.SplitView");
        Register(StatusBar.DesignInfo, "global::SoloUI.Controls.StatusBar");
        Register(StatusBarSegment.DesignInfo, "global::SoloUI.Controls.StatusBarSegment");
        Register(TabPage.DesignInfo, "global::SoloUI.Controls.TabPage");
        Register(TabView.DesignInfo, "global::SoloUI.Controls.TabView");
        Register(TextField.DesignInfo, "global::SoloUI.Controls.TextField");
        Register(TitleBar.DesignInfo, "global::SoloUI.Controls.TitleBar");
        Register(Toggle.DesignInfo, "global::SoloUI.Controls.Toggle");
        Register(ToggleButton.DesignInfo, "global::SoloUI.Controls.ToggleButton");
        Register(Toolbar.DesignInfo, "global::SoloUI.Controls.Toolbar");
        Register(Toolbar.Spacer.DesignInfo, "global::SoloUI.Controls.Toolbar.Spacer");
        Register(ItemView.DesignInfo, "global::SoloUI.Controls.ItemView");
        Register(ListView.DesignInfo, "global::SoloUI.Controls.ListView");
        Register(TableView.DesignInfo, "global::SoloUI.Controls.TableView");
        Register(TableColumn.DesignInfo, "global::SoloUI.Controls.TableColumn");
        Register(TreeView.DesignInfo, "global::SoloUI.Controls.TreeView");
        Register(TreeNode.DesignInfo, "global::SoloUI.Controls.TreeNode");
        Register(VirtualListView.DesignInfo, "global::SoloUI.Controls.VirtualListView");
        Register(VirtualGridView.DesignInfo, "global::SoloUI.Controls.VirtualGridView");
        Register(GridCell<Control>.DesignInfo, "global::SoloUI.Controls.GridCell<global::SoloUI.Control>");
        RegisterControlEvents();
        RegisterEditor(ChartConfigurationEditor.Create);
        RegisterEditor(BarChartDataEditor.Create);
        RegisterEditor(static () =>
        {
            var editor = new DatePicker();
            return new CellEditorBinding<ContinuousDateOnly>(editor, editor);
        });
    }
}
