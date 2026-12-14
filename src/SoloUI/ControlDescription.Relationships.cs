using System.Drawing;

namespace SoloUI;

internal readonly record struct RecordColumn(object Owner, int Membership, object? Binding);

internal interface IControlTable : IControlRecords
{
    int ColumnCount { get; }
    int ColumnRevision { get; }
    int ContentVersion { get; }
    RecordColumn ColumnAt(int index);
    int IndexOfColumn(RecordColumn column);
    ControlDescription DescribeColumn(RecordColumn column);
    ControlDescription DescribeCell(long key, RecordColumn column);
    RecordColumn? HitColumn(PointF point);
}

internal readonly record struct RecordDisclosure(int Membership, long? Parent, int Level,
    int ChildCount, int ChildRevision, bool Expanded, bool CanExpand, bool CanCollapse);

internal interface IControlOutline : IControlRecords
{
    RecordDisclosure Disclosure(long key);
    long DisclosedKey(long key, int index);
    bool SetDisclosed(long key, int membership, bool expanded);
}
