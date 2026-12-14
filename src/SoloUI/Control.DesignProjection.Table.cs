using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        internal DesignMoveGeometry? BuildTableFirstColumn(TableView table)
        {
            if (!table.CanProjectFirstAutoColumn || table._settledDock != Edges.Top ||
                FindBoundary(table, toolboxReflow: true) is not Panel { Surface: { } surface } boundary ||
                table.Parent != boundary) { return null; }
            _firstColumnTable = table;
            try { return BuildLayout(table, table.Location, null, rebaseAnchor: false, boundary, surface); }
            finally { _firstColumnTable = null; }
        }

    }
}
