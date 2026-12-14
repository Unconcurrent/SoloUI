using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class ActionFormPage
{
    public static Control Create()
    {
        var name = new TextBox { Name = "ContactName", Placeholder = "Name" };
        var language = new ComboBox
        {
            Name = "ContactLanguage",
            Items = ["English", "Romanian", "Ukrainian"],
            Editable = true,
            SelectedIndex = 0,
        };
        var status = new Label { Name = "ContactStatus" };
        var apply = new MenuItem("&Apply") { Shortcut = new Shortcut(Key.Enter, KeyModifiers.Primary) };
        var select = new MenuItem("Select &name");
        var undo = new MenuItem("&Undo name");
        var saveDraft = new MenuItem("Save &draft");
        var copy = new MenuItem("&Copy summary");
        var save = new SplitButton
        {
            Name = "ApplyContact",
            Text = "Apply",
            Menu = new Menu { Controls = [saveDraft, copy] },
        };
        var bar = new MenuBar
        {
            Controls =
            [
                new MenuItem("&Contact") { Submenu = new Menu { Controls = [apply] } },
                new MenuItem("&Edit") { Submenu = new Menu { Controls = [select, undo] } },
            ],
        };

        async ValueTask Apply()
        {
            name.ErrorText = string.IsNullOrWhiteSpace(name.Text) ? "Enter a contact name." : string.Empty;
            var choice = await language.CommitAsync();
            language.ErrorText = choice.IsSuccess ? string.Empty : choice.Error.Message;
            if (choice.IsSuccess && name.ErrorText.Length == 0)
            {
                status.Text = $"Applied {name.Text} · {choice.Value}";
                return;
            }

            status.Text = choice.IsSuccess ? "The form has an incomplete name." : $"Choice validation failed: {choice.Error.Message}";
        }

        apply.Click += (_, _) => Apply();
        save.Click += (_, _) => Apply();
        string Summary() => $"{name.Text} · {language.Text}";
        saveDraft.Click += (_, _) =>
        {
            status.Text = $"Draft · {Summary()}";
            return default;
        };
        copy.Click += (_, _) =>
        {
            var copied = Application.Current?.Clipboard.SetText(Summary());
            status.Text = copied is { IsSuccess: true } ? "Copied contact summary." : "Clipboard is unavailable.";
            return default;
        };
        select.Click += (_, _) =>
        {
            name.GetCapability<ICopyTarget>()?.SelectAll();
            return default;
        };
        undo.Click += async (_, _) =>
        {
            if (name.GetCapability<IEditTarget>() is { } editor)
            {
                var result = await editor.UndoAsync();
                status.Text = result.IsSuccess
                    ? result.Value ? "Undid the last edit." : "There is no edit to undo."
                    : result.Error.Message;
            }
        };

        return new Panel
        {
            Controls =
            [
                bar,
                new Grid
                {
                    Dock = Edges.Fill,
                    Padding = new Thickness(16),
                    Columns = 2,
                    ColumnWidths = [GridLength.Auto],
                    Controls =
                    [
                        new Label { Text = "Contact name", Margin = new(0, 0, 12, 8) },
                        name,
                        new Label { Text = "Language", Margin = new(0, 0, 12, 8) },
                        language,
                        save,
                        status,
                    ],
                },
            ],
        };
    }
}
