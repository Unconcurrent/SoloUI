# BarChart

Give `BarChart` ordered category data. It draws the bars, the zero baseline, axes and category labels,
then lays them out again when the window changes size. It is a stock control in the Designer and Toolbox.

## Give it values

```csharp
var chart = new BarChart
{
    Dock = Edges.Fill,
    Title = "Review hours",
    ValueTitle = "Hours",
    Bars =
    [
        new("build", "Build", 8),
        new("test", "Test", 5),
        new("docs", "Docs", 3, Color.Coral),
    ],
};
```

Each row has a unique key, a displayed label and a finite value. Labels may repeat. Supply an
optional `Color`, or leave it out to use the theme palette. A value below zero extends in the
other direction. Zero keeps its category without a painted bar. An empty dataset is supported.

Set `Orientation = Orientation.Horizontal` to read categories down the left instead of along
the bottom. Set the optional `CategoryTitle` and `ValueTitle` to name the axes. Assign a new sequence
to `Bars` to update the chart. The control takes its own snapshot. Keep a row's key across updates
to keep its selection while that bar remains available.

## Edit the running window

Place a BarChart from the Toolbox, then edit its rows in the Inspector. Type a label, a value or a
hex color and the valid value updates as you type. Add or remove rows there, or change the control's
orientation. Undo and Redo restore the chart's data and its generated C# together.

Use [Chart](chart.md) for grouped or stacked comparisons between several series, line and area plots,
or circular charts. It uses the same chart geometry.
