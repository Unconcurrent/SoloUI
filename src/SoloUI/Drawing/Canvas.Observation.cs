namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    private Export.PdfPageCapture? _pdfObservation;
    private Export.PageCapture? _descriptionObservation;
    private Export.PageCapture? _paintObservation;

    internal Export.PdfPageCapture? PdfObservation
    {
        get => _pdfObservation;
        set { _pdfObservation = value; UpdatePaintObservation(); }
    }

    internal Export.PageCapture? DescriptionObservation
    {
        get => _descriptionObservation;
        set
        {
            if (ReferenceEquals(_descriptionObservation, value)) { return; }
            _descriptionObservation = value;
            UpdatePaintObservation();
        }
    }

    // The ordinary path retains the existing nullable export-observation gate.
    internal Export.PageCapture? ExportTarget => ExportCapture ??
        (_paintObservation is { IsRecording: true } active ? active : null);

    private void UpdatePaintObservation() => _paintObservation = (_descriptionObservation, _pdfObservation) switch
    {
        ({ } description, { } pdf) => new Export.PaintObservationPair(description, pdf),
        ({ } description, null) => description,
        (null, { } pdf) => pdf,
        _ => null,
    };
}
