using SoloUI.Input;
using static SoloUI.PlacementSide;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    internal string GeneratedSource => _document.LastOutput ?? string.Empty;

    internal WrittenSource GeneratedSnapshot()
    {
        var statements = new List<WrittenStatement>();
        string source = _writer.Write(_document, statements);
        return new(source, statements.ToArray());
    }

    internal bool FlushGeneratedSource()
    {
        if (IsActive && _document.PendingOutput) { Flush(); }
        return !_document.PendingOutput;
    }

    private Result<Exception> ShowCompanions()
    {
        if (_mountCompanion is { } mount)
        {
            var mounted = mount(_companion, true);
            return mounted.IsSuccess ? mount(_toolboxWindow, false) : mounted;
        }
        var inspector = _companion.Show();
        if (!inspector.IsSuccess) { return new(inspector.Error); }
        var toolbox = _toolboxWindow.Show();
        return toolbox.IsSuccess ? default : new(toolbox.Error);
    }

    private void RegisterCompanionLifetime(Window companion)
    {
        companion.Shortcuts.Add(new Shortcut(Key.F12, KeyModifiers.None), (_, _) => CloseDesignerAsync());
        companion.KeyDown += (_, args) =>
        {
            if (CancelHeldMove(args) || CancelHeldViewportBar(args) || CancelHeldSplitDivider(args)) { return default; }
            if (args is { Key: Key.Escape, Modifiers: KeyModifiers.None, IsRepeat: false } && CancelToolboxPlacement())
            {
                args.Handled = true;
            }
            return default;
        };
        companion.Closing += (_, args) =>
        {
            if (!IsActive || !CanCloseWithDrafts(args)) { return default; }
            Detach();
            Application.Current?.Dispatcher.Post(DisposeCompanions);
            return default;
        };
    }

    private ValueTask GuardOriginalClose(object sender, ClosingEventArgs args)
    {
        if (IsActive) { _ = CanCloseWithDrafts(args); }
        return default;
    }

    private bool CanCloseWithDrafts(ClosingEventArgs args)
    {
        if (!args.Cancel && TryFinishInspectorDrafts() && FlushGeneratedSource()) { return true; }
        args.Cancel = true;
        return false;
    }

    private const float _companionGap = 8;

    private static readonly WindowPairPlacement[] _companionPlacements =
    [
        new(Right, Left), new(Left, Right),
        new(Right, Right, WindowPairAnchor.First), new(Left, Left, WindowPairAnchor.Second),
        new(Right, Above), new(Right, Below), new(Below, Left), new(Above, Left),
        new(Below, Above), new(Below, Right, WindowPairAnchor.First), new(Right, Above, WindowPairAnchor.Second),
        new(Above, Below), new(Left, Above), new(Left, Below), new(Above, Right), new(Below, Right),
    ];

    private void PositionCompanions()
    {
        if (!_companion.Capabilities.ProgrammaticPositioning || !_toolboxWindow.Capabilities.ProgrammaticPositioning) { return; }
        if (_original.TryPlacePairBeside(_companion, _toolboxWindow, _companionPlacements, _companionGap)) { return; }

        var inspector = _companion.PlaceBeside(_original, PlacementSide.Right, _companionGap);
        var toolbox = _toolboxWindow.PlaceBeside(_original, PlacementSide.Left, _companionGap);
        if (!inspector.IsSuccess && toolbox.IsSuccess)
        {
            inspector = _companion.PlaceBeside(_toolboxWindow, PlacementSide.Left, _companionGap);
            if (!inspector.IsSuccess) { inspector = PlaceVertically(_companion, PlacementSide.Below, PlacementSide.Above); }
        }
        else if (!toolbox.IsSuccess && inspector.IsSuccess)
        {
            toolbox = _toolboxWindow.PlaceBeside(_companion, PlacementSide.Right, _companionGap);
            if (!toolbox.IsSuccess) { toolbox = PlaceVertically(_toolboxWindow, PlacementSide.Above, PlacementSide.Below); }
        }
        else if (!inspector.IsSuccess)
        {
            inspector = _companion.PlaceBeside(_original, PlacementSide.Below, _companionGap);
            toolbox = _toolboxWindow.PlaceBeside(_original, PlacementSide.Above, _companionGap);
            if (!inspector.IsSuccess && toolbox.IsSuccess)
            {
                inspector = _companion.PlaceBeside(_toolboxWindow, PlacementSide.Right, _companionGap);
            }
            else if (!toolbox.IsSuccess && inspector.IsSuccess)
            {
                toolbox = _toolboxWindow.PlaceBeside(_companion, PlacementSide.Right, _companionGap);
            }
        }

        if (!inspector.IsSuccess) { _status.Text = inspector.Error.Message; }
        else if (!toolbox.IsSuccess) { _status.Text = toolbox.Error.Message; }
    }

    private Result<PlatformException> PlaceVertically(Window companion, PlacementSide first, PlacementSide second)
    {
        var result = companion.PlaceBeside(_original, first, _companionGap);
        return result.IsSuccess ? result : companion.PlaceBeside(_original, second, _companionGap);
    }


    private void DisposeCompanions()
    {
        try { _companion.Dispose(); }
        finally
        {
            try { RetireToolboxExamples(); }
            finally { _toolboxWindow.Dispose(); }
        }
    }
}
