using System.IO.Compression;

namespace SoloUI.Terminal;

internal static partial class ReleaseUpdate
{
    internal static void VerifyMacPackage(string path, Version expected, ReleaseTarget target, string destination)
    {
        using var input = File.OpenRead(path);
        if (input.Length > _maximumPackageBytes) { throw new InvalidDataException("The update ZIP is too large."); }
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var entries = ReadEntries(archive, out var signatures);
        using (var signatureList = signatures.Open())
        {
            if (!Verify(ReadDigest(entries), signatureList)) { throw new InvalidDataException("The update ZIP has no trusted signature."); }
        }
        string rid = $"osx-{target.Architecture}";
        var metadata = entries.Find(static entry => entry.FullName == "release.txt")
            ?? throw new InvalidDataException("The update ZIP is missing release.txt.");
        using var content = metadata.Open();
        if (ReadRelease(content, metadata.Length, rid) != expected)
        {
            throw new InvalidDataException("The signed release version does not match the release listing.");
        }
        var package = entries.Find(entry => entry.FullName == $"payload/installer/{rid}/SoloTerm.pkg");
        var detached = entries.Find(entry => entry.FullName == $"payload/installer/{rid}/SoloTerm.pkg.sig");
        if (entries.Count != 3 || package is null || detached is null || detached.Length is < 8 or > 72)
        {
            throw new InvalidDataException("The signed update does not contain the expected macOS installer.");
        }
        package.ExtractToFile(destination);
        detached.ExtractToFile(destination + ".sig");
        using var signer = System.Security.Cryptography.ECDsa.Create();
        signer.ImportFromPem(ReadPublicKey());
        using var installer = File.OpenRead(destination);
        if (!signer.VerifyData(installer, File.ReadAllBytes(destination + ".sig"),
            System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence))
        {
            throw new InvalidDataException("The macOS installer has no trusted activation signature.");
        }
    }
}
