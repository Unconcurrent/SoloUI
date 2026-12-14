using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.DesignerDemo;

internal enum BadgeKind
{
    Neutral,
    Important,
}

internal sealed class DesignerBadge : Button
{
    private BadgeKind? _kind;
    private long _kindRevision;

    public static new DesignTable<DesignerBadge> DesignInfo { get; } =
        DesignTable.Extend<DesignerBadge>(Button.DesignInfo, static () => new DesignerBadge())
            .RevisionedValue(nameof(Kind), static badge => badge.Kind, static (badge, value) => badge.Kind = value,
                static (DesignerBadge badge, out BadgeKind value) => badge.ReadKind(out value),
                static badge => badge.AssignKind(null),
                static (_, value) => $"global::SoloUI.ComponentShowcase.DesignerDemo.BadgeKind.{value}",
                static badge => badge._kindRevision)
            .Build();

    public DesignerBadge() : base(typeof(Button), typeof(DesignerBadge)) { }

    public override DesignTable Design => DesignInfo;

    public BadgeKind Kind
    {
        get => _kind ?? BadgeKind.Neutral;
        set
        {
            if (!Enum.IsDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            AssignKind(value);
        }
    }

    protected override Color DefaultBackColor(Theme theme) => Kind == BadgeKind.Important ? theme.Destructive : theme.Secondary;

    protected override Color DefaultForeColor(Theme theme) =>
        Kind == BadgeKind.Important ? theme.DestructiveForeground : theme.SecondaryForeground;

    internal static DesignerBadge CreateToolboxPreview()
    {
        var badge = new DesignerBadge { Name = "PreviewDesignerBadge", Text = "Neutral badge" };
        badge.Click += (_, _) =>
        {
            badge.Kind = badge.Kind == BadgeKind.Neutral ? BadgeKind.Important : BadgeKind.Neutral;
            badge.Text = badge.Kind == BadgeKind.Important ? "Important badge" : "Neutral badge";
            return default;
        };
        return badge;
    }

    internal static CellEditorBinding<BadgeKind> CreateEditor()
    {
        var choice = new ComboBox { Items = ["Neutral", "Important"] };
        return new(choice, new BadgeDraft(choice));
    }

    private void AssignKind(BadgeKind? value)
    {
        VerifyMutable();
        if (_kind == value) { return; }
        _kind = value;
        _kindRevision++;
        // Kind changes the two color roles. The Button face and caption read them during paint.
        Invalidate(Affects.Paint);
    }

    private bool ReadKind(out BadgeKind value)
    {
        value = Kind;
        return _kind.HasValue;
    }

    private sealed class BadgeDraft(ComboBox choice) : ICellEditor<BadgeKind>
    {
        private BadgeKind _accepted;

        public BadgeKind Value
        {
            get => _accepted;
            set
            {
                _accepted = value;
                choice.SelectedIndex = (int)value;
            }
        }

        public string ErrorText { get => choice.ErrorText; set => choice.ErrorText = value; }
        public bool IsBusy => choice.IsBusy;

        public async ValueTask<Result<BadgeKind, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            var result = await choice.CommitAsync(cancellationToken);
            if (!result.IsSuccess) { return new(result.Error); }
            _accepted = (BadgeKind)choice.SelectedIndex;
            return new(_accepted);
        }

        public void Cancel() => choice.SelectedIndex = (int)_accepted;
    }
}
