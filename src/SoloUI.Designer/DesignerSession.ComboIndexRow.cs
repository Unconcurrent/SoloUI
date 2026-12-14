using System.Globalization;
using System.Text;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class ComboIndexRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ComboBox _owner;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _input = new() { Name = "PropertySelectedIndex" };
        private readonly Label _error = new() { Visible = false, Wrapping = TextWrapping.Wrap };
        private readonly Label _committed = new() { Name = "ComboCommittedChoice", Wrapping = TextWrapping.Wrap };
        private ComboIndexBasis _observed;
        private bool _committing;

        internal ComboIndexRow(DesignerSession session, ComboBox owner, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _section = section;
            _attachment = owner.Attachment;
            _observed = session.ReadComboIndexBasis(owner);
            _input.OpenChoices = Open;
            Controls.Add(new Label { Text = "Selected item" });
            Controls.Add(_committed);
            Controls.Add(_input);
            Controls.Add(_error);
            section.Controls.Add(this);
            ShowChoices();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);

        internal void RefreshOwner(ComboBox owner)
        {
            if (ReferenceEquals(owner, _owner) && !_committing && IsCurrent) { Refresh(); }
        }

        private void Refresh()
        {
            var current = _session.ReadComboIndexBasis(_owner);
            if (SameComboIndexBasis(current, _observed)) { return; }
            _observed = current;
            ShowChoices();
        }

        private void ShowChoices()
        {
            int liveIndex = _observed.Index;
            int savedIndex = _observed.Saved.Index?.Value is int index ? index : -1;
            string? liveCaption = CaptionAt(_observed.Items, liveIndex);
            string? savedCaption = CaptionAt(_observed.Saved.Items?.Value as IReadOnlyList<string>, savedIndex);
            string live = Describe(liveIndex, liveCaption);
            bool same = liveIndex == savedIndex && string.Equals(liveCaption, savedCaption, StringComparison.Ordinal);
            _committed.Text = same ? "Live and saved: " + live : "Live: " + live + "\nSaved: " + Describe(savedIndex, savedCaption);
            _input.Text = live;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!IsCurrent || _input.Choices.IsOpen) { return default; }
            Refresh();
            var basis = _observed;
            var commands = _input.Choices.Controls;
            while (commands.Count != 0)
            {
                var old = commands[^1];
                commands.RemoveAt(commands.Count - 1);
                old.Dispose();
            }
            for (int index = -1; index < basis.Items.Count; index++)
            {
                int target = index;
                var item = new MenuItem(Describe(index, CaptionAt(basis.Items, index)))
                {
                    Checked = basis.Index == index,
                    Enabled = ComboIndexProblem(basis, index) is null,
                };
                item.Click += (_, _) => Commit(target, basis);
                commands.Add(item);
            }
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_input.Choices, _input, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            return default;
        }

        private static string? CaptionAt(IReadOnlyList<string>? items, int index) =>
            items is not null && (uint)index < (uint)items.Count ? items[index] : null;

        private static string Describe(int index, string? caption)
        {
            if (index == -1) { return "No selection"; }
            string label = index.ToString(CultureInfo.InvariantCulture);
            if (caption is null) { return label + " (unavailable)"; }
            return label + ": " + (caption.Length == 0 ? "(empty string)" : QuoteCaption(caption));
        }

        private static string QuoteCaption(string caption)
        {
            var display = new StringBuilder(caption.Length + 2).Append('"');
            foreach (char unit in caption)
            {
                _ = unit switch
                {
                    '\\' => display.Append(@"\\"),
                    '"' => display.Append("\\\""),
                    '\0' => display.Append(@"\0"),
                    '\r' => display.Append(@"\r"),
                    '\n' => display.Append(@"\n"),
                    '\t' => display.Append(@"\t"),
                    _ when char.IsControl(unit) || unit is '\u2028' or '\u2029' =>
                        display.Append(CultureInfo.InvariantCulture, $"\\u{(int)unit:x4}"),
                    _ => display.Append(unit),
                };
            }
            return display.Append('"').ToString();
        }

        private ValueTask Commit(int index, ComboIndexBasis basis)
        {
            if (!IsCurrent) { return default; }
            Refresh();
            if (!SameComboIndexBasis(_observed, basis))
            {
                ShowError("The live or saved items changed. Open the choices and select again.");
                return default;
            }

            _committing = true;
            try
            {
                if (_session.EditComboIndex(_owner, this, _section, ShowError, index, _attachment) && IsCurrent)
                {
                    Refresh();
                }
            }
            finally { _committing = false; }
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }
    }
}
