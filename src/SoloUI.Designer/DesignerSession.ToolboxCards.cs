using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void BuildToolboxGroup(params (DesignTable Table, Func<Control> Create)[] recipes)
    {
        foreach (var (table, create) in recipes)
        {
            var entry = _catalog.Toolbox.Single(candidate => ReferenceEquals(candidate.Table, table));
            var registered = _catalog.ReadToolboxPreview(table);
            var createTry = registered is null ? ReadStockToolboxTry(table) : null;
            _toolboxCards.Add(CreateToolboxCard(entry, registered ?? create, hasRecipe: true, createTry));
        }
    }

    private Grid BuildToolboxGrid()
    {
        BuildStockToolboxCards();
        foreach (var entry in _catalog.Toolbox)
        {
            if (!_toolboxCards.Any(card => ReferenceEquals(card.Entry, entry)))
            {
                var create = _catalog.ReadToolboxPreview(entry.Table);
                _toolboxCards.Add(CreateToolboxCard(entry, create ?? (() => new Label { Text = entry.DisplayName }),
                    hasRecipe: create is not null, createTry: null));
            }
        }
        return new Grid { Columns = 2, Controls = [.. _toolboxCards.Select(card => card.Cell)] };
    }

    private ToolboxCard CreateToolboxCard(DesignCatalog.ToolboxEntry entry, Func<Control> create, bool hasRecipe,
        Func<Control>? createTry)
    {
        if (_catalog.ReadToolboxButtonPlacement(entry.Table) is not { } placement)
        {
            return new(this, entry, create, hasRecipe, createTry);
        }
        return new(this, entry, () => CreateRegisteredStackButton(entry, placement, specimen: true),
            createTry: _catalog.ReadToolboxPreview(entry.Table));
    }

    private void SelectToolboxEntry(DesignCatalog.ToolboxEntry entry)
    {
        if (!IsFilteredToolboxEntry(entry)) { return; }
        _toolboxChoice = entry;
        RefreshOwnedContentCommand();
    }

    private static bool IsCompactToolboxEntry(Type type) =>
        type == typeof(Button) || type == typeof(Slider) || type == typeof(CheckBox) ||
        type == typeof(TextBox) || type == typeof(Toggle) || type == typeof(ToggleButton) ||
        type == typeof(ComboBox) || type == typeof(NumericBox) || type == typeof(ProgressBar);

    private sealed class ToolboxCard : Panel
    {
        internal ToolboxCard(DesignerSession session, DesignCatalog.ToolboxEntry entry, Func<Control> create,
            bool hasRecipe = true, Func<Control>? createTry = null)
        {
            Entry = entry;
            HasRecipe = hasRecipe;
            Create = create;
            CreateTry = createTry;
            Name = "Example" + entry.DisplayName;
            Padding = new Thickness(8);
            Margin = new Thickness(4);
            HorizontalAlignment = Alignment.Stretch;
            bool compact = IsCompactToolboxEntry(entry.Type);
            bool shortTry = createTry is not null && !UsesToolboxBackground(entry.Table) &&
                entry.Type != typeof(TabPage) && entry.Type != typeof(TextArea);
            float previewHeight = compact ? 42 : typeof(ChartControl).IsAssignableFrom(entry.Type) ? 168 : shortTry ? 72 : 124;
            PreviewSlot = new(session, this)
            {
                Size = new SizeF(0, previewHeight),
                HorizontalAlignment = Alignment.Stretch,
            };
            var body = new StackPanel
            {
                Dock = Edges.Fill,
                Spacing = 5,
                Controls = [new Label { Text = entry.DisplayName }, PreviewSlot],
            };
            if (entry.IsControl || IsSemanticToolboxModel(entry))
            {
                var tryInput = new ToggleButton { Text = "Try", Style = ButtonStyle.Ghost, Visible = false };
                tryInput.Click += (_, _) =>
                {
                    session.ChangeToolboxTry(this);
                    PreviewSlot.Specimen.Visible = !tryInput.Checked;
                    tryInput.Text = tryInput.Checked ? "Done trying" : "Try";
                    return default;
                };
                body.Controls.Add(tryInput);
                TryInput = tryInput;
            }
            Controls.Add(body);
            Cell = new GridCell<Control> { Content = this, ColumnSpan = compact ? 1 : 2 };
        }

        internal DesignCatalog.ToolboxEntry Entry { get; }
        internal Func<Control> Create { get; }
        internal Func<Control>? CreateTry { get; }
        internal bool HasRecipe { get; }
        internal bool HasRenderedSpecimen { get; set; }
        internal GridCell<Control> Cell { get; }
        internal ToolboxSpecimenSlot PreviewSlot { get; }
        internal ToggleButton? TryInput { get; }
        internal bool Presented { get; set; }
        internal int Visit { get; set; }
        internal int AttemptedVisit { get; set; }
        internal int MountedVisit { get; set; }
        internal ToolboxPreviewOwnership? Example { get; set; }

        protected override Color DefaultBackColor(Theme theme) => theme.Card;
        protected override Color DefaultForeColor(Theme theme) => theme.CardForeground;
    }

    private sealed class ToolboxSpecimenSlot : StackPanel
    {
        internal ToolboxSpecimenSlot(DesignerSession session, ToolboxCard card)
        {
            Name = "SpecimenSlot" + card.Entry.DisplayName;
            Specimen = new(session, card);
            AddPart(Specimen, above: true);
        }

        internal ToolboxSpecimen Specimen { get; }

        protected override void ArrangeCore(SizeF size)
        {
            base.ArrangeCore(size);
            var bounds = Controls.Count == 1 ? Controls[0].Bounds : RectangleF.Empty;
            Specimen.ArrangeExact(bounds);
        }
    }
}
