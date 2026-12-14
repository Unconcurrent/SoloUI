namespace SoloUI.Terminal.Platform.Unix;

internal sealed class XdgTerminalPreference(string path)
{
    private static ReadOnlySpan<byte> Marker => "# Sologub's Terminal preference"u8;
    private static ReadOnlySpan<byte> TerminalId => "soloterm.desktop"u8;
    private static ReadOnlySpan<byte> Prefix => "# Sologub's Terminal preference\nsoloterm.desktop\n"u8;

    internal byte[]? Read()
    {
        try { return File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal byte[] Select(byte[]? original)
    {
        var retained = WithoutOwnedEntries(original ?? []);
        var updated = new byte[retained.Length + Prefix.Length];
        int bom = BomLength(retained);
        retained.AsSpan(0, bom).CopyTo(updated);
        Prefix.CopyTo(updated.AsSpan(bom));
        retained.AsSpan(bom).CopyTo(updated.AsSpan(bom + Prefix.Length));
        Publish(updated);
        return updated;
    }

    internal void Remove()
    {
        if (Read() is not { } current) { return; }
        var retained = WithoutOwnedEntries(current);
        if (retained.Length != current.Length) { Publish(retained); }
    }

    internal void UndoSelection(byte[]? original, byte[] updated)
    {
        if (Read() is not { } current) { return; }
        if (current.AsSpan().SequenceEqual(updated))
        {
            if (original is null) { File.Delete(path); }
            else { Publish(original); }
            return;
        }

        // An external save can displace the pending choice. Keep the current file minus the owned entry.
        var retained = WithoutOwnedEntries(current);
        if (retained.Length != current.Length) { Publish(retained); }
    }

    private static byte[] WithoutOwnedEntries(byte[] original)
    {
        int retainedFrom = 0;
        using var retained = new MemoryStream();
        for (int line = BomLength(original); line < original.Length;)
        {
            int next = AfterLine(original, line);
            if (LineMatches(original.AsSpan(line, next - line), Marker) && next < original.Length)
            {
                int after = AfterLine(original, next);
                if (LineMatches(original.AsSpan(next, after - next), TerminalId))
                {
                    retained.Write(original.AsSpan(retainedFrom, line - retainedFrom));
                    retainedFrom = after;
                    next = after;
                }
            }
            line = next;
        }
        if (retainedFrom == 0) { return original; }
        retained.Write(original.AsSpan(retainedFrom));
        return retained.ToArray();
    }

    private static int BomLength(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith(System.Text.Encoding.UTF8.Preamble) ? System.Text.Encoding.UTF8.Preamble.Length : 0;

    private static int AfterLine(ReadOnlySpan<byte> bytes, int start)
    {
        int relativeEnd = bytes[start..].IndexOf((byte)'\n');
        return relativeEnd < 0 ? bytes.Length : start + relativeEnd + 1;
    }

    private static bool LineMatches(ReadOnlySpan<byte> line, ReadOnlySpan<byte> value)
    {
        if (line[^1] == '\n') { line = line[..^1]; }
        if (!line.IsEmpty && line[^1] == '\r') { line = line[..^1]; }
        return line.SequenceEqual(value);
    }

    private void Publish(byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string pending = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(pending, bytes);
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
