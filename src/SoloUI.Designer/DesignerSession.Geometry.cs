using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _hostedSizeMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.Size));
    private readonly List<GeometryRow> _geometryRows = [];

    internal (Func<SizeF> Read, Action<SizeF> Restore)? HostedSizePresentation { private get; set; }

    private SizeF? ReadHostedSizePresentation(object owner, DesignMember member) =>
        ReferenceEquals(owner, _original) && ReferenceEquals(member, _hostedSizeMember) &&
        HostedSizePresentation is { } presentation ? presentation.Read() : null;

    internal bool AuthorHostedWindowSize(SizeF size, SizeF previousPresentation)
    {
        if (!IsActive || _original.Host != _showing || _showing.IsRetiring ||
            !float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
        {
            return false;
        }
        try
        {
            var before = SnapshotProperty(_original, nameof(Control.Size));
            VerifyAuthoringOwner(_original, before.Member);
            before.Entry.SetValue(_original, size);
            if (!IsActive || _original.Host != _showing || _showing.IsRetiring) { return false; }
            RecordValueEdit(before, hostedSizeBefore: previousPresentation);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            _status.Text = error.Message;
            return false;
        }
    }

    private bool TryRecordHostedSize(ValueSnapshot before, ValueSnapshot after, SizeF? previousPresentation)
    {
        if (previousPresentation is not { } previous || HostedSizePresentation is not { } presentation) { return false; }
        var next = after.LiveValue is SizeF size ? size : SizeF.Empty;
        if (!SameValueSnapshot(before, after) || next != previous)
        {
            RecordEdit(session => ApplyHistory(session, after, before, previous),
                session => ApplyHistory(session, before, after, next));
            presentation.Restore(next);
        }
        return true;

        void ApplyHistory(DesignerSession session, ValueSnapshot expected, ValueSnapshot declaration, SizeF preference)
        {
            session.RestoreValue(expected, declaration);
            presentation.Restore(preference);
        }
    }
    private GeometryReadout? _geometryReadout;

    private bool TryAddGeometryRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not Control control || !Control.DesignInfo.Members.Contains(member)) { return false; }
        bool stock = member.Name switch
        {
            nameof(Control.Location) => _catalog.UsesStockPointEditor,
            nameof(Control.Size) or nameof(Control.MinimumSize) or nameof(Control.MaximumSize) => _catalog.UsesStockSizeEditor,
            _ => false,
        };
        if (!stock) { return false; }
        _geometryRows.Add(new(this, control, member, entry, section));
        return true;
    }

    private sealed class GeometryRow : InspectorColumns
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly bool _position;
        private readonly NumericBox _first;
        private readonly NumericBox _second;
        private readonly InspectorValueMode _mode;
        private readonly Label _error = new() { Wrapping = Text.TextWrapping.Wrap, Visible = false };
        private Basis _live;
        private int _liveRevision;
        private int _draftRevision;
        private string _acceptedFirst = string.Empty;
        private string _acceptedSecond = string.Empty;

        internal GeometryRow(DesignerSession session, Control target, DesignMember member, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _member = member;
            _entry = entry;
            _section = section;
            _position = member.Name == nameof(Control.Location);
            Name = "Property" + member.Name;
            string first = _position ? "X" : "Width";
            string second = _position ? "Y" : "Height";
            _first = NumberField(first);
            _second = NumberField(second);
            _error.Name = "GeometryError" + member.Name;
            string title = member.Name switch
            {
                nameof(Control.MinimumSize) => "Minimum size",
                nameof(Control.MaximumSize) => "Maximum size",
                _ => member.Name,
            };
            var pair = new Grid { Columns = 2, HorizontalAlignment = Alignment.Stretch };
            pair.Controls.Add(Column(first, _first));
            pair.Controls.Add(Column(second, _second));
            string? hint = member.Name switch
            {
                nameof(Control.Size) when target is Window => "0 keeps the confirmed axis while shown.",
                nameof(Control.Size) => "0 sizes that axis to content.",
                nameof(Control.MinimumSize) => "0 means no minimum.",
                nameof(Control.MaximumSize) => "0 means unbounded.",
                _ => null,
            };
            bool automatic = member.Name == nameof(Control.Size) && target is not global::SoloUI.Window;
            _mode = new(member.Name, automatic ? "Automatic" : "Default")
            {
                Change = inherit =>
                {
                    Commit(reset: inherit);
                    return default;
                },
            };
            AddRow(title, pair, _mode);
            if (hint is not null) { Controls.Add(new Label { Text = hint, Wrapping = Text.TextWrapping.Wrap }); }
            Controls.Add(_error);
            KeyDown += (_, args) =>
            {
                if (args.Handled || args.IsRepeat || (!_first.IsFocused && !_second.IsFocused)) { return default; }
                switch (args.Key)
                {
                    case Key.Enter or Key.NumpadEnter:
                        args.Handled = true;
                        Commit(reset: false);
                        break;
                    case Key.Escape when IsDirty:
                        args.Handled = true;
                        Observe(Read());
                        Accept();
                        break;
                }
                return default;
            };
            section.Controls.Add(this);
            session.TrackInspectorDraft(this, () => IsDirty, () => { _ = FinishOnSelectionChange(); return default; });
            Observe(Read());
            Accept();
        }

        private NumericBox NumberField(string field) =>
            new(Step) { Name = Name + field, HorizontalAlignment = Alignment.Stretch };

        private void Step(NumericBox field, int steps)
        {
            if (!TryRead(field, out float current)) { return; }
            float requested = StepValue(current, steps);
            if (!float.IsFinite(requested) || requested == current) { return; }
            field.Text = requested.ToString("R", CultureInfo.InvariantCulture);
            Commit(reset: false);
        }

        private float StepValue(float current, int steps) => _position ? current + steps : MathF.Max(0, current + steps);

        private StackPanel Column(string label, NumericBox field) =>
            new()
            {
                HorizontalAlignment = Alignment.Stretch,
                Controls =
                [
                    new InspectorScrubLabel(label, field, StepValue, () => Commit(reset: false)) { Name = field.Name + "Adjust" },
                    field,
                ],
            };

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        private bool IsDirty => _first.Text != _acceptedFirst || _second.Text != _acceptedSecond;
        internal bool NeedsRefresh => IsCurrent && Read() != _live;

        internal bool FinishOnSelectionChange()
        {
            if (!IsCurrent || !IsDirty) { return true; }
            Commit(reset: false);
            return !IsDirty;
        }

        internal override void FocusLeft()
        {
            _ = FinishOnSelectionChange();
            base.FocusLeft();
        }

        internal void Refresh()
        {
            if (!NeedsRefresh) { return; }
            Observe(Read());
            if (!IsDirty) { Accept(); }
        }

        private Basis Read()
        {
            object? value = _entry.Read(_target);
            var pair = value is PointF point ? new SizeF(point.X, point.Y) : (SizeF)value!;
            return new(pair, _entry.TryReadDeclared(_target, out _), _target.Attachment);
        }

        private void Observe(Basis current)
        {
            _live = current;
            _liveRevision++;
        }

        private void Accept(bool preserveDraft = false)
        {
            _draftRevision = _liveRevision;
            _mode.Observe(_live.Declared);
            _acceptedFirst = AcceptField(_first, _live.Pair.Width);
            _acceptedSecond = AcceptField(_second, _live.Pair.Height);
            _first.ErrorText = _second.ErrorText = string.Empty;
            ShowError(string.Empty);

            string AcceptField(NumericBox field, float value)
            {
                if (!preserveDraft || !TryRead(field, out float draft) || draft != value)
                {
                    field.Text = value.ToString("R", CultureInfo.InvariantCulture);
                }
                return field.Text;
            }
        }

        private void Commit(bool reset)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError)) { return; }
            var current = Read();
            if (current != _live) { Observe(current); }
            if (reset)
            {
                if (_session.EditValue(_target, _member, _entry, this, _section, ShowError, () => _entry.Reset(_target)))
                {
                    Observe(Read());
                    Accept();
                }
                return;
            }
            if (_draftRevision != _liveRevision)
            {
                _draftRevision = _liveRevision;
                ShowError("The live request changed. Review the pair and press Enter to confirm.");
                return;
            }
            ShowError(string.Empty);
            bool firstValid = TryRead(_first, out float first);
            bool secondValid = TryRead(_second, out float second);
            if (!firstValid || !secondValid) { return; }
            object request = _position ? new PointF(first, second) : new SizeF(first, second);
            if (_session.EditValue(_target, _member, _entry, this, _section, ShowError, () => _entry.SetValue(_target, request)))
            {
                Observe(Read());
                Accept(preserveDraft: true);
            }
        }

        private bool TryRead(NumericBox field, out float value)
        {
            string text = field.Text;
            // The numeric parser tolerates trailing NUL, which is invalid draft text.
            bool valid = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !text.Contains('\0', StringComparison.Ordinal) && float.IsFinite(value) && (_position || value >= 0);
            field.ErrorText = valid ? string.Empty : _position ? "Enter a finite number." : "Enter a nonnegative finite number.";
            return valid;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Basis(SizeF Pair, bool Declared, int Attachment);
    }
}
