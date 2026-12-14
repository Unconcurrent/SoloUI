using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private void RegisterControlEvents()
    {
        RegisterEvent<Chart, EventArgs>(Chart.DesignInfo, nameof(Chart.SelectionChanged), "global::System.EventArgs");
        RegisterEvent<Chart, ChartPointEventArgs>(Chart.DesignInfo, nameof(Chart.PointActivated),
            "global::SoloUI.Controls.ChartPointEventArgs");
        RegisterEvent<BarChart, EventArgs>(BarChart.DesignInfo, nameof(BarChart.SelectionChanged), "global::System.EventArgs");
        RegisterEvent<BarChart, ChartPointEventArgs>(BarChart.DesignInfo, nameof(BarChart.PointActivated),
            "global::SoloUI.Controls.ChartPointEventArgs");
        RegisterEvent<CheckBox, EventArgs>(CheckBox.DesignInfo, nameof(CheckBox.CheckedChanged), "global::System.EventArgs");
        RegisterEvent<ComboBox, EventArgs>(ComboBox.DesignInfo, nameof(ComboBox.SelectionChanged), "global::System.EventArgs");
        RegisterEvent<DatePicker, EventArgs>(DatePicker.DesignInfo, nameof(DatePicker.ValueChanged), "global::System.EventArgs");
        RegisterEvent<GroupBox, EventArgs>(GroupBox.DesignInfo, nameof(GroupBox.TextChanged), "global::System.EventArgs");
        RegisterEvent<Image, EventArgs>(Image.DesignInfo, nameof(Image.SourceChanged), "global::System.EventArgs");
        RegisterEvent<Label, EventArgs>(Label.DesignInfo, nameof(Label.TextChanged), "global::System.EventArgs");
        RegisterEvent<NumericBox, EventArgs>(NumericBox.DesignInfo, nameof(NumericBox.ValueChanged), "global::System.EventArgs");
        RegisterEvent<ProgressBar, EventArgs>(ProgressBar.DesignInfo, nameof(ProgressBar.ValueChanged), "global::System.EventArgs");
        RegisterEvent<RadioButton, EventArgs>(RadioButton.DesignInfo, nameof(RadioButton.CheckedChanged), "global::System.EventArgs");
        RegisterEvent<ScrollBar, EventArgs>(ScrollBar.DesignInfo, nameof(ScrollBar.ValueChanged), "global::System.EventArgs");
        RegisterEvent<SearchBox, EventArgs>(SearchBox.DesignInfo, nameof(SearchBox.Search), "global::System.EventArgs");
        RegisterEvent<Slider, EventArgs>(Slider.DesignInfo, nameof(Slider.ValueChanged), "global::System.EventArgs");
        RegisterEvent<SplitView, EventArgs>(SplitView.DesignInfo, nameof(SplitView.SplitterPositionChanged), "global::System.EventArgs");
        RegisterEvent<TabPage, EventArgs>(TabPage.DesignInfo, nameof(TabPage.TextChanged), "global::System.EventArgs");
        RegisterEvent<TabView, EventArgs>(TabView.DesignInfo, nameof(TabView.SelectedIndexChanged), "global::System.EventArgs");
        RegisterEvent<TextField, EventArgs>(TextField.DesignInfo, nameof(TextField.TextChanged), "global::System.EventArgs");
        RegisterEvent<Toggle, EventArgs>(Toggle.DesignInfo, nameof(Toggle.IsOnChanged), "global::System.EventArgs");
        RegisterEvent<ContextMenu, ContextMenuOpeningEventArgs>(ContextMenu.DesignInfo, nameof(ContextMenu.Opening),
            "global::SoloUI.Controls.ContextMenuOpeningEventArgs");
        RegisterEvent<ItemView, ItemEventArgs>(ItemView.DesignInfo, nameof(ItemView.ItemActivated),
            "global::SoloUI.Controls.ItemEventArgs");
        RegisterPaintEvent(PaintBox.DesignInfo, nameof(PaintBox.Paint));
    }
}
