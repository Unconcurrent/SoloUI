using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Only the UI-thread poll touches this descriptor. Each ready pass is bounded
// so a large clipboard or drag never monopolizes native input and frame turns.
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxPipeTransfer : IDisposable
{
    private static readonly UTF8Encoding _utf8 = new(false, true);
    private const int _nonBlocking = 0x800;
    private const int _closeOnExec = 0x80000;
    private const int _getFlags = 3;
    private const int _setFlags = 4;
    private readonly TimeProvider _time;
    private readonly bool _writing;
    private readonly TaskCompletionSource<Result<string, ClipboardUnavailableException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[] _bytes;
    private int _length;
    private int _position;
    private int _descriptor;

    private LinuxPipeTransfer(int descriptor, TimeProvider time, byte[]? outgoing)
    {
        _descriptor = descriptor;
        _time = time;
        _writing = outgoing is not null;
        _bytes = outgoing ?? new byte[8192];
        _length = outgoing?.Length ?? 0;
        Deadline = (long)Int128.Min(long.MaxValue, (Int128)time.GetTimestamp() + (Int128)time.TimestampFrequency * 30);
    }

    internal int Descriptor => _descriptor;

    internal short Events => _writing ? (short)4 : (short)1;

    internal long Deadline { get; }

    internal bool Finished { get; private set; }

    internal ValueTask<Result<string, ClipboardUnavailableException>> Completion => new(_completion.Task);

    internal static Result<(LinuxPipeTransfer Transfer, int Writer), ClipboardUnavailableException> CreateRead(TimeProvider time)
    {
        int* descriptors = stackalloc int[2];
        if (LinuxPipeNative.Create(descriptors, _closeOnExec) < 0)
        {
            return new(Failure(Marshal.GetLastPInvokeError()));
        }

        bool transferred = false;
        try
        {
            int error = NonBlocking(descriptors[0]);
            if (error != 0)
            {
                return new(Failure(error));
            }

            var transfer = new LinuxPipeTransfer(descriptors[0], time, null);
            transferred = true;
            return new((transfer, descriptors[1]));
        }
        finally
        {
            if (!transferred)
            {
                _ = LinuxPollNative.Close(descriptors[0]);
                _ = LinuxPollNative.Close(descriptors[1]);
            }
        }
    }

    // Takes ownership of the compositor-provided descriptor even on failure.
    internal static Result<LinuxPipeTransfer, ClipboardUnavailableException> CreateWrite(
        int descriptor, TimeProvider time, byte[] outgoing)
    {
        bool transferred = false;
        try
        {
            int error = NonBlocking(descriptor);
            if (error != 0)
            {
                return new(Failure(error));
            }

            var transfer = new LinuxPipeTransfer(descriptor, time, outgoing);
            transferred = true;
            return new(transfer);
        }
        finally
        {
            if (!transferred)
            {
                _ = LinuxPollNative.Close(descriptor);
            }
        }
    }

    internal void Ready(short events)
    {
        if (Finished)
        {
            return;
        }

        if (_time.GetTimestamp() >= Deadline)
        {
            Finish(new(new ClipboardUnavailableException("The native data transfer timed out.")));
            return;
        }

        // POLLHUP still leaves readable pipe bytes; read to EOF before treating
        // it as completion. An invalid descriptor or failed writer cannot drain.
        if ((events & (8 | 32)) != 0 || (_writing && (events & 16) != 0))
        {
            Finish(new(new ClipboardUnavailableException("The native data transfer disconnected.")));
            return;
        }

        if ((events & (Events | 16)) == 0)
        {
            return;
        }

        DrainReady();
    }

    private void DrainReady()
    {
        int budget = 65536;
        while (budget > 0 && !Finished)
        {
            if (!_writing && _length == _bytes.Length)
            {
                if (_bytes.Length > int.MaxValue / 2)
                {
                    Finish(new(new ClipboardUnavailableException("The native data exceeds the supported string size.")));
                    return;
                }

                Array.Resize(ref _bytes, _bytes.Length * 2);
            }

            int available = _writing ? _length - _position : _bytes.Length - _length;
            int count = Math.Min(budget, available);
            if (_writing && count == 0)
            {
                Finish(new(string.Empty));
                return;
            }

            nint result;
            fixed (byte* bytes = _bytes)
            {
                result = _writing ? LinuxPollNative.Write(_descriptor, bytes + _position, (nuint)count)
                    : LinuxPollNative.Read(_descriptor, bytes + _length, (nuint)count);
            }

            if (result < 0)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error == 4)
                {
                    budget--; // Interruption also consumes this turn's bounded work.
                    continue;
                }

                if (error != 11)
                {
                    Finish(new(Failure(error)));
                }

                return;
            }

            if (result == 0)
            {
                Finish(_writing ? new(new ClipboardUnavailableException("The data pipe stopped accepting bytes."))
                    : DecodeReceivedText());
                return;
            }

            int consumed = checked((int)result);
            if (_writing)
            {
                _position += consumed;
                if (_position == _length)
                {
                    Finish(new(string.Empty));
                }
            }
            else
            {
                _length += consumed;
            }

            budget -= consumed;
        }
    }

    private Result<string, ClipboardUnavailableException> DecodeReceivedText()
    {
        try
        {
            return new(_utf8.GetString(_bytes, 0, _length));
        }
        catch (DecoderFallbackException)
        {
            return new(new ClipboardUnavailableException("The native source did not provide valid UTF-8 text."));
        }
    }

    public void Dispose()
    {
        if (!Finished)
        {
            Finish(new(new ClipboardUnavailableException("The native data transfer ended before completion.")));
        }
    }

    private void Finish(Result<string, ClipboardUnavailableException> result)
    {
        Finished = true;
        int descriptor = _descriptor;
        _descriptor = -1;
        _ = LinuxPollNative.Close(descriptor);
        _bytes = [];
        _completion.SetResult(result);
    }

    private static int NonBlocking(int descriptor)
    {
        int flags = LinuxPipeNative.Control(descriptor, _getFlags, 0);
        if (flags < 0 || LinuxPipeNative.Control(descriptor, _setFlags, flags | _nonBlocking) < 0)
        {
            return Marshal.GetLastPInvokeError();
        }

        return 0;
    }

    private static ClipboardUnavailableException Failure(int error) =>
        new("The native data pipe failed with error " + error + ".");
}
