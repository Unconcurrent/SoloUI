using System.Buffers.Binary;
using OneFont;

namespace SoloUI.Export;

internal static class ExportFont
{
    internal static bool CanEmbedStaticTrueType(FontFace face)
    {
        var file = face.SourceFile.Span;
        var os2 = face.GetTable("OS/2").Span;
        int embedding = os2.Length >= 10 ? BinaryPrimitives.ReadUInt16BigEndian(os2[8..]) : -1;
        return file.Length >= 4 && BinaryPrimitives.ReadInt32BigEndian(file) == 0x10000 &&
            face.HasTable("glyf") && !face.HasTable("fvar") && embedding >= 0 && (embedding & 0x202) == 0;
    }
}
