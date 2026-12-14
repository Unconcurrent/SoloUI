using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

// Design: ContextMenu.
// Look: Exactly the Menu look, opened at the pointer, or at the focused control's start edge for the Menu key and
//   Shift+F10. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Opening runs first and may fill or veto the menu. The built-in text menu offers Copy, Cut, Paste,
//   Select All, Deselect All and Undo from Strings, disabled when they cannot act.
/// <summary>A menu the framework opens for a control: right-click, the Menu key or Shift+F10 (section 19).</summary>
/// <remarks>
/// Assign it to <see cref="Control.ContextMenu"/>. A right press opens it, or a release where the platform does so, at the
/// pointer; the Menu key and Shift+F10 open it at the focused control's start edge with the first item highlighted.
/// <see cref="Opening"/> runs first and may fill the menu or cancel it. One context menu may serve several controls, since
/// only one can be open; while open, <see cref="SourceControl"/> names the control it opened for.
/// </remarks>
public class ContextMenu : Menu, IContextMenu
{
    private HandlerList<ContextMenuOpeningEventArgs> _opening;
    private int _openingRevision;
    private List<WeakReference<Control>>? _references;

    internal void AddReference(Control owner)
    {
        _references ??= [];
        _references.RemoveAll(static weak => !weak.TryGetTarget(out var target) || target.IsDisposingOrDisposed);
        _references.Add(new(owner));
    }

    internal void RemoveReference(Control owner) =>
        _references?.RemoveAll(weak => !weak.TryGetTarget(out var target) || ReferenceEquals(target, owner));

    internal bool HasOtherReference(Control? owner) =>
        _references?.Any(weak => weak.TryGetTarget(out var target) && !ReferenceEquals(target, owner) &&
            ReferenceEquals(target.ContextMenu, this)) == true;

    /// <summary>Gets the context menu declarations and opening event.</summary>
    public static new DesignTable<ContextMenu> DesignInfo { get; } =
        DesignTable.Extend<ContextMenu>(Menu.DesignInfo, static () => new ContextMenu())
            .Event<ContextMenuOpeningEventArgs>(nameof(Opening), static (menu, handler) => menu.Opening += handler,
                static (menu, handler) => menu.Opening -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Occurs before the menu opens; handlers may fill it, even with <c>await</c>, or set Cancel to keep it closed.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the menu was disposed.</exception>
    public event UIHandler<ContextMenuOpeningEventArgs>? Opening
    {
        add
        {
            ThrowIfTerminal();
            _opening.Add(value);
        }

        remove => _opening.Remove(value);
    }

    /// <summary>Gets the control the menu is open for, or null while it is closed.</summary>
    public Control? SourceControl { get; private set; }

    /// <summary>Runs before the menu opens, before the <see cref="Opening"/> handlers.</summary>
    /// <param name="e">The control the menu opens for, and the Cancel flag.</param>
    /// <returns>A task the opening waits for.</returns>
    protected virtual ValueTask OnOpening(ContextMenuOpeningEventArgs e) => default;

    /// <inheritdoc/>
    ValueTask<bool> IContextMenu.OpenFor(Control source, PointF? anchor, InvocationContext invocation) =>
        OpenFor(source, source, PointerAnchor(anchor), invocation, keyboard: anchor is null);

    internal ValueTask<bool> OpenForSelectedText(Control source, Control presenter, PointF? anchor, InvocationContext invocation) =>
        OpenFor(source, presenter, PointerAnchor(anchor), invocation, keyboard: anchor is null, selectedText: true);

    internal ValueTask<bool> OpenForItem(ItemContextMenuTarget target, RectangleF anchor, InvocationContext invocation,
        bool keyboard, Func<ItemContextMenuTarget, ContextMenu?> resolver) =>
        OpenFor(target.View, target.View, anchor, invocation, keyboard, item: new(target, resolver));

    private static RectangleF PointerAnchor(PointF? point) => point is { } anchor ? new(anchor, SizeF.Empty) : default;

    private async ValueTask<bool> OpenFor(Control source, Control presenter, RectangleF anchor, InvocationContext invocation,
        bool keyboard, bool selectedText = false, ItemMenuAdmission? item = null)
    {
        if (presenter.Surface?.Host is not { } host) { return false; }
        var opening = new OpeningRequest(source, presenter, host, source.Attachment, presenter.Attachment, item, selectedText,
            selectedText && !keyboard ? anchor.Location : null);
        if (!CanOpen(opening, out _)) { return false; }
        var opener = new PopupOpener(presenter, (this, source, item?.Target.PopupIdentity), PointerButton.Right);
        if (opener.TryToggle(invocation)) { return true; }
        int revision = unchecked(_openingRevision + 1);
        Close();
        if (!OpeningCurrent(opening, revision, out _)) { return false; }

        var e = new ContextMenuOpeningEventArgs(source, item?.Target);
        await OnOpening(e);
        if (!OpeningCurrent(opening, revision, out _)) { return false; }

        await _opening.RaiseAsync(this, e);
        if (e.Cancel || !OpeningCurrent(opening, revision, out int? index) || !HasVisibleItem()) { return false; }
        if (keyboard)
        {
            anchor = item is { Target: var target }
                ? target.View.ItemMenuKeyboardAnchor(index, target.Cell)
                : new(0, 0, 0, presenter.LocalBounds.Height);
        }

        SourceControl = source;
        var opened = OpenAt(presenter, anchor, PopupSide.Below, keyboard, invocation, item?.Target,
            preserveParentFocus: selectedText || item.HasValue, opener: opener);
        if (revision == _openingRevision && !IsOpen)
        {
            SourceControl = null;
        }

        if (!opened.IsSuccess)
        {
            await host.Application.ReportBuiltInFailureAsync(source, opened.Error);
            return false;
        }

        return revision == _openingRevision && IsOpen;
    }

    private bool OpeningCurrent(OpeningRequest opening, int revision, out int? index)
    {
        index = null;
        return revision == _openingRevision && CanOpen(opening, out index) && revision == _openingRevision;
    }

    private bool CanOpen(OpeningRequest opening, out int? index)
    {
        index = null;
        var (source, presenter, host, attachment, presenterAttachment, item, selectedText, selectedTextPoint) = opening;
        if (IsDisposingOrDisposed || host.IsRetiring || !source.CanTakeInput || source.Attachment != attachment ||
            source.Surface?.Host != host || !presenter.CanTakeInput || presenter.Attachment != presenterAttachment ||
            presenter.Surface?.Host != host)
        {
            return false;
        }

        if (item is { } dynamicMenu)
        {
            var target = dynamicMenu.Target;
            return ReferenceEquals(target.View.ItemContextMenu, dynamicMenu.Resolver) && target.TryResolve(out index);
        }

        return presenter.RoutedContextMenu == this && (!selectedText ||
            host.Root.TextSelection.ContextMenuSelectionOwner(presenter, selectedTextPoint) == source);
    }

    private readonly record struct ItemMenuAdmission(ItemContextMenuTarget Target, Func<ItemContextMenuTarget, ContextMenu?> Resolver);

    private readonly record struct OpeningRequest(Control Source, Control Presenter, WindowHost Host,
        int Attachment, int PresenterAttachment, ItemMenuAdmission? Item, bool SelectedText, PointF? SelectedTextPoint);

    private protected override void MenuCloseRequested() => _openingRevision++;

    /// <summary>Forgets the control the menu was open for.</summary>
    private protected override void MenuClosed() => SourceControl = null;

    /// <summary>Drops the opening handlers, as the menu's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        _opening = default;
        SourceControl = null;
        return base.ReleaseFrameworkState();
    }

    private bool HasVisibleItem()
    {
        foreach (var child in Controls)
        {
            if (child is MenuItem { Visible: true })
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Arguments of <see cref="ContextMenu.Opening"/>: the control the menu opens for, and a way to cancel it.</summary>
/// <param name="source">The control the menu opens for.</param>
public sealed class ContextMenuOpeningEventArgs(Control source) : EventArgs
{
    /// <summary>Gets the control the menu opens for.</summary>
    public Control Source { get; } = source;

    /// <summary>Gets the captured item for an item context menu, or null for an ordinary opening.</summary>
    public ItemContextMenuTarget? ItemTarget { get; }

    internal ContextMenuOpeningEventArgs(Control source, ItemContextMenuTarget? itemTarget) : this(source)
        => ItemTarget = itemTarget;

    /// <summary>Gets or sets whether the menu stays closed.</summary>
    public bool Cancel { get; set; }
}
