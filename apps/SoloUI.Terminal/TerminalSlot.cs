using System.Drawing;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

/// <summary>Displays one retained SoloTerm session in an authored view.</summary>
/// <remarks>The session owns the terminal. The slot borrows its view while it is attached.</remarks>
public sealed class TerminalSlot : Control
{
    private TerminalView? _terminal;

    internal TerminalView? Pane => _terminal is { } current && current.Parent == this ? current : null;

    /// <summary>Gets the currently attached terminal session identifier.</summary>
    public string? SessionId => Pane?.SessionId.ToString();

    /// <summary>Gets whether this slot is presenting a retained terminal.</summary>
    public bool IsAttached => Pane is not null;

    /// <summary>Moves an exact retained session into this slot without replacing its shell.</summary>
    public Result<string, Exception> Attach(string sessionId)
    {
        if (Window is not TerminalWindow { CanInspect: true } owner)
            return new(new InvalidOperationException("Open the extension in a SoloTerm tab to attach a terminal."));
        if (!Guid.TryParse(sessionId, out var id))
            return new(new ArgumentException("Supply a retained terminal session ID.", nameof(sessionId)));
        return TerminalExtensions.For(owner.Application).Services.AttachToSlot(id, this);
    }

    /// <summary>Releases the terminal view and keeps the session available.</summary>
    public Result<Exception> Detach()
    {
        VerifyMutable();
        if (Pane is { } pane && Window is TerminalWindow owner) owner.DetachServicePane(pane);
        else Release();
        return default;
    }

    /// <summary>Moves keyboard focus to the currently attached terminal.</summary>
    public bool FocusTerminal() => Window is TerminalWindow owner && owner.FocusPane(Pane);

    internal void Present(TerminalView pane)
    {
        if (Pane == pane) return;
        if (Pane is not null) throw new InvalidOperationException("Detach the current terminal before attaching another.");
        BorrowPart(pane).ThrowIfAny();
        _terminal = pane;
    }

    internal void Release()
    {
        var pane = Pane;
        _terminal = null;
        if (pane is not null) RemoveChild(pane);
    }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => Pane?.Measure(available) ?? SizeF.Empty;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size) => Pane?.ArrangeExact(new RectangleF(PointF.Empty, size));

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        _terminal = null;
        base.Dispose(disposing);
    }
}
