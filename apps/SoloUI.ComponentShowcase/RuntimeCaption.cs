using SoloUI.Text;
using TextVisual = SoloUI.Visuals.Text;

namespace SoloUI.ComponentShowcase;

/// <summary>A selectable caption authored outside the framework assembly.</summary>
internal sealed class RuntimeCaption : Control
{
    private readonly TextDocument _document = new(string.Empty);
    private readonly ValueChangeEvent<EventArgs> _changed;
    private bool _hasText;

    internal RuntimeCaption()
    {
        Focusable = true;
        PointerFocusable = false;
        TabStop = false;
        _changed = new ValueChangeEvent<EventArgs>(this);
        Composition.Add(new TextVisual(_document), CompositionLayer.Content);
        Composition.BindChangeNotification(_document, _changed);
    }

    public string Text
    {
        get => _document.GetText();
        set
        {
            VerifyMutable();
            ArgumentNullException.ThrowIfNull(value);
            _hasText = true;
            _document.Replace(0, _document.Length, value);
        }
    }

    public event UIHandler<EventArgs> TextChanged
    {
        add => _changed.Add(value);
        remove => _changed.Remove(value);
    }

    private void ResetText()
    {
        VerifyMutable();
        _hasText = false;
        _document.Replace(0, _document.Length, string.Empty);
    }

    public static new DesignTable<RuntimeCaption> DesignInfo { get; } = DesignTable.Extend<RuntimeCaption>(
            Control.DesignInfo, static () => new RuntimeCaption())
        .Value(nameof(Text), static owner => owner.Text, static (owner, value) => owner.Text = value,
            static (RuntimeCaption owner, out string value) =>
            {
                value = owner._hasText ? owner.Text : string.Empty;
                return owner._hasText;
            },
            static owner => owner.ResetText(), CodeWriters.StringLiteral)
        .Event<EventArgs>(nameof(TextChanged), static (owner, handler) => owner.TextChanged += handler,
            static (owner, handler) => owner.TextChanged -= handler, isDefault: true)
        .Build();

    public override DesignTable Design => DesignInfo;
}
