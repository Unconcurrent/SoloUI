using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class MenusPage
{
    public static Control Create() => new Notes();

    private sealed class Notes : Panel
    {
        private readonly TextArea _notes = new()
        {
            Dock = Edges.Fill,
            Text = "Keep a short note here. Right-click the editor for its text commands.",
        };
        private readonly ContextMenu _displayMenu;

        internal Notes()
        {
            var wrap = new MenuItem("&Word wrap") { Checked = true };
            wrap.Click += (_, _) => ToggleWrap(wrap);
            var clear = new MenuItem("&Clear note") { Shortcut = new Shortcut(Key.Delete, KeyModifiers.Primary) };
            clear.Click += (_, _) =>
            {
                _notes.Text = string.Empty;
                _notes.Focus();
                return default;
            };
            var undo = new MenuItem("&Undo");
            undo.Click += (_, _) => UndoAsync();
            var plain = new MenuItem("&Plain");
            plain.Click += (_, _) => SetSize(13);
            var large = new MenuItem("&Large");
            large.Click += (_, _) => SetSize(18);
            var bar = new MenuBar
            {
                Controls =
                [
                    new MenuItem("&Edit") { Submenu = new Menu { Controls = [undo, new Separator(), clear] } },
                    new MenuItem("&View")
                    {
                        Submenu = new Menu
                        {
                            Controls = [wrap, new MenuItem("&Text size") { Submenu = new Menu { Controls = [plain, large] } }],
                        },
                    },
                ],
            };

            var previewWrap = new MenuItem("&Word wrap") { Checked = true };
            previewWrap.Click += (_, _) =>
            {
                var action = ToggleWrap(wrap);
                previewWrap.Checked = wrap.Checked;
                return action;
            };
            _displayMenu = new ContextMenu { Controls = [previewWrap] };
            _displayMenu.Opening += (_, _) =>
            {
                previewWrap.Checked = wrap.Checked;
                return default;
            };
            Controls.Add(bar);
            Controls.Add(new Label { Dock = Edges.Top, Text = "Notes", Padding = new(12), ContextMenu = _displayMenu });
            Controls.Add(_notes);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _displayMenu.Dispose(); }
            base.Dispose(disposing);
        }

        private ValueTask ToggleWrap(MenuItem item)
        {
            item.Checked = !item.Checked;
            _notes.WordWrap = item.Checked;
            return default;
        }

        private ValueTask SetSize(float size)
        {
            _notes.Font = new Font(_notes.Font.Family, size);
            return default;
        }

        private async ValueTask UndoAsync()
        {
            if (_notes.GetCapability<IEditTarget>() is { } edit)
            {
                var result = await edit.UndoAsync();
                if (!result.IsSuccess) { _notes.ErrorText = result.Error.Message; }
            }
        }
    }
}
