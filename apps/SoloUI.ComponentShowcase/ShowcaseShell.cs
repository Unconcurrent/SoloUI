using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase;

/// <summary>
/// The showcase window's content: the page list on the left, the shown page on the right under its title and summary, and
/// a theme button cycling the system, light and dark themes. One page is alive at a time; showing another disposes it.
/// </summary>
internal sealed class ShowcaseShell : IDisposable
{
    private static readonly (string Name, Theme Theme)[] _themes =
        [("System", Theme.Default), ("Light", Theme.White), ("Dark", Theme.Black)];

    private readonly ListView _navigation;
    private readonly Panel _host = new() { Dock = Edges.Fill };
    private readonly Label _title = new() { Font = new("Inter", 22) };
    private readonly Label _summary = new() { Wrapping = TextWrapping.Wrap, HorizontalAlignment = Alignment.Stretch };
    private readonly Button _theme;
    private int _themeIndex;
    private int _shown = -1;

    public ShowcaseShell() : this(ShowcaseCatalog.Pages) { }

    internal ShowcaseShell(IReadOnlyList<ShowcasePage> pages)
    {
        Pages = pages;
        _theme = new ThemeButton(this) { Style = ButtonStyle.Secondary };
        _navigation = new ListView { Items = new PageList(pages), SelectionMode = SelectionMode.One };
        _navigation.SelectionChanged += (_, _) =>
        {
            if (_navigation.SelectedRanges is [var selected, ..])
            {
                Show(selected.Start);
            }

            return default;
        };
        _theme.Click += (_, _) =>
        {
            NextTheme();
            return default;
        };
        UpdateThemeText();

        var header = new StackPanel { Dock = Edges.Top, Padding = new(16), Spacing = 4, Controls = [_title, _summary] };
        var bar = new StackPanel
        {
            Dock = Edges.Top,
            Orientation = Orientation.Horizontal,
            Padding = new(8),
            Spacing = 8,
            Controls = [new Label { Text = "SoloUI Component Showcase" }, _theme],
        };
        View.Controls.Add(bar);
        View.Controls.Add(new SplitView
        {
            Dock = Edges.Fill,
            FixedPane = FixedPane.First,
            SplitterPosition = 200,
            First = _navigation,
            Second = new Panel { Controls = [header, _host] },
        });
    }

    internal IReadOnlyList<ShowcasePage> Pages { get; }

    public Panel View { get; } = new() { Dock = Edges.Fill };

    internal Window CreateWindow() => new()
    {
        Title = "SoloUI Component Showcase",
        Size = new(960, 640),
        Icon = ShowcaseArtwork.MainIcon,
        Controls = [View],
    };

    public void Dispose() => View.Dispose();

    /// <summary>Gets the page shown now, or null before the first is chosen.</summary>
    public Control? CurrentPage { get; private set; }

    /// <summary>Gets the builder failure when the shown control is the interactive fallback.</summary>
    internal InvalidOperationException? CurrentPageFailure { get; private set; }

    /// <summary>Gets the name of the page shown now, or null.</summary>
    public string? CurrentName => _shown >= 0 ? Pages[_shown].Name : null;

    /// <summary>Gets the name of the theme in use: System, Light or Dark.</summary>
    public string ThemeName => _themes[_themeIndex].Name;

    /// <summary>Shows the page named <paramref name="name"/>, ignoring case, selecting it in the list.</summary>
    /// <returns>False when no page has that name.</returns>
    public bool Show(string name)
    {
        for (var index = 0; index < Pages.Count; index++)
        {
            if (string.Equals(Pages[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                _navigation.Select(index);
                Show(index);
                return true;
            }
        }

        return false;
    }

    /// <summary>Uses the theme named <paramref name="name"/>: System, Light or Dark, ignoring case.</summary>
    /// <returns>False when no theme has that name.</returns>
    public bool UseTheme(string name)
    {
        for (var index = 0; index < _themes.Length; index++)
        {
            if (string.Equals(_themes[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                ApplyTheme(index);
                return true;
            }
        }

        return false;
    }

    /// <summary>Moves on to the next theme, as the theme button does.</summary>
    public void NextTheme() => ApplyTheme((_themeIndex + 1) % _themes.Length);

    private void ApplyTheme(int index)
    {
        _themeIndex = index;
        UpdateThemeText();
        if (View.Window is { } window)
        {
            window.Theme = _themes[index].Theme;
        }
    }

    private sealed class ThemeButton(ShowcaseShell shell) : Button
    {
        protected override void OnAttached(Window window)
        {
            base.OnAttached(window);
            window.Theme = _themes[shell._themeIndex].Theme;
        }
    }

    private void UpdateThemeText() => _theme.Text = "Theme: " + _themes[_themeIndex].Name;

    // The page at index replaces the one shown, which is disposed; a page that fails to build shows its failure instead.
    private void Show(int index)
    {
        if (index == _shown || index < 0 || index >= Pages.Count)
        {
            return;
        }

        var page = Pages[index];
        if (CurrentPage is { } old)
        {
            _ = _host.Controls.Remove(old);
            old.Dispose();
        }

        CurrentPageFailure = null;
        Control created;
        try
        {
            created = page.Create();
        }
        catch (InvalidOperationException failure)
        {
            CurrentPageFailure = failure;
            created = new Label { Text = "This page could not be built: " + failure.Message, Padding = new(16) };
        }

        created.Dock = Edges.Fill;
        _shown = index;
        CurrentPage = created;
        _title.Text = page.Name;
        _summary.Text = page.Summary;
        _host.Controls.Add(created);
    }

    // The catalog as the navigation's rows; page names are stable keys, so the selection stays on its page.
    private sealed class PageList(IReadOnlyList<ShowcasePage> pages) : ItemSource
    {
        public override int Count => pages.Count;

        public override bool HasKeys => true;

        public override string GetText(int index) => pages[index].Name;

        public override long GetKey(int index) => index;

        public override int IndexOfKey(long key) => key >= 0 && key < Count ? (int)key : -1;
    }
}
