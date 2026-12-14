using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _imageSizingMember =
        Image.DesignInfo.Members.Single(static member => member.Name == nameof(Image.Sizing));
    private ImageSizingRow? _imageSizingRow;

    private bool TryAddImageSizingRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _imageSizingMember) || !_catalog.UsesStockImageSizingEditor || owner is not Image image)
        {
            return false;
        }
        _imageSizingRow = new(this, image, entry, section);
        return true;
    }

    private void OnInspectorImagePresentationChanged(Image image)
    {
        _imageSizingRow?.RefreshOwner(image);
        _imageSourceRow?.RefreshOwner(image);
    }

    private sealed class ImageSizingRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Image _image;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertySizing", HorizontalAlignment = Alignment.Start };
        private readonly Label _source = new() { Name = "ImageIntrinsicSize" };
        private readonly Label _arranged = new() { Name = "ImageArrangedSize" };
        private readonly (ImageSizing Value, MenuItem Command)[] _choices;
        private Basis _shown;
        private Dimensions _dimensions;
        private readonly MenuItem _default;
        private int _revision;
        private OpenChoice? _opened;

        internal ImageSizingRow(DesignerSession session, Image image, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _image = image;
            _entry = entry;
            _section = section;
            _attachment = image.Attachment;
            _choice.OpenChoices = Open;
            _choices = Enum.GetValues<ImageSizing>().Select(value => (value, AddChoice(value))).ToArray();
            _default = AddDefaultChoice(_choice, "Default sizing", () => Choose(null));
            Controls.Add(new Label { Text = "Sizing" });
            Controls.Add(_choice);
            Controls.Add(_source);
            Controls.Add(_arranged);
            section.Controls.Add(this);
            ShowMode(ReadBasis());
            ShowDimensions(ReadDimensions());
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_image, this, _section);
        internal bool NeedsRefresh => IsCurrent && (_shown != ReadBasis() || _dimensions != ReadDimensions());

        internal void RefreshOwner(Image image)
        {
            if (ReferenceEquals(image, _image)) { Refresh(); }
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var basis = ReadBasis();
            if (basis != _shown) { ShowMode(basis); }
            var dimensions = ReadDimensions();
            if (dimensions != _dimensions) { ShowDimensions(dimensions); }
        }

        private Basis ReadBasis() => new(_image.Sizing, _image.Attachment, _session._document.Declaration(_image, _imageSizingMember));

        private Dimensions ReadDimensions()
        {
            Size? source = _image.Source is { } bitmap ? new(bitmap.Width, bitmap.Height) : null;
            return new(source, HasSettledBounds() ? _image.Bounds.Size : null);
        }

        private bool HasSettledBounds()
        {
            if (!_session.IsLiveAuthoringOwner(_image) || !_image.IsVisibleInTree ||
                _image.SettledAlignment == AlignmentArrangement.None) { return false; }
            for (Control? control = _image; control is not null; control = control.Parent)
            {
                if (control.IsLayoutDirty) { return false; }
            }
            return true;
        }

        private void ShowMode(Basis basis)
        {
            _shown = basis;
            _revision++;
            _choice.Text = basis.Mode == ImageSizing.Fit ? "Fit (Default)" : basis.Mode.ToString();
            _default.Checked = basis.Saved is null;
            foreach (var (value, command) in _choices) { command.Checked = basis.Saved is not null && value == basis.Mode; }
        }

        private void ShowDimensions(Dimensions dimensions)
        {
            _dimensions = dimensions;
            _source.Text = dimensions.Source is { } source
                ? FormattableString.Invariant($"Intrinsic: {source.Width} × {source.Height} px") : "No source";
            _arranged.Text = dimensions.Arranged is { } arranged
                ? FormattableString.Invariant($"Arranged: {arranged.Width:0.##} × {arranged.Height:0.##} logical units")
                : "No arranged bounds";
        }

        private MenuItem AddChoice(ImageSizing value)
        {
            var command = new MenuItem(value.ToString()) { Name = "ImageSizingChoice" + value };
            command.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(command);
            return command;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, revision);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(ImageSizing? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live sizing changed. Open the choices again.");
                return default;
            }
            return Commit(() =>
            {
                if (value is { } explicitValue) { _entry.SetValue(_image, explicitValue); }
                else { _entry.Reset(_image); }
            });
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_image, _imageSizingMember, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit()
        {
            if (!_session.CanEdit(_image, this, _section, ShowError, _imageSizingMember)) { return false; }
            if (_image.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void ShowError(string message) => _session._status.Text = message;
        private readonly record struct Basis(ImageSizing Mode, int Attachment, DesignDeclaration? Saved);
        private readonly record struct Dimensions(Size? Source, SizeF? Arranged);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
