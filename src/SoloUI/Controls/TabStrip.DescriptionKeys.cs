using System.Runtime.CompilerServices;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private ConditionalWeakTable<TabPage, DescriptionKey>? _descriptionKeys;
    private Dictionary<long, DescriptionPage>? _descriptionPages;
    private long _nextDescriptionKey;
    private int _descriptionMembership;

    private sealed record DescriptionKey(long Key, int Attachment);
    private sealed record DescriptionPage(WeakReference<TabPage> Page, int Attachment);

    private void VerifyDescriptionRecords()
    {
        VerifyPartOwnerAccess();
        ThrowIfTerminal();
        if (_descriptionMembership == _view.DesignPageMembershipRevision) { return; }
        _descriptionMembership = _view.DesignPageMembershipRevision;
        if (_descriptionPages is not { } pages) { return; }
        foreach (var entry in pages.ToArray())
        {
            if (!entry.Value.Page.TryGetTarget(out var page) || page.Parent != _view || page.Attachment != entry.Value.Attachment)
            { pages.Remove(entry.Key); }
        }
    }

    private long DescriptionKeyAt(int index)
    {
        VerifyDescriptionRecords();
        var page = _view.Pages[index];
        _descriptionKeys ??= new();
        _descriptionPages ??= [];
        if (_descriptionKeys.TryGetValue(page, out var identity) && identity.Attachment == page.Attachment) { return identity.Key; }
        _descriptionKeys.Remove(page);
        long key = checked(++_nextDescriptionKey);
        _descriptionKeys.Add(page, new(key, page.Attachment));
        _descriptionPages[key] = new(new(page), page.Attachment);
        return key;
    }

    private int DescriptionIndexOf(long key)
    {
        VerifyDescriptionRecords();
        return _descriptionPages is { } pages && pages.TryGetValue(key, out var identity) && identity.Page.TryGetTarget(out var page) &&
            page.Parent == _view && page.Attachment == identity.Attachment ? _view.Pages.IndexOf(page) : -1;
    }
}
