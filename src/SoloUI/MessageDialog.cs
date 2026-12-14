using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;
using SoloUI.Visuals;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI;

/// <summary>The standard buttons of a <see cref="MessageDialog"/>.</summary>
public enum MessageDialogButtons
{
    /// <summary>One button that confirms.</summary>
    OK,

    /// <summary>A button that confirms and one that cancels.</summary>
    OKCancel,

    /// <summary>A button that answers yes and one that answers no.</summary>
    YesNo,

    /// <summary>Yes, no and cancel.</summary>
    YesNoCancel,
}

/// <summary>The icon a <see cref="MessageDialog"/> shows beside its message.</summary>
public enum MessageDialogIcon
{
    /// <summary>No icon.</summary>
    None,

    /// <summary>Information.</summary>
    Information,

    /// <summary>A warning.</summary>
    Warning,

    /// <summary>An error.</summary>
    Error,
}

/// <summary>Settings of a <see cref="MessageDialog"/>.</summary>
public sealed record MessageDialogOptions
{
    /// <summary>Gets the dialog title, or null for none.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the standard buttons. One OK button by default.</summary>
    public MessageDialogButtons Buttons { get; init; } = MessageDialogButtons.OK;

    /// <summary>Gets the icon beside the message. None by default.</summary>
    public MessageDialogIcon Icon { get; init; } = MessageDialogIcon.None;
}

/// <summary>A ready-made dialog with a message, an icon and standard buttons (section 22).</summary>
/// <remarks>
/// The buttons are labelled from <see cref="Strings"/>. Enter presses OK or Yes; Escape presses Cancel, or No in a yes and
/// no dialog, or OK when it is the only button. The message is selectable text.
/// Preferred width fits the message up to its wrapping limit and accounts for the buttons within the system's available width.
/// </remarks>
public static class MessageDialog
{
    /// <summary>Shows <paramref name="message"/> with an OK button above <paramref name="owner"/>.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <param name="message">The message.</param>
    /// <returns>The pressed button's result, or the failure when the system refused to create the dialog.</returns>
    /// <exception cref="InvalidOperationException">The owner is not shown, or the application is not running.</exception>
    public static ValueTask<Result<DialogResult, PlatformException>> ShowAsync(Window owner, string message) =>
        ShowAsync(owner, message, new MessageDialogOptions());

    /// <summary>Shows <paramref name="message"/> above <paramref name="owner"/> with <paramref name="options"/>.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <param name="message">The message.</param>
    /// <param name="options">The title, buttons and icon.</param>
    /// <returns>The pressed button's result, or the failure when the system refused to create the dialog.</returns>
    /// <exception cref="InvalidOperationException">The owner is not shown, or the application is not running.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The buttons or icon are not defined values.</exception>
    public static ValueTask<Result<DialogResult, PlatformException>> ShowAsync(
        Window owner, string message, MessageDialogOptions options) => ShowAsync(owner, message, options, preferCancel: false);

    internal static ValueTask<Result<DialogResult, PlatformException>> ShowAsync(Window owner, string message,
        MessageDialogOptions options, bool preferCancel)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Buttons))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Buttons, "The buttons are not a defined value.");
        }

        if (!Enum.IsDefined(options.Icon))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Icon, "The icon is not a defined value.");
        }

        var dialog = Build(message, options, preferCancel);
        ValueTask<Result<DialogResult, PlatformException>> shown;
        try
        {
            shown = dialog.ShowDialogAsync(owner);
        }
        catch
        {
            dialog.Dispose();
            throw;
        }

        return DisposeAfterAsync(dialog, shown);
    }

    // The dialog belongs to this call alone, so it is disposed once it ended, whichever way.
    private static async ValueTask<Result<DialogResult, PlatformException>> DisposeAfterAsync(
        Dialog dialog, ValueTask<Result<DialogResult, PlatformException>> shown)
    {
        try
        {
            return await shown;
        }
        finally
        {
            dialog.Dispose();
        }
    }

    private static Dialog Build(string message, MessageDialogOptions options, bool preferCancel)
    {
        var dialog = new Dialog { Title = options.Title ?? string.Empty };
        var buttons = new List<Button>();
        var choices = Choices(options.Buttons);
        foreach (var (label, result) in choices)
        {
            bool preferred = preferCancel ? buttons.Count == choices.Length - 1 : buttons.Count == 0;
            var button = new Button { Text = label, Style = preferred ? ButtonStyle.Primary : ButtonStyle.Secondary };
            button.Click += (_, _) =>
            {
                dialog.DialogResult = result;
                return default;
            };
            buttons.Add(button);
        }

        // Enter takes the first button; Escape takes the last: Cancel, No in a yes and no dialog, or the single OK.
        dialog.DefaultButton = preferCancel ? buttons[^1] : buttons[0];
        dialog.CancelButton = buttons[^1];
        var icon = options.Icon == MessageDialogIcon.None ? null : new MessageIcon(options.Icon);
        var text = new Label { Text = message, Wrapping = TextWrapping.Wrap };
        dialog.Controls.Add(new MessageBody(icon, text, buttons) { Dock = Edges.Fill });
        return dialog;
    }

    // The readable width limit for the message and its icon, in logical units.
    private const float _messageWidth = 420;

    private static (string Label, DialogResult Result)[] Choices(MessageDialogButtons buttons) => buttons switch
    {
        MessageDialogButtons.OK => [(Strings.OK, DialogResult.OK)],
        MessageDialogButtons.OKCancel => [(Strings.OK, DialogResult.OK), (Strings.Cancel, DialogResult.Cancel)],
        MessageDialogButtons.YesNo => [(Strings.Yes, DialogResult.Yes), (Strings.No, DialogResult.No)],
        _ => [(Strings.Yes, DialogResult.Yes), (Strings.No, DialogResult.No), (Strings.Cancel, DialogResult.Cancel)],
    };

    // The icon and scrolling message share the space left after reserving room for the actions.
    // The message and actions still supply the preferred width within the room the window offers.
    private sealed class MessageBody : Control
    {
        private readonly MessageIcon? _icon;
        private readonly Label _text;
        private readonly ScrollView _message;
        private readonly List<Button> _buttons;

        public MessageBody(MessageIcon? icon, Label text, List<Button> buttons)
        {
            _icon = icon;
            _text = text;
            _buttons = buttons;
            if (icon is not null)
            {
                AddPart(icon, above: false);
            }

            _message = new ScrollView { Content = text };
            AddPart(_message, above: false);
            foreach (var button in buttons)
            {
                AddPart(button, above: false);
            }
        }

        private float Gap => (Window?.EffectiveTheme ?? Theme.White).Metrics.SpacingUnit * 2;

        protected override SizeF MeasureCore(SizeF available)
        {
            var row = ButtonRow(out var rowHeight);
            var icon = IconWidth();
            var preferredMessage = MathF.Min(_messageWidth, icon + MeasureText(float.PositiveInfinity).Width);
            var width = MathF.Min(available.Width, MathF.Max(preferredMessage, row));
            var top = MeasureTop(width, icon);
            return new SizeF(width, top + Gap + ButtonsHeight(width, row, rowHeight));
        }

        protected override void ArrangeCore(SizeF size)
        {
            var width = size.Width;
            var row = ButtonRow(out var rowHeight);
            var iconWidth = IconWidth();
            var top = MeasureTop(width, iconWidth);
            var actions = ButtonsHeight(width, row, rowHeight);
            var spare = MathF.Max(0, size.Height - actions);
            var y = MathF.Min(top + Gap, spare);
            var messageGap = MathF.Min(Gap, y);
            var messageHeight = y - messageGap;
            ArrangeMessage(width, iconWidth, messageHeight);
            var actionRoom = MathF.Min(actions, size.Height - y);
            if (row <= width)
            {
                // One row at the right edge, in order.
                var x = width - row;
                foreach (var button in _buttons)
                {
                    button.Arrange(new RectangleF(x, y, button.DesiredSize.Width, actionRoom));
                    x += button.DesiredSize.Width + Gap;
                }

                return;
            }

            ArrangeStack(width, y, actionRoom, actions);
        }

        private void ArrangeMessage(float width, float iconWidth, float height)
        {
            var extent = MathF.Min(MathF.Min(width, height), _icon?.DesiredSize.Width ?? 0);
            _icon?.Arrange(new RectangleF(0, 0, extent, extent));
            var textWidth = MathF.Max(0, width - iconWidth);
            _message.Measure(new SizeF(textWidth, height));
            _message.ArrangeExact(new RectangleF(iconWidth, 0, textWidth, height));
        }

        private void ArrangeStack(float width, float y, float room, float actions)
        {
            var gaps = _buttons.Count - 1;
            var naturalHeight = actions - (Gap * gaps);
            var gap = gaps > 0 ? Math.Clamp((room - naturalHeight) / gaps, 0, Gap) : 0;
            var scale = naturalHeight > 0 ? MathF.Min(1, room / naturalHeight) : 1;
            foreach (var button in _buttons)
            {
                var height = button.DesiredSize.Height * scale;
                button.Arrange(new RectangleF(0, y, width, height));
                y += height + gap;
            }
        }

        private float IconWidth() => _icon is { } icon
            ? icon.Measure(new SizeF(float.PositiveInfinity, float.PositiveInfinity)).Width + Gap
            : 0;

        private SizeF MeasureText(float width) => _text.Measure(new SizeF(width, float.PositiveInfinity));

        private float MeasureTop(float width, float iconWidth) =>
            MathF.Max(_icon?.DesiredSize.Height ?? 0, MeasureText(MathF.Max(0, width - iconWidth)).Height);

        private float ButtonRow(out float height)
        {
            var width = 0f;
            height = 0f;
            foreach (var button in _buttons)
            {
                var size = button.Measure(new SizeF(float.PositiveInfinity, float.PositiveInfinity));
                width += size.Width;
                height = MathF.Max(height, size.Height);
            }

            return width + (Gap * Math.Max(0, _buttons.Count - 1));
        }

        private float ButtonsHeight(float width, float row, float rowHeight)
        {
            if (row <= width)
            {
                return rowHeight;
            }

            var height = 0f;
            foreach (var button in _buttons)
            {
                height += button.DesiredSize.Height;
            }

            return height + (Gap * Math.Max(0, _buttons.Count - 1));
        }
    }

    private sealed class MessageIcon : Control
    {
        private readonly MessageDialogIcon _icon;

        internal MessageIcon(MessageDialogIcon icon)
        {
            _icon = icon;
            var glyph = icon switch
            {
                MessageDialogIcon.Information => "i",
                MessageDialogIcon.Warning => "!",
                _ => "×",
            };
            Composition.Add(new Box { UseHalfShortSideRadius = true }, CompositionLayer.Background);
            Composition.Add(new TextPart(TextSource.FromString(glyph))
            {
                HorizontalAlignment = Alignment.Center,
                VerticalAlignment = Alignment.Center,
                IsSelectionContent = false,
                TintWithState = false,
            }, CompositionLayer.Content);
        }

        private float Extent => (Window?.EffectiveTheme ?? Theme.White).Metrics.SpacingUnit * 8;

        protected override SizeF MeasureCore(SizeF available) => new(Extent, Extent);

        private protected override void ArrangeComposition(SizeF size)
        {
            // The control's bounds are snapped. Preserve the logical theme cap inside those bounds.
            var extent = MathF.Min(Extent, MathF.Min(size.Width, size.Height));
            base.ArrangeComposition(new SizeF(extent, extent));
        }

        protected override Color DefaultBackColor(Theme theme) => _icon switch
        {
            MessageDialogIcon.Information => theme.Primary,
            MessageDialogIcon.Warning => theme.Warning,
            _ => theme.Destructive,
        };

        protected override Color DefaultForeColor(Theme theme) => _icon switch
        {
            MessageDialogIcon.Information => theme.PrimaryForeground,
            MessageDialogIcon.Warning => theme.WarningForeground,
            _ => theme.DestructiveForeground,
        };
    }
}
