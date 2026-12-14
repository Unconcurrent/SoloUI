using System.Drawing;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal;

internal sealed partial class TerminalView
{
    private TerminalMoveButton? _moveGrip;
    private ContextMenu? _paneMenu;

    internal void RefreshMoveGrip(TerminalWindow owner)
    {
        bool movable = owner.CanMovePane(this);
        if (movable && _moveGrip is null)
        {
            _moveGrip = new(owner) { Name = "PaneMoveGrip" };
            AddPart(_moveGrip, above: true);
        }
        _moveGrip?.SetTarget(movable ? this : null, TerminalWindow.PaneMoveLabel(this), grip: true);
        if (_paneMenu is not null)
        {
            if (_moveGrip is not null) _moveGrip.ContextMenu = _paneMenu;
            return;
        }
        var move = new MenuItem("Move to new tab");
        move.Click += (_, _) =>
        {
            if (Window is TerminalWindow current) current.QueueMoveToTab(this);
            return default;
        };
        _paneMenu = new ContextMenu { Controls = [move] };
        _paneMenu.Opening += (_, _) =>
        {
            move.Enabled = Window is TerminalWindow current && current.CanMovePane(this);
            move.Shortcut = CurrentActions.Hint(TerminalAction.MovePaneToTab);
            return default;
        };
        ContextMenu = _paneMenu;
        if (_moveGrip is not null) _moveGrip.ContextMenu = _paneMenu;
    }

    private float MoveGripHeight => _moveGrip is { Visible: true }
        ? LayoutRounding.CeilingSize(22, Surface?.Scale ?? 1) : 0;

    private RectangleF ArrangePaneContent(SizeF size)
    {
        var bounds = ArrangeStatus(size);
        if (_moveGrip is not { Visible: true } grip) return bounds;
        float scale = Surface?.Scale ?? 1;
        float height = TerminalCellFit.Within(Math.Max(0, bounds.Height - MoveGripHeight), CellHeight, scale, 512).Extent;
        grip.ArrangeExact(RectangleF.FromLTRB(0, bounds.Top + height, size.Width, bounds.Bottom));
        return new RectangleF(bounds.Location, new SizeF(bounds.Width, height));
    }
}
