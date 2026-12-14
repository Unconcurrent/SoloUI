using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Designer;

internal static partial class PrimitiveEditors
{
    private static readonly (string Name, Cursor Value)[] _namedCursors =
    [
        (nameof(Cursor.Arrow), Cursor.Arrow), (nameof(Cursor.IBeam), Cursor.IBeam),
        (nameof(Cursor.Hand), Cursor.Hand), (nameof(Cursor.Progress), Cursor.Progress), (nameof(Cursor.Wait), Cursor.Wait),
        (nameof(Cursor.Crosshair), Cursor.Crosshair), (nameof(Cursor.Move), Cursor.Move),
        (nameof(Cursor.NotAllowed), Cursor.NotAllowed), (nameof(Cursor.Grab), Cursor.Grab), (nameof(Cursor.Grabbing), Cursor.Grabbing),
        (nameof(Cursor.ResizeHorizontal), Cursor.ResizeHorizontal), (nameof(Cursor.ResizeVertical), Cursor.ResizeVertical),
        (nameof(Cursor.ResizeTopLeftBottomRight), Cursor.ResizeTopLeftBottomRight),
        (nameof(Cursor.ResizeTopRightBottomLeft), Cursor.ResizeTopRightBottomLeft),
    ];

    internal static ReadOnlySpan<(string Name, Cursor Value)> NamedCursors => _namedCursors;

    private static void RegisterAppearance(DesignCatalog catalog)
    {
        catalog.RegisterEditor(static () => Text<Color>(FormatColor, TryColor));
        catalog.RegisterEditor(FontEditor.Create);
        RegisterResourceChoices<Icon>(catalog);
        RegisterResourceChoices(catalog, ("Default", Theme.Default), ("White", Theme.White), ("Black", Theme.Black));
        RegisterResourceChoices(catalog, _namedCursors);
    }

    internal static string FormatColor(Color value) => value.IsEmpty
        ? string.Empty : FormattableString.Invariant($"#{unchecked((uint)value.ToArgb()):X8}");

    internal static bool TryColor(string text, out Color color)
    {
        color = Color.Empty;
        string digits = text.Trim();
        if (digits.Length == 0) { return true; }
        if (digits[0] != '#') { return false; }
        bool opaque = digits.Length == 7;
        if ((!opaque && digits.Length != 9) ||
            !uint.TryParse(digits.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            return false;
        }
        color = Color.FromArgb(unchecked((int)(opaque ? argb | 0xff000000u : argb)));
        return true;
    }

    private static void RegisterResourceChoices<T>(DesignCatalog catalog, params (string Name, T Value)[] presets) where T : class =>
        catalog.RegisterEditor(() =>
        {
            var choice = new ComboBox();
            var resources = presets.Concat(catalog.ExternalResources
                .Where(resource => resource.Key is T)
                .Select(resource => (resource.Value, (T)resource.Key)));
            return new CellEditorBinding<T?>(choice, new ResourceDraft<T>(choice, resources));
        });

    private sealed class ResourceDraft<T>(ComboBox choice, IEnumerable<(string Name, T Value)> resources) : ICellEditor<T?> where T : class
    {
        private readonly List<(string Name, T? Value)> _options = [("None", null), .. resources];
        private T? _accepted;

        public T? Value
        {
            get => _accepted;
            set
            {
                if (value is not null && !_options.Any(option => ReferenceEquals(option.Value, value)))
                {
                    _options.Add(("Current", value));
                }
                _accepted = value;
                choice.Items = _options.Select(option => option.Name).ToArray();
                Cancel();
            }
        }

        public string ErrorText { get => choice.ErrorText; set => choice.ErrorText = value; }
        public bool IsBusy => choice.IsBusy;

        public async ValueTask<Result<T?, Exception>> CommitAsync(CancellationToken cancellationToken = default)
        {
            var result = await choice.CommitAsync(cancellationToken);
            if (!result.IsSuccess) { return new(result.Error); }
            if (choice.SelectedIndex < 0) { return new(new InvalidOperationException("Choose a value.")); }
            _accepted = _options[choice.SelectedIndex].Value;
            return new(_accepted);
        }

        public void Cancel() => choice.SelectedIndex = _options.FindIndex(option => ReferenceEquals(option.Value, _accepted));
    }
}
