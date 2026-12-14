using System.Text;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser
{
    internal Action<string>? WorkingDirectoryChanged { get; set; }

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static string ReadDirectoryPayload(ReadOnlySpan<byte> value)
    {
        try { return _strictUtf8.GetString(value); }
        catch (DecoderFallbackException) { return string.Empty; }
    }
}
