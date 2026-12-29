using System.Text;

namespace SoloDB.Browser;

internal sealed record FileSystemEntrySnapshot(string Name, string Path, bool IsDirectory, long Id, long Length,
    FileImport? Staged = null);
internal enum FileAction { NewDirectory, MoveDirectory, MoveFile, DeleteDirectory, DeleteFile }
internal sealed record FileLinks(string Owner, long Id, string Field, Relation Relation);
internal sealed record Folder(string Path, string? Selected, FileSystemEntrySnapshot[] Entries);
internal sealed record FilePreviewSnapshot(string Path, long Length, string Content, bool IsText,
    byte[]? Media = null, bool Pdf = false, int Part = 0);

internal sealed partial class BrowserSession
{
    public Task<Folder> ListFileSystem(string path, FileLinks? links) =>
        Invoke(() => links == null ? Current.ListFileSystem(path) : Current.ListLinks(links));

    public Task<FilePreviewSnapshot> ReadFile(string path, int part = 0) => Invoke(() => Current.ReadFile(path, part));
    internal static Task<FilePreviewSnapshot> ReadImport(FileImport file, int page) => Task.Run(() =>
    {
        using var stream = File.OpenRead(file.Source);
        return Runtime.PreviewBytes(file.Destination, stream.Length, page, (offset, count) =>
        {
            stream.Position = offset;
            var bytes = new byte[count];
            stream.ReadExactly(bytes);
            return bytes;
        });
    });

    internal Task ChangeFile(FileAction action, string path, string destination) => Invoke(() =>
    {
        var files = Current.Database.FileSystem;
        switch (action)
        {
            case FileAction.NewDirectory: files.GetOrCreateDirAt(destination); break;
            case FileAction.MoveDirectory: files.MoveDirectory(path, destination); break;
            case FileAction.MoveFile: files.MoveFile(path, destination); break;
            case FileAction.DeleteDirectory: files.DeleteDirAt(path); break;
            case FileAction.DeleteFile: files.DeleteFileAt(path); break;
        }
        return true;
    });

    public Task<string> ResolveFileReference(long id, string kind) => Invoke(() => Current.ResolveFileReference(id, kind));

    private sealed partial class Runtime
    {
        internal Folder ListLinks(FileLinks links)
        {
            bool directory = links.Relation.FileColumn == "DirectoryId";
            var header = directory ? "SoloDBDirectoryHeader" : "SoloDBFileHeader";
            using var connection = Database.Connection.Borrow();
            using var command = connection.CreateCommand();
            var length = directory ? "0" : "h.Length";
            command.CommandText = $"SELECT h.FullPath,h.Id,{length} FROM SoloDBFileSystemReference r JOIN {header} h " +
                $"ON h.Id=r.{links.Relation.FileColumn} WHERE r.OwnerCollection=@owner AND r.OwnerId=@id " +
                "AND r.Property=@field ORDER BY h.FullPath";
            command.Parameters.AddWithValue("@owner", links.Owner);
            command.Parameters.AddWithValue("@id", links.Id);
            command.Parameters.AddWithValue("@field", links.Field);
            using var rows = command.ExecuteReader();
            var entries = new List<FileSystemEntrySnapshot>();
            while (rows.Read())
            {
                string path = rows.GetString(0);
                entries.Add(new(path, path, directory, rows.GetInt64(1), rows.GetInt64(2)));
            }
            return new("/", null, entries.ToArray());
        }

        internal Folder ListFileSystem(string path)
        {
            string? selected = null;
            if (Database.FileSystem.TryGetDirAt(path) == null)
            {
                selected = Database.FileSystem.GetAt(path).FullPath;
                path = selected[..Math.Max(1, selected.LastIndexOf('/'))];
            }
            var directories = Database.FileSystem.ListDirectoriesAt(path)
                .Select(directory => new FileSystemEntrySnapshot(
                    directory.Name, directory.FullPath, true, directory.Id, 0L));
            var files = Database.FileSystem.ListFilesAt(path)
                .Select(file => new FileSystemEntrySnapshot(
                    file.Name, file.FullPath, false, file.Id, file.Length));
            var entries = directories.Concat(files)
                .OrderByDescending(entry => entry.IsDirectory)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Name, StringComparer.Ordinal)
                .ToArray();
            return new(path, selected, entries);
        }

        internal FilePreviewSnapshot ReadFile(string path, int part)
        {
            var header = Database.FileSystem.GetAt(path);
            return PreviewBytes(path, header.Length, part, (offset, count) => Database.FileSystem.ReadAt(path, offset, count));
        }

        internal static FilePreviewSnapshot PreviewBytes(string path, long size, int part, Func<long, int, byte[]> read)
        {
            long offset = (long)part * 65536;
            var length = checked((int)Math.Min(size - offset, 65536));
            var content = read(offset, length);
            bool pdf = content.AsSpan().StartsWith("%PDF-"u8);
            if (part == 0 && (pdf ||
                content is [137, 80, 78, 71, ..] or [255, 216, ..]))
            {
                var data = length == size ? content : read(0, checked((int)size));
                return new(path, size, "", false, data, pdf);
            }
            try
            {
                var text = ReadUtf8(content, offset, size, read);
                return new(path, size, text, true, Part: part);
            }
            catch (DecoderFallbackException)
            {
                var hex = Convert.ToHexString(content).Chunk(2).Select(chunk => string.Concat(chunk));
                return new(path, size, string.Join(' ', hex), false, Part: part);
            }
        }

        // A UTF-8 scalar belongs to the page containing its first byte.
        private static string ReadUtf8(byte[] bytes, long offset, long size, Func<long, int, byte[]> read)
        {
            int start = 0;
            if (offset != 0)
                while (start < Math.Min(3, bytes.Length) && (bytes[start] & 0xc0) == 0x80) start++;
            if (offset + bytes.Length < size && bytes.Length > 0)
            {
                int last = bytes.Length - 1;
                while (last > start && (bytes[last] & 0xc0) == 0x80) last--;
                int width = bytes[last] switch { >= 240 => 4, >= 224 => 3, >= 192 => 2, _ => 1 };
                int more = last + width - bytes.Length;
                if (more > 0) bytes = [.. bytes, .. read(offset + bytes.Length, (int)Math.Min(more, size - offset - bytes.Length))];
            }
            return new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
        }

        internal string ResolveFileReference(long id, string kind)
        {
            using var connection = Database.Connection.Borrow();
            var table = kind == "FileReference" ? "SoloDBFileHeader" : "SoloDBDirectoryHeader";
            return connection.QueryFirstOrDefault<string>($"SELECT FullPath FROM {table} WHERE Id=@id", new { id })
                ?? throw new KeyNotFoundException($"Missing {kind} {id}.");
        }
    }
}
