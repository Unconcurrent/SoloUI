using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static MenuBar CreateMenuBarExample() => new()
    {
        Name = "PreviewMenuBar",
        Dock = Edges.None,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static StackPanel CreateMenuBarTryExample()
    {
        var status = new Label { Text = "No command run" };
        var menu = BuildPreviewMenu("", "", status);
        var bar = new MenuBar
        {
            Name = "PreviewMenuBar",
            HorizontalAlignment = Alignment.Stretch,
            Controls = [new MenuItem { Text = "View", Submenu = menu }],
        };
        return PreviewStack(bar, status);
    }
    private static ContextMenuToolboxCard.Specimen CreateMenuExample() => new("Menu");
    private static StackPanel CreateMenuTryExample() => BuildAnchoredPreviewMenu("PreviewMenu", "");
    private const string _toolboxMenuItemCaption = "Item";

    private static MenuItem CreateToolboxMenuItem() => new(_toolboxMenuItemCaption);

    private static MenuBar CreateMenuItemExample() => new()
    {
        HorizontalAlignment = Alignment.Stretch,
        Controls = [CreateToolboxMenuItem()],
    };

    private static StackPanel CreateMenuItemTryExample() => BuildAnchoredPreviewMenu("", "PreviewMenuItem");

    private static Menu BuildPreviewMenu(string menuName, string itemName, Label status)
    {
        var command = new MenuItem { Name = itemName, Text = "Show grid" };
        command.Click += (_, _) =>
        {
            command.Checked = !command.Checked;
            status.Text = command.Checked ? "Grid shown" : "Grid hidden";
            return default;
        };
        return new Menu { Name = menuName, Controls = [command, new MenuItem { Text = "Close menu" }] };
    }

    private static StackPanel BuildAnchoredPreviewMenu(string menuName, string itemName)
    {
        var status = new Label { Text = "No command run" };
        return PreviewStack(new PreviewMenuButton(BuildPreviewMenu(menuName, itemName, status)), status);
    }

    private sealed class PreviewMenuButton : PreviewDropdownButton
    {
        private readonly Menu _menu;

        internal PreviewMenuButton(Menu menu)
        {
            _menu = menu;
            Name = "PreviewMenuTrigger";
            Text = "Open menu";
        }

        protected override Result<PlatformException> OpenPreview(InvocationContext invocation) => _menu.Toggle(invocation, this);

        protected override void OnDetached(Window window)
        {
            try { _menu.Close(); }
            finally { base.OnDetached(window); }
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) { _menu.Dispose(); } }
        }
    }

    private static PreviewContextTarget CreateContextMenuExample()
    {
        var command = new MenuItem { Text = "Mark reviewed" };
        var target = new PreviewContextTarget(command);
        command.Click += (_, _) => { target.Text = "Reviewed"; return default; };
        return target;
    }

    private sealed class PreviewContextTarget : Button
    {
        private readonly ContextMenu _menu;

        internal PreviewContextTarget(MenuItem command)
        {
            Name = "PreviewContextMenu";
            Text = "Right-click for actions";
            _menu = new ContextMenu { Controls = [command] };
            ContextMenu = _menu;
        }

        protected override void OnDetached(Window window)
        {
            try { _menu.Close(); }
            finally { base.OnDetached(window); }
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) { _menu.Dispose(); } }
        }
    }

    private const string _popupToolboxTitle = "Popup";
    private const string _popupToolboxEmpty = "No content";

    private static ContextMenuToolboxCard.Specimen CreatePopupExample() => new(_popupToolboxTitle, _popupToolboxEmpty);

    private static PreviewPopupButton CreatePopupTryExample() => new();

    private sealed class PreviewPopupButton : PreviewDropdownButton
    {
        private readonly Popup _popup;

        internal PreviewPopupButton()
        {
            Name = "PreviewPopup";
            Text = "Open preview";
            var close = new Button { Text = "Dismiss", Name = "PreviewPopupDismiss" };
            _popup = new Popup { Controls = [PreviewStack(new Label { Text = "Anchored content" }, close)], GrabsInput = true };
            close.Click += (_, _) => { _popup.Close(); return default; };
        }

        protected override Result<PlatformException> OpenPreview(InvocationContext invocation) => _popup.Toggle(invocation, this);

        protected override void OnAttached(Window window)
        {
            base.OnAttached(window);
            window.Popups.Add(_popup);
        }

        protected override void OnDetached(Window window)
        {
            try { _ = window.Popups.Remove(_popup); }
            finally { base.OnDetached(window); }
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) { _popup.Dispose(); } }
        }
    }

    private abstract class PreviewDropdownButton : Button
    {
        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (e.Handled || e.Button != PointerButton.Left) { return base.OnPointerDown(e); }
            e.Handled = true;
            Open(e.Invocation);
            return default;
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (e.Handled || e.Key is not (Key.Space or Key.Enter)) { return base.OnKeyDown(e); }
            e.Handled = true;
            if (!e.IsRepeat) { Open(e.Invocation); }
            return default;
        }

        private void Open(InvocationContext invocation)
        {
            var result = OpenPreview(invocation);
            ToolTipText = result.IsSuccess ? null : result.Error.Message;
        }

        protected abstract Result<PlatformException> OpenPreview(InvocationContext invocation);
    }

    private static Toolbar CreateToolbarExample() => new()
    {
        Name = "PreviewToolbar",
        Dock = Edges.None,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static StackPanel CreateToolbarTryExample() => PreviewStack(BuildPreviewToolbar("PreviewToolbar", new Toolbar.Spacer()));

    private static Func<Control>? ReadCommandToolboxTry(DesignTable table)
    {
        if (ReferenceEquals(table, MenuBar.DesignInfo)) { return CreateMenuBarTryExample; }
        if (ReferenceEquals(table, Menu.DesignInfo)) { return CreateMenuTryExample; }
        if (ReferenceEquals(table, MenuItem.DesignInfo)) { return CreateMenuItemTryExample; }
        if (ReferenceEquals(table, Popup.DesignInfo)) { return CreatePopupTryExample; }
        if (ReferenceEquals(table, Toolbar.DesignInfo)) { return CreateToolbarTryExample; }
        if (ReferenceEquals(table, Toolbar.Spacer.DesignInfo)) { return CreateSpacerTryExample; }
        if (ReferenceEquals(table, StatusBar.DesignInfo)) { return CreateStatusBarTryExample; }
        if (ReferenceEquals(table, StatusBarSegment.DesignInfo)) { return CreateStatusSegmentTryExample; }
        if (ReferenceEquals(table, Separator.DesignInfo)) { return CreateSeparatorTryExample; }
        if (ReferenceEquals(table, TitleBar.DesignInfo)) { return CreateTitleBarTryExample; }
        return ReferenceEquals(table, ContextMenu.DesignInfo) ? CreateContextMenuExample : null;
    }

    private static Toolbar CreateSpacerExample() => new()
    {
        HorizontalAlignment = Alignment.Stretch,
        Controls = [new Button { Text = "Open", Style = ButtonStyle.Ghost }, new Toolbar.Spacer(),
            new Button { Text = "Pin", Style = ButtonStyle.Ghost }],
    };

    private static StackPanel CreateSpacerTryExample() =>
        PreviewStack(BuildPreviewToolbar("PreviewSpacerOwner", new Toolbar.Spacer { Name = "PreviewSpacer" }));

    private static Separator CreateSeparatorExample() => new() { Name = "PreviewSeparator" };

    private static StackPanel CreateSeparatorTryExample() =>
        PreviewStack(BuildPreviewToolbar("PreviewSeparatorOwner", new Separator { Name = "PreviewSeparator" }));

    private static Toolbar BuildPreviewToolbar(string name, Control middle)
    {
        var action = new Button { Text = "Pin", Style = ButtonStyle.Ghost };
        action.Click += (_, _) => { action.Text = action.Text == "Pin" ? "Pinned" : "Pin"; return default; };
        return new Toolbar
        {
            Name = name,
            HorizontalAlignment = Alignment.Stretch,
            Controls = [new Button { Text = "Open", Style = ButtonStyle.Ghost }, middle, action],
        };
    }

    private static StatusBar CreateStatusBarExample() => new()
    {
        Name = "PreviewStatusBar",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static StackPanel CreateStatusBarTryExample() => BuildPreviewStatusBar("PreviewStatusBar", "");

    private const string _toolboxSegmentCaption = "Ready";
    private const float _toolboxSegmentWidth = 56;

    private static StatusBarSegment CreateStatusSegmentExample() =>
        new() { Text = _toolboxSegmentCaption, Size = new(_toolboxSegmentWidth, 0) };

    private static StackPanel CreateStatusSegmentTryExample() => BuildPreviewStatusBar("PreviewStatusBarOwner", "PreviewStatusBarSegment");

    private static StackPanel BuildPreviewStatusBar(string ownerName, string segmentName)
    {
        var state = new StatusBarSegment { Name = segmentName, Text = "Ready" };
        var status = new StatusBar
        {
            Name = ownerName,
            HorizontalAlignment = Alignment.Stretch,
            Controls = [state, new StatusBarSegment { Text = "Local" }],
        };
        var change = new Button { Text = "Change status", Style = ButtonStyle.Ghost };
        change.Click += (_, _) => { state.Text = state.Text == "Ready" ? "Working" : "Ready"; return default; };
        return PreviewStack(change, status);
    }

    private TitleBar CreateTitleBarExample() => new()
    {
        Name = "PreviewTitleBar",
        PreviewWindow = _original,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static PreviewTitleBar CreateTitleBarTryExample()
    {
        var action = new Button { Text = "Preview action", Style = ButtonStyle.Ghost };
        action.Click += (_, _) => { action.Text = "Action invoked"; return default; };
        return new PreviewTitleBar
        {
            Name = "PreviewTitleBar",
            Size = new(0, 32),
            HorizontalAlignment = Alignment.Stretch,
            Content = action,
        };
    }

    private sealed class PreviewTitleBar : TitleBar
    {
        internal PreviewTitleBar()
        {
            foreach (var part in Children) { part.Enabled = false; }
        }

        protected override ValueTask OnPointerDown(PointerEventArgs e) => default;
    }
}
