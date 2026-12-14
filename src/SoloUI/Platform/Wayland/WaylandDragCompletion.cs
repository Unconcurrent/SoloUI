using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

// Capture the final action at physical drop. A compositor can send finish after the
// destination destroys a refused offer, even after our payload write completed.
internal struct WaylandDragCompletion
{
    private DragEffects _selected;
    private DragEffects _dropped;
    private bool _finished;

    internal readonly DragEffects? GetFinishedEffect(int pendingWrites)
    {
        if (!_finished || pendingWrites != 0)
        {
            return null;
        }

        // The source can release its transfer here. There is no distinct delivery confirmation for Move.
        return _dropped == DragEffects.Move ? DragEffects.None : _dropped;
    }

    internal void SelectAction(uint action, DragEffects allowed) => _selected = action switch
    {
        1 => DragEffects.Copy & allowed,
        2 => DragEffects.Move & allowed,
        _ => DragEffects.None,
    };

    internal void DropPerformed() => _dropped = _selected;

    internal void Finish() => _finished = true;
}
