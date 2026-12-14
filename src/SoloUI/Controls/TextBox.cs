// Design: TextBox.
// Look: ControlHeight field: 1 px Input border, Background fill, FieldPadding left and right, 13 Foreground.
//   Placeholder in MutedForeground while empty, also when focused. Focused: border Ring, no outer ring. Disabled:
//   border Input mixed 50 % toward Background and disabled text. Error: Destructive border and the message in
//   SmallFont below with SpacingUnit between. Password mode shows one bullet per grapheme. SPECIFICATION.md wins on
//   any conflict; sizes are logical units, colours are theme roles.
// Feel: I-beam cursor. Caret 1 wide in Foreground, blinking with the system blink time, or 530 ms on and off, solid
//   while typing and moving, and it stops blinking when the window is inactive. Selected text uses the theme's text
//   selection palette and its inactive fill without keyboard focus. Text scrolls only as far as needed to keep the caret visible.

using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>Edits one line of text and can mask it for password entry.</summary>
public class TextBox : TextField, ICellEditor<string>
{
    private bool? _password;

    internal bool? PasswordDeclaration => _password;
    internal int PasswordRevision { get; private set; }
    private StringFieldDraft _draft;

    /// <summary>Creates an empty field.</summary>
    public TextBox() : this(new TextDocument()) { }

    /// <summary>Creates a single-line view over a shared document.</summary>
    public TextBox(TextDocument document) : base(document, multiline: false) => _draft = new(document.GetText());

    string ICellEditor<string>.Value { get => _draft.Value; set => _draft.Begin(this, value); }

    ValueTask<Result<string, Exception>> ICellEditor<string>.CommitAsync(CancellationToken cancellationToken)
        => new(_draft.Commit(this, cancellationToken));

    void ICellEditor<string>.Cancel() => _draft.Cancel(this);

    /// <summary>Gets the document field's editable declarations.</summary>
    public static new DesignTable<TextBox> DesignInfo { get; } =
        DesignTable.Extend<TextBox>(TextField.DesignInfo, static () => new TextBox())
        .Value(nameof(Password), static field => field.Password, static (field, value) => field.Password = value,
            static (TextBox field, out bool value) => field.ReadPassword(out value),
            static field => field.ResetPassword(), CodeWriters.Boolean)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether the view shows one mask character per grapheme.</summary>
    public bool Password
    {
        get => Editing.Password;
        set => SetPassword(value);
    }

    /// <summary>Restores ordinary unmasked text entry.</summary>
    public void ResetPassword() => SetPassword(null);

    private void SetPassword(bool? value)
    {
        VerifyMutable();
        bool declarationChanged = _password != value;
        bool projectionChanged = Editing.Password != value.GetValueOrDefault();
        if (declarationChanged)
        {
            _password = value;
            PasswordRevision++;
        }
        Editing.Password = value.GetValueOrDefault();
        if (declarationChanged && !projectionChanged) { Window?.ActiveDesignSurface?.PasswordDeclarationChanged?.Invoke(this); }
    }

    private bool ReadPassword(out bool value)
    {
        value = _password.GetValueOrDefault();
        return _password.HasValue;
    }
}

