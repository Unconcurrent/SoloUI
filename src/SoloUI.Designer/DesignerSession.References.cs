using System.Drawing;
using SoloUI.Controls;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void AddReference(DesignObject owner, DesignMember member, IDesignContent reference, StackPanel section)
    {
        var available = ReferenceChoices(owner.Instance, reference.ValueType);
        var choice = new ComboBox { Name = "Reference" + member.Name, Items = ["None", .. available.Select(item => item.Name)] };
        bool iconReference = reference.ValueType == typeof(Icon);
        var original = iconReference ? reference.Read(owner.Instance) : _document.Relationship(owner.Instance, member)?.Value;
        int match = available.FindIndex(item => ReferenceEquals(item.Instance, original));
        choice.SelectedIndex = iconReference && original is not null && match < 0 ? -1 : match + 1;
        if (iconReference && choice.SelectedIndex < 0) { choice.Placeholder = "Current artwork is not registered"; }
        PaintBox? preview = iconReference
            ? CreateIconPreview("PreviewReference" + member.Name, () => reference.Read(owner.Instance) as Icon,
                static theme => theme.Foreground)
            : null;
        BindInspectorCompletion(choice, () =>
        {
            if (IsInspectorControlCurrent(owner.Instance, choice, section) && choice.SelectedIndex >= 0)
            {
                object? requested = choice.SelectedIndex == 0 ? null : available[choice.SelectedIndex - 1].Instance;
                EditReference(owner.Instance, member, reference, requested);
                if (IsInspectorControlCurrent(owner.Instance, choice, section))
                {
                    choice.ErrorText = _status.Text;
                    preview?.Invalidate(Affects.Paint);
                }
            }
            return default;
        }, () => IsInspectorControlCurrent(owner.Instance, choice, section));
        section.Controls.Add(new Label { Text = member.Name });
        if (preview is not null) { section.Controls.Add(preview); }
        section.Controls.Add(choice);
    }

    private List<(object Instance, string Name)> ReferenceChoices(object owner, Type type)
    {
        var available = new List<(object Instance, string Name)>();
        foreach (var item in _document.Objects) { Add(item.Instance, item.Name); }
        for (int index = 0; index < _document.Resources.Count; index++)
        {
            Add(_document.Resources[index], FormattableString.Invariant($"Owned resource {index + 1}"));
        }
        foreach (var asset in _catalog.ExternalResources) { Add(asset.Key, ResourceCaption(asset.Value)); }
        var captionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, caption) in available) { captionCounts[caption] = captionCounts.GetValueOrDefault(caption) + 1; }
        for (int index = available.Count - 1; index >= 0; index--)
        {
            var (instance, caption) = available[index];
            int rank = captionCounts[caption];
            if (rank == 1) { continue; }
            captionCounts[caption] = rank - 1;
            available[index] = (instance, FormattableString.Invariant($"{caption} ({rank})"));
        }
        return available;

        void Add(object candidate, string name)
        {
            if (!ReferenceEquals(owner, candidate) && type.IsInstanceOfType(candidate) &&
                !available.Any(item => ReferenceEquals(item.Instance, candidate)))
            {
                available.Add((candidate, name));
            }
        }
    }

    private static string ResourceCaption(string expression)
    {
        if (!expression.StartsWith("global::", StringComparison.Ordinal) && !expression.Contains('.', StringComparison.Ordinal))
        {
            return expression;
        }
        var member = expression.AsSpan((expression.LastIndexOf('.') + 1)).TrimStart('@');
        if (member.IsEmpty) { return "Registered resource"; }
        var caption = new System.Text.StringBuilder(member.Length);
        for (int index = 0; index < member.Length; index++)
        {
            char character = member[index];
            if (!char.IsLetterOrDigit(character) && character != '_') { return "Registered resource"; }
            if (index > 0 && char.IsUpper(character) && char.IsLower(member[index - 1])) { caption.Append(' '); }
            caption.Append(character == '_' ? ' ' : character);
        }
        return caption.ToString();
    }

    private static PaintBox CreateIconPreview(string name, Func<Icon?> read, Func<Theme, Color> tint, bool frameArtwork = false)
    {
        var preview = new PaintBox { Name = name, Size = new(28, 28), HorizontalAlignment = Alignment.Start };
        preview.Paint += (object _, in PaintContext context) =>
        {
            if (read() is { } icon)
            {
                var bounds = preview.LocalBounds;
                if (frameArtwork)
                {
                    context.Canvas.DrawRectangle(RectangleF.Inflate(bounds, -.5f, -.5f), context.Theme.Border, 1);
                    bounds = RectangleF.Inflate(bounds, -2, -2);
                }
                context.Canvas.DrawIcon(icon, bounds, tint(context.Theme));
            }
            return default;
        };
        return preview;
    }

    private void EditReference(object owner, DesignMember member, IDesignContent entry, object? requested)
    {
        try
        {
            VerifyReferenceOwnerAndTarget(owner, requested);
            var before = entry.Read(owner);
            var recorded = _document.Relationship(owner, member)?.Value;
            VerifyReferenceOwnerAndTarget(owner, requested);
            entry.Assign(owner, requested);
            VerifyAuthoringOwner(owner);
            object? after = entry.Read(owner);
            VerifyReferenceOwnerAndTarget(owner, after);
            _document.RecordContent(owner, member, after);
            if (!ReferenceEquals(before, after) || !ReferenceEquals(after, recorded))
            {
                RecordEdit(session => session.RestoreReference(owner, member, entry, after, before, recorded),
                    session => session.RestoreReference(owner, member, entry, before, after, after));
            }
            _status.Text = string.Empty;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            if (IsActive) { _status.Text = error.Message; }
        }
    }

    private void VerifyReferenceOwnerAndTarget(object owner, object? target)
    {
        VerifyAuthoringOwner(owner);
        if (target is not null && _document.Find(target) is not null) { VerifyAuthoringOwner(target); }
    }

    private void RestoreReference(object owner, DesignMember member, IDesignContent entry, object? expected,
        object? live, object? recorded)
    {
        VerifyHistoryOwner(owner);
        if (live is not null && _document.Find(live) is not null) { VerifyHistoryOwner(live); }
        if (recorded is not null && _document.Find(recorded) is not null) { VerifyHistoryOwner(recorded); }
        if (!ReferenceEquals(entry.Read(owner), expected))
        {
            throw new StaleHistoryException("The reference changed outside the designer.");
        }
        entry.Assign(owner, live);
        VerifyReferenceOwnerAndTarget(owner, recorded);
        _document.RecordContent(owner, member, recorded);
    }
}
