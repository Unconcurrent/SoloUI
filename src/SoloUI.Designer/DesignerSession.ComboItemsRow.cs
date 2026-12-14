using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ComboItemsRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ComboBox _owner;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly ListView _list = new() { Name = "PropertyItems", Size = new(0, 115), HorizontalAlignment = Alignment.Stretch };
        private readonly TextArea _detail = new() { Name = "ComboItemText", Placeholder = "Item text", VisibleLines = 3 };
        private readonly Label _error = new() { Name = "ComboItemsError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly Button _remove = MakeButton("Remove");
        private readonly Button _up = MakeButton("Move up");
        private readonly Button _down = MakeButton("Move down");
        private readonly List<string> _draft = [];
        private readonly ItemRows _source;
        private readonly InspectorValueMode _mode;
        private IReadOnlyList<string> _observed;
        private int _detailIndex = -1;
        private long _detailRevision;
        private bool _rebuilding;
        private bool _stale;

        internal ComboItemsRow(DesignerSession session, ComboBox owner, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _section = section;
            _attachment = owner.Attachment;
            _observed = owner.Items;
            _source = new(_draft);
            _list.Items = _source;
            _list.SelectionChanged += (_, _) => SelectDetail();
            _detail.TextChanged += (_, _) =>
            {
                CaptureDetail();
                return default;
            };
            var add = MakeButton("Add");
            _mode = new("Items", "Default (empty)") { Change = Commit };
            _detail.ToolTipText = "Item text updates as you type. Escape discards an unaccepted draft.";
            session.BindInspectorCompletion(_detail, () => Commit(reset: false), IsCurrent, Cancel, multiline: true,
                dirty: () => !SameItemValues(_draft, _observed));
            add.Click += (_, _) => Add();
            _remove.Click += (_, _) => Remove();
            _up.Click += (_, _) => Move(-1);
            _down.Click += (_, _) => Move(1);
            var editButtons = CreatePropertyActions();
            editButtons.Controls.Add(add);
            editButtons.Controls.Add(_remove);
            editButtons.Controls.Add(_up);
            editButtons.Controls.Add(_down);
            Controls.Add(new Label { Text = "Items" });
            Controls.Add(_list);
            Controls.Add(_detail);
            Controls.Add(editButtons);
            Controls.Add(_mode);
            Controls.Add(_error);
            section.Controls.Add(this);
            Load(_observed);
        }

        private static Button MakeButton(string label) =>
            new() { Name = label.Replace(" ", "", StringComparison.Ordinal) + "ComboItems", Text = label, Style = ButtonStyle.Ghost };

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_owner, this, _section);

        internal void RefreshOwner(ComboBox combo)
        {
            if (ReferenceEquals(combo, _owner) && _owner.Attachment == _attachment &&
                _session.IsInspectorControlCurrent(combo, this, _section))
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            var current = _owner.Items;
            if (SameItemValues(current, _observed)) { return; }
            CaptureDetail();
            bool dirty = !SameItemValues(_draft, _observed);
            _observed = current;
            _mode.Observe(_session._document.Declaration(_owner, _comboItemsMember) is not null);
            if (dirty) { _stale = true; }
            else { Load(current); }
        }

        private void Load(IReadOnlyList<string> items)
        {
            int oldIndex = Math.Max(_detailIndex, 0);
            _draft.Clear();
            _draft.AddRange(items);
            _mode.Observe(_session._document.Declaration(_owner, _comboItemsMember) is not null);
            Rebuild(Math.Min(oldIndex, _draft.Count - 1));
            _stale = false;
        }

        private void CaptureDetail()
        {
            if (_detailIndex < 0 || _detailRevision == _detail.Document.Revision) { return; }
            _draft[_detailIndex] = _detail.Text;
            _detailRevision = _detail.Document.Revision;
            _source.ItemChanged(_detailIndex);
        }

        private ValueTask SelectDetail()
        {
            if (_rebuilding) { return default; }
            CaptureDetail();
            ShowDetail(_list.SelectedRanges.Count == 0 ? -1 : _list.SelectedRanges[0].Start);
            return default;
        }

        private void ShowDetail(int index)
        {
            _detailIndex = index;
            _detail.Enabled = index >= 0;
            _detail.Text = index < 0 ? string.Empty : _draft[index];
            _detailRevision = _detail.Document.Revision;
            _remove.Enabled = index >= 0;
            _up.Enabled = index > 0;
            _down.Enabled = index >= 0 && index < _draft.Count - 1;
        }

        private void Rebuild(int index)
        {
            _rebuilding = true;
            try
            {
                _source.Reset();
                if (index >= 0) { _list.Select(index); }
                ShowDetail(index);
            }
            finally { _rebuilding = false; }
        }

        private ValueTask Add()
        {
            if (!AdmitStructureEdit()) { return default; }
            CaptureDetail();
            int index = _detailIndex < 0 ? _draft.Count : _detailIndex + 1;
            _draft.Insert(index, string.Empty);
            Rebuild(index);
            var completed = Commit(reset: false);
            _ = _detail.Focus();
            return completed;
        }

        private ValueTask Remove()
        {
            if (!AdmitStructureEdit() || _detailIndex < 0) { return default; }
            _draft.RemoveAt(_detailIndex);
            Rebuild(Math.Min(_detailIndex, _draft.Count - 1));
            return Commit(reset: false);
        }

        private ValueTask Move(int offset)
        {
            if (!AdmitStructureEdit()) { return default; }
            int next = _detailIndex + offset;
            if (_detailIndex < 0 || (uint)next >= (uint)_draft.Count) { return default; }
            CaptureDetail();
            (_draft[_detailIndex], _draft[next]) = (_draft[next], _draft[_detailIndex]);
            Rebuild(next);
            return Commit(reset: false);
        }

        private bool AdmitStructureEdit()
        {
            if (!IsCurrent()) { return false; }
            Refresh();
            if (!_stale) { return true; }
            ShowError("The live items changed. Review the draft before editing the list.");
            return false;
        }

        private void Cancel()
        {
            _observed = _owner.Items;
            Load(_observed);
            ShowError(string.Empty);
        }

        private ValueTask Commit(bool reset)
        {
            Refresh();
            CaptureDetail();
            if (!reset && _stale)
            {
                _stale = false;
                ShowError("The live items changed. Review the draft and confirm it again.");
                return default;
            }
            if (_session.EditComboItems(_owner, this, _section, ShowError,
                reset ? Array.Empty<string>() : _draft, _attachment) && _session.IsInspectorControlCurrent(_owner, this, _section))
            {
                _observed = _owner.Items;
                Load(_observed);
            }
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private sealed class ItemRows(List<string> items) : ItemSource
        {
            public override int Count => items.Count;
            public override string GetText(int index) => items[index].Length == 0
                ? "(empty string)"
                : items[index].Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
            internal void Reset() => NotifyReset();
            internal void ItemChanged(int index) => NotifyChanged(index, 1);
        }
    }
}
