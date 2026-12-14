using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly List<HostedCheck> _hostedChecks = [];
    private int _hostedRestoreDepth;
    private bool _quietHostedSelection;
    internal bool HostedInspectorCompact { get; private set; } = true;

    internal void ConfigureHostedInspector(bool compact)
    {
        HostedInspectorCompact = compact;
        _companion.Padding = new(12, 12, 12, 4);
        // The same native header and property editors adapt to the available reading space.
        _companion.Controls[2].Visible = !compact;
        if (_selected is { } selected) { Select(selected); }
    }

    internal void ObserveHostedCheckBox(CheckBox box)
    {
        var observer = new HostedCheck(this, box);
        _hostedChecks.Add(observer);
    }

    private sealed class HostedCheck
    {
        private readonly DesignerSession _session;
        private readonly CheckBox _box;
        private ValueSnapshot _before;

        internal HostedCheck(DesignerSession session, CheckBox box)
        {
            _session = session;
            _box = box;
            _before = session.Snapshot(box, _isCheckedMember, (IDesignValue)_isCheckedMember);
            box.CheckedChanged += Changed;
        }

        internal void Refresh()
        {
            if (_session.IsActive && _session.IsLiveAuthoringOwner(_box))
            {
                _before = _session.Snapshot(_box, _isCheckedMember, (IDesignValue)_isCheckedMember);
            }
        }

        internal void Detach() => _box.CheckedChanged -= Changed;

        private ValueTask Changed(object sender, EventArgs args)
        {
            if (!_session.IsActive || _session._hostedRestoreDepth > 0 || !_session.IsLiveAuthoringOwner(_box)) { return default; }
            var current = _session.Snapshot(_box, _isCheckedMember, (IDesignValue)_isCheckedMember);
            // History has already restored its declaration before the setter event is delivered.
            if (Equals(current.Declaration, _before.Declaration) && !SameValueSnapshot(current, _before))
            {
                _session.RecordValueEdit(_before);
            }
            _before = _session.Snapshot(_box, _isCheckedMember, (IDesignValue)_isCheckedMember);
            return default;
        }
    }

    internal void ReplayHostedHistory(bool redo) => _showing.Application.Boundary.Observe(ReplayDocumentHistory(redo));

    internal void PresentHostedInspector(object selected, Func<object, DesignMember, bool> memberFilter,
        Func<Control, bool>? acceptsControlInput = null)
    {
        _hostedMemberFilter = memberFilter;
        _quietHostedSelection = true;
        foreach (var part in _companion.Controls)
        {
            part.Visible = ReferenceEquals(part, _propertyView);
        }
        _companion.Padding = new(12);
        if (_surface is { } surface) { surface.AcceptsControlInput = acceptsControlInput; }
        Select(selected);
        _overlay.Selection = null;
        RefreshResizeGrips();
        _surface?.InvalidateOverlay();
    }
}
