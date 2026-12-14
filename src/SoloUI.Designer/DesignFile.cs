using System.Text;

namespace SoloUI.Designer;

internal sealed class DesignFile
{
    private readonly DesignDocument _document;
    private readonly PartialWriter _writer;
    private readonly Action<WrittenSource>? _writeSource;

    internal DesignFile(DesignDocument document, PartialWriter writer, Action<WrittenSource>? writeSource = null)
    {
        _document = document;
        _writer = writer;
        _writeSource = writeSource;
        // The authored state survives a showing. The designer never reads the previous partial from disk.
        document.LastOutput ??= writer.Write(document);
    }

    internal bool WriteChanged()
    {
        List<WrittenStatement>? statements = _writeSource is null ? null : [];
        string output = _writer.Write(_document, statements);
        if (string.Equals(output, _document.LastOutput, StringComparison.Ordinal))
        {
            return false;
        }

        if (_writeSource is { } write)
        {
            write(new(output, statements!.ToArray()));
            _document.LastOutput = output;
            return true;
        }

        string destination = Path.GetFullPath(_document.SourcePath);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, destination, overwrite: true);
            _document.LastOutput = output;
            return true;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal bool HasLiveSink => _writeSource is not null;
}
