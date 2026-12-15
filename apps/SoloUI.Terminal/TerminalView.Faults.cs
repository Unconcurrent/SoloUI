namespace SoloUI.Terminal;

internal sealed partial class TerminalView
{
    private readonly Queue<byte[]> _heldOutput = [];
    private int _heldBytes;
    private bool _discardedOutput;
    internal bool Paused { get; private set; }
    internal string ShellKind { get; private set; } = "unknown";

    private static string ClassifyShell(string? executable) =>
        Path.GetFileNameWithoutExtension(executable)?.ToLowerInvariant() switch
        {
            var shell and ("sh" or "bash" or "zsh" or "fish" or "pwsh" or "powershell" or "cmd" or "nu" or "wsl") => shell,
            null => "delegated",
            _ => "other",
        };

    private void RefuseLaunch(TerminalWindow owner, TerminalCommand? command, Exception failure)
    {
        SetBusy(false);
        LaunchResult.TrySetResult(failure.Message);
        if (_initialLaunch && TerminalFaults.Current is null)
        {
            owner.ReportLaunchFailure(command?.Executable ?? "default shell", failure);
        }
        else if (TerminalFaults.Current is { } faults)
        {
            faults.Refuse(failure, Reconnecting ? "reattach" : "launch", this);
            SetStatus(Reconnecting ? "Could not reconnect to the session." : "Could not start the shell.");
        }
        else { SetStatus(failure.Message); }
    }

    private void PauseAfterPaint(TerminalFaults faults, Exception failure)
    {
        Paused = true;
        // Do not mutate the control tree during traversal.
        if (Window is TerminalWindow window)
        {
            window.Application.Dispatcher.Post(() => faults.Refuse(failure, "paint", this, isolate: true));
        }
    }

    internal void Pause(string notice)
    {
        Paused = true;
        if (IsDisposingOrDisposed) { return; }
        Transport = null;
        ShowSessionAction(notice, "Resume", Resume);
    }

    internal ValueTask Resume()
    {
        ClearSessionAction();
        Paused = false;
        Transport = _session;
        while (!Paused && _heldOutput.TryDequeue(out var held))
        {
            _heldBytes -= held.Length;
            Receive(held);
        }
        if (!Paused && _discardedOutput)
        {
            ShowFeedback("Output exceeded the paused pane buffer. Some earlier output was lost.");
            _discardedOutput = false;
        }
        Invalidate(Affects.Paint);
        FocusTerminal();
        return default;
    }

    internal void Receive(ReadOnlySpan<byte> bytes)
    {
        if (Paused)
        {
            // Drain the PTY even if a program continues writing while the view cannot accept output.
            while (_heldBytes + bytes.Length > Platform.SessionLink.Capacity && _heldOutput.TryDequeue(out var old))
            {
                _heldBytes -= old.Length;
                _discardedOutput = true;
            }
            _heldOutput.Enqueue(bytes.ToArray());
            _heldBytes += bytes.Length;
            return;
        }
        try { AppendOutput(bytes); }
        catch (Exception failure) when (TerminalFaults.Current is { } faults)
        {
            faults.Refuse(failure, "parse", this, isolate: true);
        }
    }
}
