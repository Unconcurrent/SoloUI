namespace SoloUI;

public sealed partial class Application
{
    private const string _pdfPreviewLeaseSuffix = ".lease";
    private List<(string Directory, FileStream Lease)>? _pdfPreviews;

    internal async ValueTask<Result<string, Exception>> StagePdfPreviewAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        VerifyRunningAccess();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string root = PdfPreviewRoot();
            Directory.CreateDirectory(root);
            string directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
            // The marker exists before the preview can be given to a reader. Only its writer holds the lease.
            var lease = File.Open(directory + _pdfPreviewLeaseSuffix, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            (_pdfPreviews ??= []).Add((directory, lease));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "preview.pdf");
            await File.WriteAllBytesAsync(path, bytes, cancellationToken);
            return new(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new(error);
        }
    }

    private void RetirePdfPreviews()
    {
        if (_pdfPreviews is not { } previews) { return; }
        _pdfPreviews = null;
        // Keep preview files through the application lifetime. The registered reader can open them after launch returns.
        foreach (var (directory, lease) in previews)
        {
            lease.Dispose();
            TryRetirePdfPreview(directory, directory + _pdfPreviewLeaseSuffix);
        }
    }

    private static void RetryRetiredPdfPreviews()
    {
        if (OperatingSystem.IsBrowser()) { return; }
        try
        {
            string root = PdfPreviewRoot();
            foreach (string marker in Directory.EnumerateFiles(root, "*" + _pdfPreviewLeaseSuffix))
            {
                string name = Path.GetFileNameWithoutExtension(marker);
                if (Guid.TryParseExact(name, "N", out _)) { TryRetirePdfPreview(Path.Combine(root, name), marker); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void TryRetirePdfPreview(string directory, string marker)
    {
        try
        {
            using (File.Open(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // If an external reader still prevents deletion, leave the marker for a later startup.
                if (!TryRemovePdfPreview(directory)) { return; }
            }
            File.Delete(marker);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool TryRemovePdfPreview(string directory)
    {
        try
        {
            File.Delete(Path.Combine(directory, "preview.pdf"));
            Directory.Delete(directory);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string PdfPreviewRoot() => Path.Combine(Path.GetTempPath(), "SoloUI.PdfPreviews");
}
