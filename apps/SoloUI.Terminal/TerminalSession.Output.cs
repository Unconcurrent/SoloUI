using System.Buffers;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal;

internal sealed partial class TerminalSession
{
    private sealed class OutputQueue : IDisposable
    {
        private const int _slots = 4;
        private const int _readSize = 16 * 1024;
        private readonly TerminalSession _session;
        private readonly Dispatcher _dispatcher;
        private readonly TerminalControl _terminal;
        private readonly Action _drain;
        private readonly SemaphoreSlim _space = new(_slots, _slots);
        private readonly object _gate = new();
        private readonly byte[] _buffer = new byte[_slots * _readSize];
        private readonly int[] _lengths = new int[_slots];
        private int _nextRead;
        private int _ready;
        private bool _posted;
        private bool _retired;
        private bool _accepting = true;
        private Action? _afterDrain;

        internal OutputQueue(TerminalSession session, Dispatcher dispatcher, TerminalControl terminal)
        {
            _session = session;
            _dispatcher = dispatcher;
            _terminal = terminal;
            _drain = Drain;
        }

        internal async Task ReadAsync(Stream stream, CancellationToken closing)
        {
            try
            {
                for (int slot = 0; ; slot = NextSlot(slot))
                {
                    await _space.WaitAsync(closing).ConfigureAwait(false);
                    int length = 0;
                    try
                    {
                        length = await stream.ReadAsync(_buffer.AsMemory(slot * _readSize, _readSize), CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    finally { if (length == 0) { _space.Release(); } }
                    if (length == 0) { return; }
                    closing.ThrowIfCancellationRequested();
                    if (!Admit(slot, length))
                    {
                        _space.Release();
                        return;
                    }
                }
            }
            finally
            {
                // Reclaim all leases before reporting EOF or a stream error to the UI.
                for (int slot = 0; slot < _slots; slot++) { await _space.WaitAsync(closing).ConfigureAwait(false); }
            }
        }

        internal static async Task DiscardAsync(Stream stream)
        {
            // ConPTY close can wait for output to drain even after the pane has retired.
            byte[] buffer = ArrayPool<byte>.Shared.Rent(_readSize);
            try
            {
                while (await stream.ReadAsync(buffer.AsMemory(0, _readSize)).ConfigureAwait(false) != 0) { }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }

        private bool Admit(int slot, int length)
        {
            lock (_gate)
            {
                if (!_accepting) { return false; }
                _lengths[slot] = length;
                _ready++;
                if (_posted) { return true; }
                _posted = true;
            }
            _dispatcher.Post(_drain);
            return true;
        }

        internal void StopAccepting(Action afterDrain)
        {
            lock (_gate)
            {
                _accepting = false;
                _afterDrain = afterDrain;
                if (_posted) { return; }
                _posted = true;
            }
            _dispatcher.Post(_drain);
        }

        private void Drain()
        {
            int budget;
            lock (_gate) { budget = _ready; }
            try
            {
                // Take only the bytes already ready at entry so output cannot starve input or paint.
                for (int i = 0; i < budget && !_session._closed; i++) { ApplyNext(); }
            }
            finally
            {
                bool more;
                Action? afterDrain = null;
                lock (_gate)
                {
                    more = _ready != 0 && !_session._closed;
                    _posted = more;
                    if (!more)
                    {
                        afterDrain = _afterDrain;
                        _afterDrain = null;
                    }
                }
                if (more) { _dispatcher.Post(_drain); }
                else { afterDrain?.Invoke(); }
            }
        }

        private void ApplyNext()
        {
            int slot, length;
            lock (_gate)
            {
                slot = _nextRead;
                length = _lengths[slot];
                _nextRead = NextSlot(slot);
                _ready--;
            }
            try
            {
                var bytes = _buffer.AsSpan(slot * _readSize, length);
                if (_terminal is TerminalView pane) { pane.Receive(bytes); }
                else { _terminal.AppendOutput(bytes); }
            }
            finally
            {
                lock (_gate)
                {
                    if (!_retired) { _space.Release(); }
                }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _retired = true;
                _space.Dispose();
            }
        }

        private static int NextSlot(int slot) => (slot + 1) % _slots;
    }
}
