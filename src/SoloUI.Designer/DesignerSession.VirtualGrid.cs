using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _virtualGridItemSize = VirtualGridMember(nameof(VirtualGridView.ItemSize));
    private static readonly DesignMember _virtualGridItemGap = VirtualGridMember(nameof(VirtualGridView.ItemGap));

    private static DesignMember VirtualGridMember(string name) =>
        VirtualGridView.DesignInfo.Members.Single(member => member.Name == name);

    private static bool IsVirtualGridMember(DesignMember member) =>
        ReferenceEquals(member, _virtualGridItemSize) || ReferenceEquals(member, _virtualGridItemGap);

    private bool TryAddVirtualGridRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not VirtualGridView grid || !IsVirtualGridMember(member)) { return false; }
        var row = new VirtualGridRow(this, grid, member, entry, section);
        section.Controls.Add(row);
        row.Refresh();
        return true;
    }

    private static int VirtualGridRevision(VirtualGridView grid, DesignMember member) =>
        ReferenceEquals(member, _virtualGridItemSize) ? grid.ItemSizeRevision : grid.ItemGapRevision;

    private static object? VirtualGridDeclaration(VirtualGridView grid, IDesignValue entry) =>
        entry.TryReadDeclared(grid, out var value) ? value : null;

    private static void ChangeVirtualGridRequest(VirtualGridView grid, DesignMember member, IDesignValue entry, object? request)
    {
        int attachment = grid.Attachment;
        int revision = VirtualGridRevision(grid, member) + (Equals(VirtualGridDeclaration(grid, entry), request) ? 0 : 1);
        if (request is null) { entry.Reset(grid); }
        else { entry.SetValue(grid, request); }
        if (grid.Attachment != attachment) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (VirtualGridRevision(grid, member) != revision || !Equals(VirtualGridDeclaration(grid, entry), request))
        {
            throw new StaleHistoryException("The application changed the tile request during the edit.");
        }
    }

    private sealed class VirtualGridRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly VirtualGridView _grid;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly Label _declaration = new();
        private readonly Label _saved = new() { Visible = false };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly NumericBox? _first;
        private readonly NumericBox? _second;
        private readonly InspectorValueMode _mode;
        private readonly StackPanel? _registeredSlot;
        private PropertyEditor? _registered;
        private long _acceptedFirst;
        private long _acceptedSecond;
        private Basis _observed;
        private Basis? _shown;
        private bool _refreshQueued;
        private int _request;

        internal VirtualGridRow(DesignerSession session, VirtualGridView grid, DesignMember member, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _grid = grid;
            _member = member;
            _entry = entry;
            _section = section;
            _attachment = grid.Attachment;
            _observed = Read();

            bool size = ReferenceEquals(member, _virtualGridItemSize);
            Name = "TileRequest" + member.Name;
            _declaration.Name = "Request" + member.Name;
            _saved.Name = "Saved" + member.Name;
            _error.Name = member.Name + "Error";
            Controls.Add(new Label { Text = size ? "Item size" : "Item gap" });

            _mode = new(member.Name, "Default") { Change = ChangeMode };
            if (size ? session._catalog.UsesStockSizeEditor : session._catalog.UsesStockSingleEditor)
            {
                _first = CreateStockField(size ? "Width" : string.Empty, size ? 1 : 0);
                if (size)
                {
                    _second = CreateStockField("Height", 1);
                    Controls.Add(new Grid
                    {
                        Columns = 2,
                        Controls = [NumberColumn("Width", _first), NumberColumn("Height", _second)],
                    });
                }
                else { Controls.Add(_first); }
                session.TrackInspectorDraft(this, () => IsDirty, ApplyStock);
            }
            else
            {
                _registeredSlot = new StackPanel();
                Controls.Add(_registeredSlot);
                _registered = AddRegistered(_registeredSlot);
            }
            Controls.Add(_mode);
            Controls.Add(_declaration);
            Controls.Add(_saved);
            Controls.Add(_error);
            grid.ItemRequestChanged += QueueRefresh;
        }

        private static StackPanel NumberColumn(string caption, NumericBox field) =>
            new() { Controls = [new Label { Text = caption }, field] };

        private NumericBox CreateStockField(string suffix, float minimum)
        {
            var field = new NumericBox((input, steps) =>
            {
                if (TryNumber(input, minimum, out float value)) { input.Text = Format(Math.Clamp(value + steps, minimum, float.MaxValue)); }
            })
            {
                Name = "Property" + _member.Name + suffix,
                HorizontalAlignment = Alignment.Stretch,
            };
            _session.BindInspectorCompletion(field, ApplyStock, () => !IsDisposed, () => AcceptStock(Read()));
            return field;
        }

        private PropertyEditor? AddRegistered(StackPanel slot)
        {
            PropertyEditor? editor;
            try { editor = _session.CreatePropertyEditor(_member, _entry, _entry.Read(_grid), multiline: false); }
            catch (ArgumentException failure)
            {
                slot.Controls.Add(new Label { Text = failure.Message });
                return null;
            }
            if (editor is null) { return null; }

            editor.Control.Name = "Property" + _member.Name;
            slot.Controls.Add(editor.Control);
            _session.TrackPropertyDraft(editor, () => ApplyRegistered(editor));
            _session.BindInspectorCompletion(editor.Control, () => ApplyRegistered(editor), () => !editor.Control.IsDisposed);
            return editor;
        }

        private ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int submitted = ++_request;
            void Error(string message) => editor.ErrorText = message;
            return _session.ApplyGuardedDraftAsync(editor, () => submitted == _request && Admit(Error),
                value => Commit(value, Error), () => editor.Accept(_entry, _grid));
        }

        private ValueTask ApplyStock()
        {
            if (_first is not { } first || !Admit(ShowError)) { return default; }
            ShowError(string.Empty);
            bool firstValid = TryNumber(first, _second is null ? 0 : 1, out float widthOrGap);
            if (_second is { } height)
            {
                bool secondValid = TryNumber(height, 1, out float requestedHeight);
                if (firstValid && secondValid) { CommitStock(new SizeF(widthOrGap, requestedHeight)); }
            }
            else if (firstValid) { CommitStock(widthOrGap); }
            return default;
        }

        private static bool TryNumber(NumericBox field, float minimum, out float value)
        {
            string text = field.Text;
            bool valid = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !text.Contains('\0', StringComparison.Ordinal) && float.IsFinite(value) && value >= minimum &&
                (value != 0 || !HasNonzeroSignificand(text));
            field.ErrorText = valid ? string.Empty :
                minimum == 0 ? "Enter zero or a representable positive gap." : "Enter a finite size of at least 1.";
            return valid;
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return _first is not null ? ApplyStock() : _registered is { } editor ? ApplyRegistered(editor) : default; }
            _request++;
            if (_registeredSlot is not { } slot)
            {
                CommitStock(null);
            }
            else if (Commit(null, ShowError))
            {
                while (slot.Controls.Count != 0)
                {
                    var child = slot.Controls[0];
                    slot.Controls.RemoveAt(0);
                    child.Dispose();
                }
                _registered = AddRegistered(slot);
            }
            return default;
        }

        private void CommitStock(object? request)
        {
            if (Commit(request, ShowError)) { AcceptStock(Read(), request is not null); }
        }

        private bool Admit(Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            var current = Read();
            if (_observed == current) { return true; }
            _observed = current;
            showError("The live tile request changed. Review the values and press Enter again.");
            return false;
        }

        private bool CanEdit(Action<string> showError)
        {
            if (!_session.CanEdit(_grid, this, _section, showError, _member)) { return false; }
            if (_grid.Attachment == _attachment) { return true; }
            showError(_retiredObjectMessage);
            return false;
        }

        private bool Commit(object? request, Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            bool accepted = _session.EditValue(_grid, _member, _entry, this, _section, showError,
                () => ChangeVirtualGridRequest(_grid, _member, _entry, request), ownerAttachment: _attachment);
            if (accepted) { _observed = Read(); }
            Refresh();
            return accepted;
        }

        private Basis Read() => new(_entry.Read(_grid), _entry.TryReadDeclared(_grid, out _),
            _session._document.Declaration(_grid, _member)?.Value, VirtualGridRevision(_grid, _member));

        private void QueueRefresh()
        {
            if (_refreshQueued) { return; }
            _refreshQueued = true;
            _session._showing.Application.Dispatcher.Post(() =>
            {
                _refreshQueued = false;
                Refresh();
            });
        }

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_grid, this, _section) || _grid.Attachment != _attachment) { return; }
            var state = Read();
            if (_shown == state) { return; }
            bool firstShown = !_shown.HasValue;
            _shown = state;
            _mode.Observe(state.Declared);
            _declaration.Text = (state.Declared ? "Explicit: " : "Default: ") + Format(state.Request);
            _saved.Visible = !Equals(state.Declared ? state.Request : null, state.Saved);
            if (_saved.Visible) { _saved.Text = "Saved: " + Format(state.Saved); }
            if (_first is not null && (firstShown || !IsDirty)) { AcceptStock(state, keepEquivalent: !firstShown); }
        }

        private bool IsDirty => _first?.Document.Revision != _acceptedFirst ||
            (_second is not null && _second.Document.Revision != _acceptedSecond);

        private void AcceptStock(Basis state, bool keepEquivalent = false)
        {
            if (_first is not { } first) { return; }
            _observed = state;
            var widthOrGap = state.Request is SizeF size ? size.Width : state.Request;
            AcceptField(first, widthOrGap, _second is null ? 0 : 1, keepEquivalent);
            first.ErrorText = string.Empty;
            _acceptedFirst = first.Document.Revision;
            if (_second is { } second && state.Request is SizeF pair)
            {
                AcceptField(second, pair.Height, 1, keepEquivalent);
                second.ErrorText = string.Empty;
                _acceptedSecond = second.Document.Revision;
            }
        }

        private static void AcceptField(NumericBox input, object? requested, float minimum, bool keepEquivalent) =>
            InspectorDraftText.Accept(input, Format(requested), keepEquivalent && requested is float accepted &&
                TryNumber(input, minimum, out float draft) && accepted == draft);

        private static string Format(object? value) => value switch
        {
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            SizeF size => FormattableString.Invariant($"{size.Width:R} × {size.Height:R}"),
            _ => "Default",
        };

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _grid.ItemRequestChanged -= QueueRefresh; }
            base.Dispose(disposing);
        }

        private readonly record struct Basis(object? Request, bool Declared, object? Saved, int Revision);
    }
}
