namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsServices
{
    internal const uint UnicodeText = 13;

    public ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken = default)
    {
        var request = new ClipboardRead(platform.ServiceWindow, cancellationToken);
        platform.Enqueue(request);
        return request.Completion;
    }

    public Result<ClipboardUnavailableException> SetClipboardText(string text) =>
        SetClipboardText(platform.ServiceWindow, text, new ClipboardWriter());

    internal static Result<ClipboardUnavailableException> SetClipboardText<T>(nint owner, string text, T clipboard)
        where T : IClipboardWriter
    {
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return new(new ClipboardUnavailableException("Windows clipboard text cannot contain a null character."));
        }

        var memory = clipboard.Allocate(NormalizeClipboardLines(text));
        if (memory == 0)
        {
            return new(new ClipboardUnavailableException("Windows could not allocate clipboard storage."));
        }

        try
        {
            if (!clipboard.Open(owner))
            {
                return new(new ClipboardUnavailableException("Windows could not open the clipboard."));
            }

            try
            {
                if (!clipboard.Empty() || !clipboard.Publish(memory))
                {
                    return new(new ClipboardUnavailableException("Windows refused clipboard text."));
                }

                memory = 0; // Ownership passed to the system.
                return default;
            }
            finally
            {
                clipboard.Close();
            }
        }
        finally
        {
            if (memory != 0)
            {
                clipboard.Free(memory);
            }
        }
    }

    private static string NormalizeClipboardLines(string text)
    {
        var extra = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if ((text[index] == '\r' && (index + 1 == text.Length || text[index + 1] != '\n')) ||
                (text[index] == '\n' && (index == 0 || text[index - 1] != '\r')))
            {
                extra++;
            }
        }

        return extra == 0 ? text : string.Create(checked(text.Length + extra), text, static (output, input) =>
        {
            var outputIndex = 0;
            for (var index = 0; index < input.Length; index++)
            {
                var value = input[index];
                if (value == '\n' && (index == 0 || input[index - 1] != '\r'))
                {
                    output[outputIndex++] = '\r';
                }

                output[outputIndex++] = value;
                if (value == '\r' && (index + 1 == input.Length || input[index + 1] != '\n'))
                {
                    output[outputIndex++] = '\n';
                }
            }
        });
    }

    internal interface IClipboardWriter
    {
        nint Allocate(string text);
        bool Open(nint window);
        bool Empty();
        bool Publish(nint memory);
        void Close();
        void Free(nint memory);
    }

    private readonly struct ClipboardWriter : IClipboardWriter
    {
        public nint Allocate(string text) => AllocateText(text);
        public bool Open(nint window) => Win32.OpenClipboard(window) != 0;
        public bool Empty() => Win32.EmptyClipboard() != 0;
        public bool Publish(nint memory) => Win32.SetClipboardData(UnicodeText, memory) != 0;
        public void Close() => _ = Win32.CloseClipboard();
        public void Free(nint memory) => _ = Win32.GlobalFree(memory);
    }

    internal static unsafe nint AllocateText(string text)
    {
        var memory = Win32.GlobalAlloc(2, checked(((nuint)text.Length + 1) * 2));
        var data = memory == 0 ? 0 : Win32.GlobalLock(memory);
        if (data == 0)
        {
            _ = Win32.GlobalFree(memory);
            return 0;
        }

        var span = new Span<char>((void*)data, text.Length + 1);
        text.AsSpan().CopyTo(span);
        span[^1] = '\0';
        _ = Win32.GlobalUnlock(memory);
        return memory;
    }

    internal static unsafe string? ReadText(nint memory)
    {
        var bytes = Win32.GlobalSize(memory);
        if (bytes < 2 || bytes / 2 > int.MaxValue)
        {
            return null;
        }

        var data = Win32.GlobalLock(memory);
        if (data == 0)
        {
            return null;
        }

        try
        {
            var source = new ReadOnlySpan<char>((void*)data, (int)(bytes / 2));
            return DecodeClipboardText(source);
        }
        finally
        {
            _ = Win32.GlobalUnlock(memory);
        }
    }

    internal static string? DecodeClipboardText(ReadOnlySpan<char> text)
    {
        var terminator = text.IndexOf('\0');
        return terminator < 0 ? null : new string(text[..terminator]);
    }

    private sealed class ClipboardRead(nint window, CancellationToken token) : WindowsPlatform.NativeOperation
    {
        private readonly TaskCompletionSource<Result<string, Exception>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ValueTask<Result<string, Exception>> Completion => new(_completion.Task);
        internal override bool CanRun => !token.IsCancellationRequested;

        internal override void Run()
        {
            if (Win32.OpenClipboard(window) == 0)
            {
                _completion.SetResult(new(new ClipboardUnavailableException("Windows could not open the clipboard.")));
                return;
            }

            Result<string, Exception> result;
            try
            {
                if (Win32.IsClipboardFormatAvailable(UnicodeText) == 0)
                {
                    result = new(string.Empty);
                }
                else
                {
                    var memory = Win32.GetClipboardData(UnicodeText);
                    result = memory != 0 && ReadText(memory) is { } text ? new(text)
                        : new(new ClipboardUnavailableException("Windows could not read clipboard text."));
                }
            }
            finally
            {
                _ = Win32.CloseClipboard();
            }

            _completion.SetResult(result);
        }

        internal override void CancelPending() => _completion.TrySetResult(new(new OperationCanceledException(token)));
        internal override void CancelActive()
        {
        }
    }
}
