using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _scrollHorizontal = ScrollMember(nameof(ScrollView.HorizontalScroll));
    private static readonly DesignMember _scrollVertical = ScrollMember(nameof(ScrollView.VerticalScroll));
    private static readonly DesignMember _scrollOffset = ScrollMember(nameof(ScrollView.ScrollOffset));
    private readonly List<ScrollModeRow> _scrollModeRows = [];
    private ScrollOffsetRow? _scrollOffsetRow;
    private ScrollViewReadout? _scrollViewReadout;

    private static DesignMember ScrollMember(string name) =>
        ScrollView.DesignInfo.Members.Single(member => member.Name == name);

    private static bool IsScrollViewMember(DesignMember member) =>
        ReferenceEquals(member, _scrollHorizontal) || ReferenceEquals(member, _scrollVertical) ||
        ReferenceEquals(member, _scrollOffset);

    private ScrollViewDraft? ReadScrollViewDraft(object owner, DesignMember member, IDesignValue entry) =>
        owner is ScrollView view && IsScrollViewMember(member) ? new(this, view, member, entry) : null;

    private bool TryAddScrollViewRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (ReadScrollViewDraft(owner, member, entry) is not { } draft) { return false; }
        _scrollViewReadout ??= new(this, draft.View, section);
        if (ReferenceEquals(member, _scrollOffset))
        {
            if (!_catalog.UsesStockPointEditor) { return false; }
            _scrollOffsetRow = new(this, draft, section);
            return true;
        }
        if (!_catalog.UsesStockScrollModeEditor) { return false; }
        _scrollModeRows.Add(new(this, draft, section));
        return true;
    }

    private void OnInspectorScrollViewRequestChanged(ScrollView view)
    {
        if (!ReferenceEquals(_selected, view)) { return; }
        foreach (var row in _scrollModeRows) { row.Refresh(); }
        _scrollOffsetRow?.Refresh();
        _scrollViewReadout?.Refresh();
    }

    private static object? ScrollRequest(ScrollView view, IDesignValue entry) =>
        entry.TryReadDeclared(view, out var value) ? value : null;

    private static int ScrollRequestRevision(ScrollView view, DesignMember member) =>
        ReferenceEquals(member, _scrollOffset) ? view.ScrollOffsetRevision :
            ReferenceEquals(member, _scrollHorizontal) ? view.HorizontalScrollRevision : view.VerticalScrollRevision;

    private static void ChangeScrollViewValue(ScrollView view, DesignMember member, IDesignValue entry, object? value, bool reset)
    {
        int attachment = view.Attachment;
        object? before = ScrollRequest(view, entry);
        object? expected = reset || IsDefaultScrollMode(member, value) ? null : value;
        int revision = ScrollRequestRevision(view, member) + (Equals(before, expected) ? 0 : 1);
        if (reset) { entry.Reset(view); }
        else { entry.SetValue(view, value); }

        if (view.Attachment != attachment) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (ScrollRequestRevision(view, member) != revision || !Equals(ScrollRequest(view, entry), expected))
        {
            throw new StaleHistoryException("The application changed the scroll request during the edit.");
        }
    }

    private static bool IsDefaultScrollMode(DesignMember member, object? value) =>
        value is ScrollMode mode && (ReferenceEquals(member, _scrollHorizontal) && mode == ScrollMode.Disabled ||
            ReferenceEquals(member, _scrollVertical) && mode == ScrollMode.Auto);

    private sealed class ScrollViewDraft
    {
        private readonly DesignerSession _session;

        internal ScrollViewDraft(DesignerSession session, ScrollView view, DesignMember member, IDesignValue entry)
        {
            _session = session;
            View = view;
            Member = member;
            Entry = entry;
            Attachment = view.Attachment;
            Observe();
        }

        internal ScrollView View { get; }
        internal DesignMember Member { get; }
        internal IDesignValue Entry { get; }
        internal int Attachment { get; }
        internal ScrollBasis Observed { get; private set; }

        internal object? InitialValue => ReferenceEquals(Member, _scrollOffset)
            ? ScrollRequest(View, Entry) ?? PointF.Empty : Entry.Read(View);

        internal ScrollBasis Read() => new(ScrollRequestRevision(View, Member), ScrollRequest(View, Entry),
            _session._document.Declaration(View, Member)?.Value);

        internal void Observe() => Observed = Read();

        internal bool Admit(Action<string> showError)
        {
            if (View.Attachment != Attachment)
            {
                showError(_retiredObjectMessage);
                return false;
            }
            var current = Read();
            if (Observed == current) { return true; }
            Observed = current;
            showError("The live scroll request changed. Review the request and Apply again.");
            return false;
        }

        internal bool Commit(Control editor, StackPanel section, Action<string> showError, object? proposed, bool reset)
        {
            if (View.Attachment != Attachment)
            {
                showError(_retiredObjectMessage);
                return false;
            }
            bool accepted = _session.EditValue(View, Member, Entry, editor, section, showError,
                () => ChangeScrollViewValue(View, Member, Entry, proposed, reset));
            if (accepted) { Observe(); }
            return accepted;
        }
    }

    private readonly record struct ScrollBasis(int Revision, object? Live, object? Saved);

    private sealed class ScrollViewReadout : Label
    {
        private readonly DesignerSession _session;
        private readonly ScrollView _view;
        private readonly StackPanel _section;
        private SettledScroll? _shown;

        internal ScrollViewReadout(DesignerSession session, ScrollView view, StackPanel section)
        {
            _session = session;
            _view = view;
            _section = section;
            Name = "ScrollViewSettled";
            Wrapping = TextWrapping.Wrap;
            Text = "Settled geometry unavailable";
            section.Controls.Add(this);
            Refresh();
        }

        internal bool NeedsRefresh => _session.IsInspectorControlCurrent(_view, this, _section) && _shown != Read();

        internal void Refresh()
        {
            if (!NeedsRefresh) { return; }
            _shown = Read();
            Text = _shown is { } state ? Describe(state) : "Settled geometry unavailable";
        }

        private SettledScroll? Read() => _view.HasScrollGeometry && !_view.IsLayoutDirty && _view.IsVisibleInTree &&
            _view.Surface?.Host is { Native: not null, IsRetiring: false }
            ? new(_view.ScrollOffset, _view.ViewportSize, _view.ExtentSize, _view.ScrollTravel,
                _view.IsHorizontalBarShown, _view.IsVerticalBarShown)
            : null;

        private static string Describe(SettledScroll state) =>
            FormattableString.Invariant($"Settled offset {state.Offset.X:R}, {state.Offset.Y:R}. ") +
            FormattableString.Invariant($"Viewport {state.Viewport.Width:R} × {state.Viewport.Height:R}. ") +
            FormattableString.Invariant($"Extent {state.Extent.Width:R} × {state.Extent.Height:R}. ") +
            $"Horizontal bar {Shown(state.Horizontal)}, vertical bar {Shown(state.Vertical)}. " +
            FormattableString.Invariant($"Travel {state.Travel.Width:R}, {state.Travel.Height:R}.");

        private static string Shown(bool value) => value ? "shown" : "hidden";

        private readonly record struct SettledScroll(PointF Offset, SizeF Viewport, SizeF Extent, SizeF Travel,
            bool Horizontal, bool Vertical);
    }
}
