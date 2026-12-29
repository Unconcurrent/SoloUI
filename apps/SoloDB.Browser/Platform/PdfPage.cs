using System.Runtime.InteropServices;
using SoloUI.Drawing;

namespace SoloDB.Browser;

/// <summary>One independently owned preview, rendered off the dispatcher. PDFium serializes all calls.</summary>
internal sealed partial record PdfPage(Bitmap Image, int Count)
{
    private static readonly Lock _gate = new();

    internal static unsafe PdfPage Render(byte[] bytes, int index)
    {
        lock (_gate)
        {
            FPDF_InitLibrary();
            try
            {
                fixed (byte* data = bytes)
                {
                    nint document = FPDF_LoadMemDocument64((nint)data, (nuint)bytes.Length, 0);
                    if (document == 0) throw new IOException("Cannot open this PDF. Export the file if it requires a password.");
                    try { return Read(document, index); }
                    finally { FPDF_CloseDocument(document); }
                }
            }
            finally { FPDF_DestroyLibrary(); }
        }
    }

    private static unsafe PdfPage Read(nint document, int index)
    {
        int count = FPDF_GetPageCount(document);
        if ((uint)index >= count) throw new IOException("This PDF has no such page.");
        nint page = FPDF_LoadPage(document, index);
        if (page == 0) throw new IOException($"Cannot read PDF page {index + 1}.");
        try
        {
            float w = FPDF_GetPageWidthF(page), h = FPDF_GetPageHeightF(page);
            if (!(w > 0 && h > 0 && float.IsFinite(w + h))) throw new IOException("Invalid PDF page size.");
            float scale = MathF.Min(2.5f, 2800f / Math.Max(w, h));
            int width = Math.Max(1, (int)(w * scale)), height = Math.Max(1, (int)(h * scale));
            var pixels = new byte[width * height * 4];
            Array.Fill(pixels, (byte)255);
            fixed (byte* buffer = pixels)
            {
                const int bgra = 4, annotations = 1;
                nint bitmap = FPDFBitmap_CreateEx(width, height, bgra, (nint)buffer, width * 4);
                if (bitmap == 0) throw new IOException("Could not allocate a PDF page.");
                try { FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, annotations); }
                finally { FPDFBitmap_Destroy(bitmap); }
            }
            return new(new Bitmap(width, height, pixels), count);
        }
        finally { FPDF_ClosePage(page); }
    }

    [LibraryImport("pdfium")]
    private static partial void FPDF_InitLibrary();
    [LibraryImport("pdfium")]
    private static partial void FPDF_DestroyLibrary();
    [LibraryImport("pdfium")]
    private static partial nint FPDF_LoadMemDocument64(nint data, nuint size, nint password);
    [LibraryImport("pdfium")]
    private static partial void FPDF_CloseDocument(nint document);
    [LibraryImport("pdfium")]
    private static partial int FPDF_GetPageCount(nint document);
    [LibraryImport("pdfium")]
    private static partial nint FPDF_LoadPage(nint document, int index);
    [LibraryImport("pdfium")]
    private static partial void FPDF_ClosePage(nint page);
    [LibraryImport("pdfium")]
    private static partial float FPDF_GetPageWidthF(nint page);
    [LibraryImport("pdfium")]
    private static partial float FPDF_GetPageHeightF(nint page);
    [LibraryImport("pdfium")]
    private static partial nint FPDFBitmap_CreateEx(int width, int height, int format, nint pixels, int stride);
    [LibraryImport("pdfium")]
    private static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport("pdfium")]
    private static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int w, int h, int rotation, int flags);
}
