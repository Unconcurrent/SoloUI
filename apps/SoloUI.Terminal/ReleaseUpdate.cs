using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SoloUI.Terminal.Platform.Unix;

namespace SoloUI.Terminal;

internal static partial class ReleaseUpdate
{
    private const int _copyBufferSize = 64 * 1024;
    private const int _maximumPackageBytes = 256 * 1024 * 1024;
    private const int _maximumPayloadBytes = 512 * 1024 * 1024;
    private const string _helper = "/usr/local/libexec/soloterm-system-update";

    internal static int Install(string package)
    {
        string? userHelper = null;
        var release = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        if (release.Parent is { Name: "releases", Parent: { } root } && root.FullName == LinuxUpdates.UserRoot())
        {
            userHelper = LinuxUpdates.HelperPath(root.FullName);
        }
        if (!File.Exists(userHelper ?? _helper))
        {
            return Error("System updates are unavailable. Install the current Linux system release first.");
        }
        try
        {
            using var input = File.OpenRead(package);
            if (input.Length > _maximumPackageBytes) { return Error("The update ZIP is too large."); }
            // Replace the CLI image so the helper can retire this release without exempting a live process.
            if (userHelper is not null) { LinuxUpdateLaunch.EnterUserHelper(userHelper, Path.GetFullPath(package)); }
            else { LinuxUpdateLaunch.EnterHelper(input.SafeFileHandle, _helper); }
            return Error("The updater did not start.");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            return Error(failure.Message);
        }
    }

    internal static bool TryAcquireLaunchLease(out SafeFileHandle? lease)
    {
        lease = null;
        var release = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        if (release.Parent is not { Name: "releases", Parent: { } root } ||
            !release.Name.StartsWith("release.", StringComparison.Ordinal) &&
            !release.Name.StartsWith(".retired.", StringComparison.Ordinal)) { return true; }
        string gate = Path.Combine(release.FullName, ".launch.lock");
        if (!File.Exists(gate)) { return true; }

        try
        {
            var locked = LinuxUpdateLaunch.TrySharedLock(gate);
            if (locked is not null)
            {
                try
                {
                    string? current = new DirectoryInfo(Path.Combine(root.FullName, "current")).ResolveLinkTarget(false)?.FullName;
                    if (string.Equals(current, release.FullName, StringComparison.Ordinal))
                    {
                        lease = locked;
                        return true;
                    }
                }
                finally
                {
                    if (lease is null) { locked.Dispose(); }
                }
            }
            System.Console.Error.WriteLine(
                "SoloTerm is updating or this release has retired. Open SoloTerm again from its installed launcher.");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception)
        {
            System.Console.Error.WriteLine($"SoloTerm could not check the installed release: {failure.Message}");
        }
        return false;
    }

    internal static int Unpack(string destination, string installedVersion)
    {
        try
        {
            using var input = System.Console.OpenStandardInput();
            using var copy = new FileStream(Path.Combine(destination, ".package.zip"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, _copyBufferSize, FileOptions.DeleteOnClose);
            CopyPackage(input, copy);
            copy.Position = 0;
            using var archive = new ZipArchive(copy, ZipArchiveMode.Read);
            var entries = ReadEntries(archive, out var signatures);
            using (var signatureList = signatures.Open())
            {
                if (!Verify(ReadDigest(entries), signatureList)) { return Error("The update ZIP has no trusted signature."); }
            }

            var metadata = entries.Find(static entry => entry.FullName == "release.txt");
            if (metadata is null) { return Error("The update ZIP is missing release.txt."); }
            using var releaseStream = metadata.Open();
            Version release = ReadRelease(releaseStream, metadata.Length);
            if (!TryReadVersion(installedVersion, out var installed))
            {
                return Error("The installed release has an invalid version.");
            }
            if (release <= installed) { return Error("The update must be newer than the installed release."); }
            foreach (var entry in entries)
            {
                if (entry.FullName == "release.txt") { continue; }
                var path = Path.Combine(destination, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
            }
            System.Console.WriteLine(release);
            return 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or
                                        CryptographicException or ArgumentException or NotSupportedException)
        {
            return Error(failure.Message);
        }
    }

    internal static string ReadPublicKey()
    {
        using var source = typeof(ReleaseUpdate).Assembly.GetManifestResourceStream("soloterm.release-public.pem");
        using var reader = new StreamReader(source!, Encoding.ASCII);
        return reader.ReadToEnd();
    }

    internal static void VerifyPackage(string path, Version expected, ReleaseTarget target)
    {
        using var input = File.OpenRead(path);
        if (input.Length > _maximumPackageBytes) { throw new InvalidDataException("The update ZIP is too large."); }
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var entries = ReadEntries(archive, out var signatures);
        using (var signatureList = signatures.Open())
        {
            if (!Verify(ReadDigest(entries), signatureList)) { throw new InvalidDataException("The update ZIP has no trusted signature."); }
        }
        var metadata = entries.Find(static entry => entry.FullName == "release.txt")
            ?? throw new InvalidDataException("The update ZIP is missing release.txt.");
        using var content = metadata.Open();
        if (ReadRelease(content, metadata.Length) != expected)
        {
            throw new InvalidDataException("The signed release version does not match the release listing.");
        }
        string rid = $"linux-{target.Architecture}";
        if (!entries.Exists(entry => entry.FullName == $"payload/{target.Runtime}/{rid}/soloterm") ||
            !entries.Exists(entry => entry.FullName == $"payload/common/{rid}/soloui-pty") ||
            (target.Runtime == "framework-dependent" &&
                !entries.Exists(static entry => entry.FullName == "payload/managed/SoloUI.Terminal.dll")))
        {
            throw new InvalidDataException("The signed release does not contain the installed runtime line.");
        }
    }

    internal static int ReadInitial(string metadata)
    {
        try
        {
            using var releaseStream = File.OpenRead(metadata);
            System.Console.WriteLine(ReadRelease(releaseStream, releaseStream.Length));
            return 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or
                                        ArgumentException or NotSupportedException)
        {
            return Error(failure.Message);
        }
    }

    private static void CopyPackage(Stream input, Stream output)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_copyBufferSize);
        try
        {
            int remaining = _maximumPackageBytes;
            int count;
            while ((count = input.Read(buffer)) != 0)
            {
                if (count > remaining) { throw new InvalidDataException("The update ZIP is too large."); }
                output.Write(buffer.AsSpan(0, count));
                remaining -= count;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static List<ZipArchiveEntry> ReadEntries(ZipArchive archive, out ZipArchiveEntry signatures)
    {
        if (archive.Entries.Count > 4096) { throw new InvalidDataException("The update ZIP has too many files."); }
        ZipArchiveEntry? signatureEntry = null;
        var entries = new List<ZipArchiveEntry>(archive.Entries.Count);
        long remaining = _maximumPayloadBytes;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName == "SIGNATURE.txt")
            {
                if (signatureEntry is not null || entry.Length is <= 0 or > 8192)
                {
                    throw new InvalidDataException("The update ZIP has an invalid signature list.");
                }
                signatureEntry = entry;
                continue;
            }
            if (!IsPackagePath(entry.FullName) || entry.Length > remaining)
            {
                throw new InvalidDataException("The update ZIP has an invalid payload entry.");
            }
            remaining -= entry.Length;
            entries.Add(entry);
        }
        entries.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.FullName, right.FullName));
        for (int index = 1; index < entries.Count; index++)
        {
            if (entries[index - 1].FullName == entries[index].FullName)
            {
                throw new InvalidDataException("The update ZIP has duplicate file paths.");
            }
        }
        signatures = signatureEntry ?? throw new InvalidDataException("The update ZIP is missing SIGNATURE.txt.");
        return entries;
    }

    private static bool IsPackagePath(string path)
    {
        if (path == "release.txt") { return true; }
        if (path.Length > 512 || !path.StartsWith("payload/", StringComparison.Ordinal)) { return false; }
        foreach (var segment in path.Split('/'))
        {
            if (segment is "" or "." or "..") { return false; }
            foreach (char character in segment)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')) { return false; }
            }
        }
        return true;
    }

    private static Version ReadRelease(Stream metadata, long length, string? expectedPlatform = null)
    {
        if (length is <= 0 or > 128)
        {
            throw new InvalidDataException("The package has invalid release metadata.");
        }
        Span<byte> bytes = stackalloc byte[(int)length];
        metadata.ReadExactly(bytes);
        var fields = Encoding.ASCII.GetString(bytes).Split('\n');
        string platform = expectedPlatform ?? (RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "linux-x64",
            Architecture.Arm64 => "linux-arm64",
            _ => throw new NotSupportedException("This Linux architecture does not support system updates.")
        });
        if (fields is not [var target, var version, ""] || !TryReadVersion(version, out var release))
        {
            throw new InvalidDataException("The package has an invalid release version.");
        }
        if (target != platform)
        {
            throw new InvalidDataException("The package targets a different platform.");
        }
        return release;
    }

    private static bool TryReadVersion(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Version? version) =>
        Version.TryParse(text, out version) && version.Build >= 0 && version.Revision < 0 && version.ToString() == text;

    private static bool Verify(ReadOnlySpan<byte> digest, Stream signatures)
    {
        using var signer = ECDsa.Create();
        signer.ImportFromPem(ReadPublicKey());
        using var reader = new StreamReader(signatures, Encoding.ASCII);
        Span<byte> signature = stackalloc byte[72];
        while (reader.ReadLine() is { } line)
        {
            if (!Convert.TryFromBase64String(line, signature, out int length) || length < 8) { continue; }
            try
            {
                if (signer.VerifyHash(digest, signature[..length], DSASignatureFormat.Rfc3279DerSequence)) { return true; }
            }
            catch (CryptographicException) { /* A malformed line may precede a valid signature. */ }
        }
        return false;
    }

    private static byte[] ReadDigest(List<ZipArchiveEntry> entries)
    {
        using var digest = CreateDigest();
        var buffer = ArrayPool<byte>.Shared.Rent(_copyBufferSize);
        try
        {
            foreach (var entry in entries)
            {
                using var content = entry.Open();
                AppendEntry(digest, buffer, entry.FullName, entry.Length, content);
            }
            return digest.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static IncrementalHash CreateDigest()
    {
        var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData("SoloTerm release 1\0"u8);
        return digest;
    }

    private static void AppendEntry(IncrementalHash digest, byte[] buffer, string path, long length, Stream content)
    {
        Span<byte> size = stackalloc byte[8];
        byte[] name = Encoding.ASCII.GetBytes(path);
        BinaryPrimitives.WriteInt32BigEndian(size, name.Length);
        digest.AppendData(size[..4]);
        digest.AppendData(name);
        BinaryPrimitives.WriteInt64BigEndian(size, length);
        digest.AppendData(size);
        long remaining = length;
        int count;
        while ((count = content.Read(buffer)) != 0)
        {
            if (count > remaining) { throw new InvalidDataException("A package file length disagrees with its data."); }
            digest.AppendData(buffer.AsSpan(0, count));
            remaining -= count;
        }
        if (remaining != 0) { throw new InvalidDataException("A package file is truncated."); }
    }

    private static int Error(string message)
    {
        System.Console.Error.WriteLine($"soloterm update: {message}");
        return 1;
    }
}
