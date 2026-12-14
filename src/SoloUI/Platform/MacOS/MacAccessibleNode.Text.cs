using SoloUI.Text;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacAccessibleNode
{
    private (TextInputSelection Selection, TextAffinity Affinity)? _textSelection;

    internal DescriptionText? TextSubject(ControlDescription description) =>
        IsControl && !IsRetired ? DescriptionText.Resolve(Control, description) : null;

    internal DescriptionText? TextSubject() => TextSubject(Describe());

    internal bool CanSelectText(DescriptionText text) =>
        text.CanSelect && Server.Surface.CanInvokeAccessibilityAction(Control);

    internal bool SelectText(DescriptionText text, TextInputRange range)
    {
        if (!CanSelectText(text)) { return false; }
        var operation = Server.Surface.InvokeAccessibilityAction(Control, () =>
            new(text.Select(range, () => !IsRetired && !Server.Surface.IsAccessibilityBlocked)));
        if (operation.IsCompleted) { return operation.GetAwaiter().GetResult(); }
        Server.Host.Application.Dispatcher.Post(async () => { _ = await operation; });
        return true;
    }

    internal MacRange RangeAt(DescriptionText text, MacPoint point)
    {
        var screen = Server.Surface.ContentOnScreen;
        var hit = text.Hit(new((float)(point.X - screen.Origin.X), (float)(screen.Origin.Y + screen.Size.Height - point.Y)));
        return hit is { } range ? new((nuint)range.Start, (nuint)range.Length) : MacTextInput.NotFound;
    }

    internal MacRect TextFrame(DescriptionText text, TextInputRange range)
    {
        var bounds = text.Bounds(range);
        if (bounds.Height <= 0) { return default; }
        var screen = Server.Surface.ContentOnScreen;
        return new(screen.Origin.X + bounds.X, screen.Origin.Y + screen.Size.Height - bounds.Bottom,
            bounds.Width, bounds.Height);
    }

    private void RememberText(ControlDescription description, HashSet<MacAccessibleNode>? layouts)
    {
        var previous = _textSelection;
        _textSelection = TextSubject(description) is { } text ? (text.Selection, text.Affinity) : null;
        if (layouts is null) { return; }
        if (_textSelection.HasValue != previous.HasValue) { layouts.Add(this); }
        if (_textSelection is not { } current) { return; }
        var selection = current.Selection;
        if (previous != current || selection.Start != selection.End &&
            !DescriptionText.ValueOf(_last).AsSpan(selection.Start, selection.End - selection.Start)
                .SequenceEqual(DescriptionText.ValueOf(description).AsSpan(selection.Start, selection.End - selection.Start)))
        { MacAccessibilityNative.Notify(Handle, "AXSelectedTextChanged"); }
    }
}
