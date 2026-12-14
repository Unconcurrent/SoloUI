namespace SoloUI.Visuals;

public partial class Text
{
    internal bool CollectPdfLineBreaks(PreparationContext context, List<int> cuts)
    {
        if (Scrollable || ScrollOffset != System.Drawing.PointF.Empty) { return false; }
        Prepare(context);
        try
        {
            var layout = _prepared.Value;
            var lines = layout.Lines;
            var origin = Placement(layout);
            if (origin.Y < _bounds.Top || origin.Y + layout.Height > _bounds.Bottom + 1 / context.Scale)
            {
                return false;
            }
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.IsTrimmed) { return false; }
                if (i + 1 < lines.Length)
                {
                    double bottom = (origin.Y + line.Y + line.Height) * context.Scale;
                    cuts.Add(checked((int)(context.PaintOrigin.Y + Math.Round(bottom, MidpointRounding.AwayFromZero))));
                }
            }
            _rowBatch?.Complete();
            return true;
        }
        finally { ReleasePreparation(); }
    }
}
