using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _virtualCache = VirtualItemsView.DesignInfo.Members
        .Single(member => member.Name == nameof(VirtualItemsView.CacheSize));
    private static readonly DesignMember _virtualHeight = VirtualListView.DesignInfo.Members
        .Single(member => member.Name == nameof(VirtualListView.ItemHeight));
    private readonly List<Action<VirtualItemsView>> _virtualSettingRows = [];
    private VirtualReadout? _virtualReadout;

    private static bool IsVirtualSetting(DesignMember member) => member == _virtualCache || member == _virtualHeight;

    private bool TryAddVirtualSettingRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not VirtualItemsView view || !IsVirtualSetting(member)) { return false; }
        if (member == _virtualCache)
        {
            _virtualReadout = new(this, view, section);
            AddVirtualSetting(view, member, entry, section, _catalog.UsesStockIntegerEditor, VirtualItemsView.DefaultCacheSize,
                ParseVirtualCache, static (value, steps) => (int)Math.Clamp((long)value + steps, 0, int.MaxValue));
            return true;
        }
        if (view is not VirtualListView) { return false; }
        AddVirtualSetting(view, member, entry, section, _catalog.UsesStockSingleEditor, 0f, ParseVirtualHeight,
            static (value, steps) => Math.Clamp(value + steps, 0, float.MaxValue));
        return true;
    }

    private void AddVirtualSetting<T>(VirtualItemsView owner, DesignMember member, IDesignValue entry, StackPanel section,
        bool stock, T defaultValue, Func<string, T?> parse, Func<T, int, T> step) where T : struct
    {
        try
        {
            var editor = stock ? null : _catalog.CreateEditor(entry.ValueType, entry.Read(owner), false);
            if (!stock && editor is null)
            {
                section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
                return;
            }
            var row = new VirtualSettingRow<T>(this, owner, member, entry, section, editor, defaultValue, parse, step);
            _virtualSettingRows.Add(row.RefreshOwner);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
    }

    private static int? ParseVirtualCache(string text) =>
        !text.Any(char.IsControl) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0
            ? value : null;

    private static float? ParseVirtualHeight(string text)
    {
        if (text.Any(char.IsControl) || !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
            !float.IsFinite(value) || value < 0 || value == 0 && HasNonzeroSignificand(text)) { return null; }
        return value;
    }

    private void OnInspectorVirtualSettingsChanged(VirtualItemsView view)
    {
        if (!ReferenceEquals(Selection, view)) { return; }
        foreach (var refresh in _virtualSettingRows) { refresh(view); }
        _virtualReadout?.Refresh();
    }

    private static long VirtualSettingRevision(VirtualItemsView view, DesignMember member) =>
        member == _virtualCache ? view.DesignCacheSizeRevision : ((VirtualListView)view).DesignItemHeightRevision;

    private static object? VirtualDeclaration(VirtualItemsView view, IDesignValue entry) =>
        entry.TryReadDeclared(view, out var value) ? value : null;

    private VirtualState ReadVirtualState(VirtualItemsView view, DesignMember member, IDesignValue entry) =>
        new(VirtualDeclaration(view, entry), _document.Declaration(view, member)?.Value);

    private bool EditVirtualSetting(VirtualItemsView view, DesignMember member, IDesignValue entry, int attachment, object? value,
        Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            var before = ReadVirtualState(view, member, entry);
            var after = new VirtualState(value, value);
            if (before != after)
            {
                PublishVirtualSetting(view, member, entry, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishVirtualSetting(view, member, entry, attachment, after, before),
                    session => session.PublishVirtualSetting(view, member, entry, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private void PublishVirtualSetting(VirtualItemsView view, DesignMember member, IDesignValue entry, int attachment,
        VirtualState expected, VirtualState desired, Func<bool>? isCurrent = null)
    {
        long revision = VirtualSettingRevision(view, member);
        Verify(expected);
        if (!Equals(expected.Live, desired.Live))
        {
            if (desired.Live is null) { entry.Reset(view); }
            else { entry.SetValue(view, desired.Live); }
            revision++;
            Verify(expected with { Live = desired.Live });
        }
        if (!Equals(expected.Saved, desired.Saved))
        {
            _document.Restore(view, member, desired.Saved is { } value ? new(view, member, value) : null);
        }
        OnInspectorVirtualSettingsChanged(view);

        void Verify(VirtualState state)
        {
            if (!IsActive || !ReferenceEquals(_original.Host, _showing) || _showing.IsRetiring ||
                view.Attachment != attachment || !IsLiveAuthoringOwner(view) || isCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (VirtualSettingRevision(view, member) != revision || ReadVirtualState(view, member, entry) != state)
            {
                throw new StaleHistoryException("The application changed this virtual view setting during the edit.");
            }
        }
    }

    private readonly record struct VirtualState(object? Live, object? Saved);

    private sealed class VirtualReadout : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly VirtualItemsView _owner;
        private readonly StackPanel _section;
        private readonly Label _label = new() { Name = "VirtualItemsPresentation", Wrapping = TextWrapping.Wrap };
        private VirtualItemsPresentation? _shown;

        internal VirtualReadout(DesignerSession session, VirtualItemsView owner, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _section = section;
            Controls.Add(_label);
            section.Controls.Add(this);
            Refresh();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);
        internal bool NeedsRefresh => IsCurrent && _owner.SettledPresentation != _shown;

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            _shown = _owner.SettledPresentation;
            _label.Text = _shown is { } value ? Describe(value) : "Virtual layout unavailable";
        }

        private static string Describe(VirtualItemsPresentation value)
        {
            string mode = value.Estimated ? "Auto estimate" : "Nominal item";
            string sample = value.Sample is { } bounds ? SizeLabel(bounds.Size) : "None";
            return FormattableString.Invariant($"Viewport {SizeLabel(value.Viewport)} · Columns {value.Columns}\n") +
                FormattableString.Invariant($"{mode} {SizeLabel(value.Nominal)} · Gap {value.Gap:R} · Arranged sample {sample}\n") +
                FormattableString.Invariant($"Realized {value.Realized} · Presented {value.Presented} · Parked {value.Parked} · ") +
                FormattableString.Invariant($"Parked pins {value.ParkedPins}");
        }

        private static string SizeLabel(System.Drawing.SizeF size) => FormattableString.Invariant($"{size.Width:R} × {size.Height:R}");
    }
}
