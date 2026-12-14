using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal sealed class SelectionPage : StackPanel
{
    private readonly Label _preview = new() { SelectionBoundary = TextSelectionBoundary.Disabled, Wrapping = TextWrapping.Wrap };

    internal SelectionPage()
    {
        Padding = new(16);
        Spacing = 12;
        Controls.Add(new Label
        {
            Text = "Drag across the invoice and note. The preview shows the text that Copy will use.",
            Wrapping = TextWrapping.Wrap,
            SelectionBoundary = TextSelectionBoundary.Disabled,
        });
        Controls.Add(new StackPanel
        {
            Spacing = 8,
            SelectionBoundary = TextSelectionBoundary.ControlAndChildren,
            Controls =
            [
                new Label { Text = "Invoice 1042" },
                new SelectableNote { Text = "Payment due in 30 days. Thank you for your order." },
            ],
        });
        Controls.Add(new Separator());
        Controls.Add(_preview);
    }

    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        window.TextSelectionChanged += UpdatePreview;
    }

    protected override void OnDetached(Window window)
    {
        window.TextSelectionChanged -= UpdatePreview;
        base.OnDetached(window);
    }

    private ValueTask UpdatePreview(object sender, EventArgs e)
    {
        if (sender is Window window) { _preview.Text = window.GetSelectedText(); }
        return default;
    }

    private sealed class SelectableNote : Control
    {
        private readonly TextDocument _document = new();
        private readonly ValueChangeEvent<EventArgs> _changed;

        internal SelectableNote()
        {
            Focusable = true;
            PointerFocusable = false;
            _changed = new(this);
            Composition.Add(new SoloUI.Visuals.Box { Border = true }, CompositionLayer.Background);
            Composition.Add(new TextPart(_document) { Wrapping = TextWrapping.Wrap }, CompositionLayer.Content);
            Composition.BindChangeNotification(_document, _changed);
        }

        public static new DesignTable<SelectableNote> DesignInfo { get; } =
            DesignTable.Extend<SelectableNote>(Control.DesignInfo, static () => new SelectableNote())
                .Value(nameof(Text), static note => note.Text, static (note, value) => note.Text = value,
                    static (SelectableNote note, out string value) => (value = note.Text).Length != 0,
                    static note => note.Text = string.Empty, CodeWriters.StringLiteral)
                .Event<EventArgs>(nameof(TextChanged), static (note, handler) => note.TextChanged += handler,
                    static (note, handler) => note.TextChanged -= handler, isDefault: true)
                .Build();

        public override DesignTable Design => DesignInfo;

        public string Text
        {
            get => _document.GetText();
            set
            {
                VerifyMutable();
                ArgumentNullException.ThrowIfNull(value);
                _document.Replace(0, _document.Length, value);
            }
        }

        public event UIHandler<EventArgs> TextChanged
        {
            add => _changed.Add(value);
            remove => _changed.Remove(value);
        }

        protected override Color DefaultBackColor(Theme theme) => theme.Card;

        protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.FieldPadding, metrics.SpacingUnit);
    }
}
