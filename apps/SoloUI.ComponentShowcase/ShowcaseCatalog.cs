using SoloUI.ComponentShowcase.Pages;

namespace SoloUI.ComponentShowcase;

/// <summary>Every showcase page, in the order the navigation lists them; each component owner adds a line for theirs.</summary>
internal static class ShowcaseCatalog
{
    public static IReadOnlyList<ShowcasePage> Pages { get; } =
    [
        new("Label", "Select text by dragging, double or triple clicking; alignment, wrapping and trimming.", LabelPage.Create),
        new("Text selection", "Select across a Label and a composed custom control, then preview the text that will copy.",
            static () => new SelectionPage()),
        new("Editing", "Edit a shared document, search, enter a quantity and choose a date.", EditingPage.Create),
        new("Image", "Compare fitting, cropping, stretching, original size and disabled colour mixing.", ImagePage.Create),
        new("Icons", "Shared Lucide and SVG artwork at small, normal and larger sizes.", IconPage.Create),
        new("PaintBox", "Immediate gradients, paths, ellipses, shadows and text.", DrawingPage.Create),
        new("Chart", "Trends, scatter, grouped and stacked bars, and pie and doughnut charts.", ChartPage.Create),
        new("Separator", "Horizontal and vertical dividers use one general control.", DisplayPages.Separators),
        new("ProgressBar", "Completed fractions and the virtual-clock indeterminate animation.", DisplayPages.Progress),
        new("Playback", "Play a cue, control a generated track and publish it to system media controls.", static () => new PlaybackPage()),
        new("StatusBar", "Select status text; trailing segments stay at the end as the window resizes.", DisplayPages.Status),
        new("Tooltips", "Plain and custom informative popups appear after the pointer rests.", DisplayPages.ToolTips),
        new("TitleBar", "Themed caption controls for desktops without a system title bar.", DisplayPages.TitleBar),
        new("Button", "Styles, disabled state, and a click that keeps the button busy for two seconds.", ButtonPage.Create),
        new("GroupBox", "Titled groups of controls; the title can be selected and copied.", GroupBoxPage.Create),
        new("TabView", "Switch, close, add and drag tabs; Ctrl+Tab cycles; closing an edited tab asks first.", TabViewPage.Create),
        new("SplitView", "Drag the dividers; the left pane keeps its width as the window resizes.", SplitViewPage.Create),
        new("ScrollView", "Scroll with the wheel, the bars or the keyboard through two hundred rows.", ScrollViewPage.Create),
        new("ListView", "Ten million rows: select with clicks, Shift and Ctrl, Ctrl+A, type to search, Ctrl+C.", ListViewPage.Create),
        new("TreeView", "Folders load their children when first expanded; Right and Left walk the tree.", TreeViewPage.Create),
        new("TableView", "A million inventory records in two sorted views, plus typed historical dates. "
            + "In the table, press F6 to focus a header and Enter to sort.", TableViewPage.Create),
        new("Virtual views", "100,000 tracks with playback and like controls, plus an album grid.", VirtualViewsPage.Create),
        new("Menus", "A menu bar with shortcuts, a checked item and a submenu, and a context menu.", MenusPage.Create),
        new("Contact form", "Apply a contact or open the split button menu for draft and copy actions.", ActionFormPage.Create),
        new("Preview settings", "Change a live preview with choices, and resize the window to try toolbar overflow.", ChoicePage.Create),
        new("Dialogs", "Message boxes, a custom dialog with OK and Cancel, and the system file dialogs.", DialogsPage.Create),
        new("PDF export", "Save a dispatch register on A4 or US Letter.", PdfExportPage.Create),
        new("LinkLabel", "Open an external resource or compare a disabled link.", LinkLabelPage.Create),
        new("Navigation", "Browse a catalogue and use Back and Forward.", static () => new CataloguePage()),
        new("WebView", "Browse or edit inside two native web views and return to the SoloUI editor.", WebViewPage.Create),
    ];
}
