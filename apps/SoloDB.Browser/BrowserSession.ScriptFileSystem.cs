using System.Text.Json;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        internal string FileSystemCall(string method, string json, long contextId)
        {
            var fileSystem = ResolveDatabase(contextId).FileSystem;
            using var arguments = JsonDocument.Parse(json);
            var args = arguments.RootElement;
            string Text(int i) => args[i].GetString() ?? throw new ArgumentException("Expected text.");
            string path = Text(0);
            switch (method)
            {
                case "Exists": return fileSystem.Exists(path) ? "true" : "false";
                case "TryGetAt":
                    return JsonOutput.MaybeFile(fileSystem.TryGetAt(path));
                case "GetAt": return JsonOutput.FileHeader(fileSystem.GetAt(path));
                case "TryGetDirAt": return JsonOutput.MaybeDirectory(fileSystem.TryGetDirAt(path));
                case "GetDirAt": return JsonOutput.DirectoryHeader(fileSystem.GetDirAt(path));
                case "GetOrCreateAt": return JsonOutput.FileHeader(fileSystem.GetOrCreateAt(path));
                case "GetOrCreateDirAt": return JsonOutput.DirectoryHeader(fileSystem.GetOrCreateDirAt(path));
                case "ListFilesAt": return JsonOutput.FileHeaders(fileSystem.ListFilesAt(path));
                case "ListDirectoriesAt": return JsonOutput.DirectoryHeaders(fileSystem.ListDirectoriesAt(path));
                case "ReadAt":
                    return JsonOutput.Quote(Convert.ToBase64String(fileSystem.ReadAt(path, ReadInt64(args[1]), args[2].GetInt32())));
                case "WriteAt": return WriteAt(fileSystem, args);
                case "DeleteFileAt": return fileSystem.DeleteFileAt(path) ? "true" : "false";
                case "DeleteDirAt": return fileSystem.DeleteDirAt(path) ? "true" : "false";
                case "MoveFile": fileSystem.MoveFile(path, Text(1)); break;
                case "MoveReplaceFile": fileSystem.MoveReplaceFile(path, Text(1)); break;
                case "MoveDirectory": fileSystem.MoveDirectory(path, Text(1)); break;
                default: return Metadata(fileSystem, method, path, Text);
            }
            return "null";
        }

        private static string Metadata(SoloDatabase.IFileSystem fileSystem, string method, string path, Func<int, string> text)
        {
            switch (method)
            {
                case "SetMetadata": fileSystem.SetMetadata(path, text(1), text(2)); break;
                case "DeleteMetadata": fileSystem.DeleteMetadata(path, text(1)); break;
                case "SetDirectoryMetadata": fileSystem.SetDirectoryMetadata(path, text(1), text(2)); break;
                case "DeleteDirectoryMetadata": fileSystem.DeleteDirectoryMetadata(path, text(1)); break;
                default: throw new MissingMethodException($"ISoloDB.FileSystem does not define '{method}'.");
            }
            return "null";
        }

        private static string WriteAt(SoloDatabase.IFileSystem fileSystem, JsonElement args)
        {
            var path = args[0].GetString()!;
            var offset = ReadInt64(args[1]);
            var bytes = ReadBytes(args[2]);
            var create = args.GetArrayLength() < 4 || args[3].GetBoolean();
            fileSystem.WriteAt(path, offset, bytes, create);
            return "null";
        }

        private static byte[] ReadBytes(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("$__bytes", out var bytes))
                return bytes.EnumerateArray().Select(item => item.GetByte()).ToArray();
            if (value.ValueKind == JsonValueKind.String) return Convert.FromBase64String(value.GetString()!);
            if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().Select(item => item.GetByte()).ToArray();
            throw new ArgumentException("Byte data must be a base64 string or Uint8Array.");
        }

    }
}
