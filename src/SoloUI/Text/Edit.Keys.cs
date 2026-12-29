using SoloUI.Input;
using InputKey = SoloUI.Input.Key;

namespace SoloUI.Text;

public sealed partial class Edit
{
    private float? _preferredX;

    /// <inheritdoc/>
    protected override ValueTask OnKeyAsync(bool isDown, KeyEventArgs args)
    {
        if (!isDown || args.Handled || !TryTarget(out Target target)) { return default; }
        if (args.NativeClipboard is { } clipboard)
        {
            clipboard.Claimed = args.Key switch
            {
                InputKey.C => CanCopy,
                InputKey.X => CanCut,
                InputKey.V => CanPaste,
                _ => false,
            };
            args.Handled = true;
            return default;
        }
        bool extend = (args.Modifiers & KeyModifiers.Shift) != 0;
        var modifiers = args.Modifiers & ~KeyModifiers.Shift;
        if (modifiers == Shortcut.PrimaryModifier)
        {
            switch (args.Key)
            {
                case InputKey.A:
                    args.Handled = SelectAll();
                    return default;
                case InputKey.C: return Observe(args, target.Owner, CopyAsync());
                case InputKey.X: return Observe(args, target.Owner, CutAsync());
                case InputKey.V: return Observe(args, target.Owner, PasteAsync());
                case InputKey.Z when !_readOnly: return Observe(args, target.Owner, extend ? RedoAsync() : UndoAsync());
                case InputKey.Y when !_readOnly: return Observe(args, target.Owner, RedoAsync());
            }
        }

        var key = args.Key;
        if (!TextKeyMap.TryResolve(OperatingSystem.IsMacOS(), ref key, modifiers, out var reach)) { return default; }
        ApplyTextKey(target, args, key, reach, extend);
        return default;
    }

    private void ApplyTextKey(Target target, KeyEventArgs args, InputKey key, TextReach reach, bool extend)
    {
        var sequence = args.TextDelivery;
        if (sequence is not null && (target.Surface.Host is not { } host ||
            !target.Surface.ReceivesTextInputPart(_native) || !sequence.Begin(host)))
        {
            sequence = null;
        }

        bool succeeded = false;
        try
        {
            HandleTextKey(target, args, key, reach, extend, sequence);
            succeeded = true;
        }
        finally { sequence?.Finish(succeeded); }
    }

    private void HandleTextKey(Target target, KeyEventArgs args, InputKey key, TextReach reach, bool extend,
        TextInputDeliverySequence? sequence)
    {
        bool word = reach == TextReach.Word;
        Range range = RangeOf(target);
        switch (key)
        {
            case InputKey.Left:
            case InputKey.Right:
            case InputKey.Home:
            case InputKey.End:
            case InputKey.Up:
            case InputKey.Down:
                args.Handled = MoveCaret(target, range, key, word, extend, sequence);
                break;
            case InputKey.Backspace:
            case InputKey.Delete:
                args.Handled = true;
                if (!_readOnly) { Delete(target, range, backward: key == InputKey.Backspace, reach, sequence); }
                break;
            case InputKey.Enter or InputKey.NumpadEnter when Multiline && !word:
                args.Handled = true;
                if (!_readOnly) { Replace(target, range, "\n", grouped: false, sequence); }
                break;
        }
    }

    private bool MoveCaret(Target target, Range range, InputKey key, bool word, bool extend, TextInputDeliverySequence? sequence)
    {
        int offset = range.Active;
        TextAffinity affinity = range.Affinity;
        if (key is InputKey.Left or InputKey.Right)
        {
            bool backward = key == InputKey.Left;
            offset = !extend && range.Length != 0
                ? (backward ? range.Start : range.Start + range.Length) : Adjacent(target.Member, offset, backward, word);
            affinity = backward ? TextAffinity.Backward : TextAffinity.Forward;
            _preferredX = null;
        }
        else if (key is InputKey.Home or InputKey.End && word)
        {
            offset = key == InputKey.Home ? 0 : Document.Length;
            affinity = key == InputKey.Home ? TextAffinity.Forward : TextAffinity.Backward;
            _preferredX = null;
        }
        else
        {
            if (!Multiline && key is InputKey.Up or InputKey.Down) { return false; }
            TextHitTest position = _text.MoveCaret(offset, affinity, key, ref _preferredX);
            offset = position.Index;
            affinity = position.Affinity;
        }

        BreakGroup();
        var active = new TextPosition(target.Member, offset, affinity);
        var anchor = extend ? new TextPosition(target.Member, range.Anchor, TextAffinity.Backward) : active;
        target.Surface.TextSelection.Set(anchor, active, sequence);
        return true;
    }

    private void Delete(Target target, Range range, bool backward, TextReach reach, TextInputDeliverySequence? sequence)
    {
        _preferredX = null;
        if (range.Length == 0)
        {
            int neighbor = reach == TextReach.Line
                ? _text.MoveCaret(range.Active, range.Affinity, backward ? InputKey.Home : InputKey.End, ref _preferredX).Index
                : Adjacent(target.Member, range.Active, backward, reach == TextReach.Word);
            if (neighbor == range.Active) { return; }
            range = new(range.Active, neighbor, range.Affinity);
        }
        Replace(target, range, [], grouped: reach == TextReach.Character, sequence);
    }

    private static int Adjacent(TextSelectionMember member, int offset, bool backward, bool word)
    {
        if (offset == (backward ? 0 : member.Source.Length)) { return offset; }
        var affinity = backward ? TextAffinity.Backward : TextAffinity.Forward;
        if (!word) { return member.Align(offset + (backward ? -1 : 1), affinity); }
        var (start, length) = member.WordAt(offset, affinity);
        return backward ? start : start + length;
    }

    private static ValueTask Observe(KeyEventArgs args, Control owner, ValueTask<Result<bool, Exception>> operation)
    {
        args.Handled = true;
        var application = owner.Surface?.Host?.Application;
        if (operation.IsCompletedSuccessfully)
        {
            var result = operation.GetAwaiter().GetResult();
            return ReportFailure(application, owner, result);
        }
        return FinishAsync(application, owner, operation);
    }

    private static async ValueTask FinishAsync(Application? application, Control owner, ValueTask<Result<bool, Exception>> operation)
        => await ReportFailure(application, owner, await operation);

    private static ValueTask ReportFailure(Application? application, Control owner, Result<bool, Exception> result)
        => !result.IsSuccess && result.Error is not OperationCanceledException && !owner.IsDisposingOrDisposed && application is not null
            ? application.ReportBuiltInFailureAsync(owner, result.Error) : default;
}
