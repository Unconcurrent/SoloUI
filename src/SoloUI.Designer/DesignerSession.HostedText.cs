using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _retiredHostedTextMessage = "The property is no longer in its original hosted membership.";
    private static readonly DesignMember _headerMember =
        TableColumn.DesignInfo.Members.Single(member => member.Name == nameof(TableColumn.Header));
    private static readonly DesignMember _detailMember =
        TreeNode.DesignInfo.Members.Single(member => member.Name == nameof(TreeNode.Detail));
    private HostedTextRow? _hostedTextRow;

    private static HostedTextLifetime? ReadHostedTextLifetime(object owner, DesignMember member)
    {
        if (owner is TableColumn column && (ReferenceEquals(member, _headerMember) || GetColumnSetting(member) is not null))
        {
            var host = column.Table;
            return new(host, host?.Attachment ?? -1, column.Membership);
        }
        if (owner is TreeNode node && (ReferenceEquals(member, _detailMember) || ReferenceEquals(member, _hasChildrenMember)))
        {
            var host = node.Tree;
            return new(host, host?.Attachment ?? -1, node.Membership);
        }
        return null;
    }

    private bool HasCurrentHostedTextLifetime(object owner, DesignMember member, HostedTextLifetime? expected) =>
        expected is null || HasCurrentHostedPlacement(owner, member, expected.Value) && IsLiveAuthoringOwner(owner);

    private bool HasCurrentHostedPlacement(object owner, DesignMember member, HostedTextLifetime expected) =>
        expected.Host?.Window == _original && _original.Host == _showing && !_showing.IsRetiring &&
        ReadHostedTextLifetime(owner, member) == expected;

    private bool CheckHostedTextLifetime(object owner, DesignMember member, HostedTextLifetime? expected, Action<string> showError)
    {
        if (HasCurrentHostedTextLifetime(owner, member, expected)) { return true; }
        showError(_retiredHostedTextMessage);
        return false;
    }

    private bool TryAddHostedTextRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockStringEditor || ReadHostedTextLifetime(owner, member) is not { } lifetime) { return false; }
        _hostedTextRow = new(this, owner, member, entry, section, lifetime);
        return true;
    }

    private void OnInspectorHostedTextChanged(object owner) => _hostedTextRow?.RefreshOwner(owner);

    private readonly record struct HostedTextLifetime(Control? Host, int HostAttachment, int Membership);

    private sealed class HostedTextRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly object _owner;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly HostedTextLifetime _lifetime;
        private readonly Label _caption = new() { Name = "HostedTextDeclaration" };
        private readonly TextBox _input = new();
        private readonly InspectorValueMode _mode;
        private string? _live;
        private long _acceptedRevision;
        private bool _stale;

        internal HostedTextRow(DesignerSession session, object owner, DesignMember member, IDesignValue entry, StackPanel section,
            HostedTextLifetime lifetime)
        {
            _session = session;
            _owner = owner;
            _member = member;
            _entry = entry;
            _section = section;
            _lifetime = lifetime;
            _input.Name = "Property" + member.Name;
            _mode = new(member.Name, "Unset") { Change = Commit };
            session.BindInspectorCompletion(_input, () => Commit(reset: false),
                () => session.IsInspectorControlCurrent(owner, this, section), Cancel, dirty: () => Dirty);
            Controls.Add(_caption);
            Controls.Add(_input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            _live = Read();
            PresentDeclaration();
            AcceptCurrent();
        }

        private bool Dirty => _input.Document.Revision != _acceptedRevision;
        private string? Read() => _entry.TryReadDeclared(_owner, out var value) ? (string?)value : null;

        internal void RefreshOwner(object owner)
        {
            if (ReferenceEquals(owner, _owner) && _session.IsInspectorControlCurrent(owner, this, _section) &&
                _session.HasCurrentHostedTextLifetime(owner, _member, _lifetime))
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            var current = Read();
            if (current == _live) { return; }
            _live = current;
            PresentDeclaration();
            if (Dirty) { _stale = true; }
            else { AcceptCurrent(); }
        }

        private void PresentDeclaration()
        {
            _mode.Observe(_live is not null);
            _caption.Text = _live == string.Empty ? _member.Name + " (empty)" : _member.Name;
        }

        private void Cancel()
        {
            Refresh();
            AcceptCurrent();
            ShowError(string.Empty);
        }

        private void AcceptCurrent()
        {
            _input.Text = _live ?? string.Empty;
            _acceptedRevision = _input.Document.Revision;
            _stale = false;
        }

        private ValueTask Commit(bool reset)
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError) ||
                !_session.CheckHostedTextLifetime(_owner, _member, _lifetime, ShowError)) { return default; }
            Refresh();
            if (!reset && _stale)
            {
                _stale = false;
                ShowError("The live text changed. Review the draft and press Enter again.");
                return default;
            }
            string text = Dirty ? _input.Text : _live ?? string.Empty;
            if (_session.EditValue(_owner, _member, _entry, this, _section, ShowError, () =>
            {
                if (reset) { _entry.Reset(_owner); }
                else { _entry.SetValue(_owner, text); }
            }, hosted: _lifetime))
            {
                Refresh();
                AcceptCurrent();
            }
            return default;
        }

        private void ShowError(string text) => _input.ErrorText = text;
    }
}
