using System.Buffers;
using System.Text;
using System.Text.Json;

namespace PackageConsumer;

internal static class OrderEditor
{
    private static readonly Uri _shippingHelp = new("https://www.usps.com/ship/");

    /// <summary>The SoloUI mark, a form with its four selection handles, as the window icon.</summary>
    internal static readonly Icon Mark = Icon.FromSvg("""
        <svg viewBox="0 0 32 32">
          <rect x="7.5" y="7.5" width="17" height="17" fill="none" stroke="#183129" stroke-width="2.5" />
          <rect x="4.5" y="4.5" width="6" height="6" fill="#183129" />
          <rect x="21.5" y="4.5" width="6" height="6" fill="#183129" />
          <rect x="4.5" y="21.5" width="6" height="6" fill="#183129" />
          <rect x="21.5" y="21.5" width="6" height="6" fill="#a24f34" />
        </svg>
        """).Value;

    internal sealed record DocumentActions(
        Func<Window, ValueTask<Result<BrowserTextDocument, Exception>>> Open,
        Func<Window, string, string, ValueTask<Result<Exception>>> Save);

    internal static Window Create(Application application, DocumentActions? documents = null)
    {
        var notes = new TextDocument("Deliver to the north loading entrance. Call the receiving desk before unloading. " +
            "Leave the pallet labels facing the aisle and attach the packing slip to the last carton.");
        var order = new TextDocument("North window");
        var orders = Enumerable.Range(1, 96).Select(id => new Order(id, $"Order {id:000}", id % 2 == 0 ? "Ready" : "Draft")).ToList();
        Button back = new() { Text = "Back" };
        Button forward = new() { Text = "Forward" };
        Button list = new() { Text = "Orders", Name = "Orders" };
        Button edit = new() { Text = "Edit order" };
        Button preview = new() { Text = "Preview" };
        var shipping = new LinkLabel { Text = "USPS shipping", ShowNewWindowIndicator = true };
        var status = new Label { Dock = Edges.Bottom };
        var history = NavigationHost.FromFactory<Page>(page => page == Page.Edit ? Editor(order, notes) : Orders(orders));
        history.View.Dock = Edges.Fill;
        history.HistoryChanged += (_, _) =>
        {
            back.Enabled = history.CanGoBack;
            forward.Enabled = history.CanGoForward;
            return default;
        };
        back.Click += async (_, _) => { await history.GoBackAsync(); };
        forward.Click += async (_, _) => { await history.GoForwardAsync(); };
        list.Click += async (_, _) => { await history.NavigateAsync(Page.List); };
        edit.Click += async (_, _) => { await history.NavigateAsync(Page.Edit); };
        preview.Click += async (_, _) =>
        {
            if (preview.Window is not { } window) { return; }
            var result = await MessageDialog.ShowAsync(window, $"{order.GetText()}\n\n{notes.GetText()}",
                new MessageDialogOptions { Title = "Order preview", Buttons = MessageDialogButtons.OKCancel });
            status.Text = result.IsSuccess ? $"Preview closed with {result.Value}." : result.Error.Message;
        };
        shipping.Click += async (_, _) =>
        {
            var result = await application.OpenUrlAsync(_shippingHelp);
            if (!status.IsDisposed)
            {
                status.Text = result.IsSuccess ? "Shipping link sent to the system." : result.Error.Message;
            }
        };
        var actions = new OrderActions
        {
            Dock = Edges.Top,
            Controls = [list, edit, back, forward, preview],
        };
        if (documents is not null) { AddDocumentActions(actions, status, order, notes, documents); }
        actions.Controls.Add(shipping);
        var root = new Window
        {
            Title = "Order editor",
            Icon = Mark,
            Name = "OrderEditor",
            Size = new(760, 480),
            Controls = [new Panel { Dock = Edges.Fill, Padding = new(12), Controls = [actions, status, history.View] }],
        };
        application.Dispatcher.Post(async () =>
        {
            if (!root.IsDisposed) { await history.NavigateAsync(Page.Edit); }
        });
        return root;
    }

    private static void AddDocumentActions(OrderActions actions, Label status, TextDocument order, TextDocument notes,
        DocumentActions documents)
    {
        var open = new Button { Text = "Open" };
        var save = new Button { Text = "Save As" };
        open.Click += async (_, _) =>
        {
            if (open.Window is not { } owner) { return; }
            var revision = (order.Revision, notes.Revision);
            var result = await documents.Open(owner);
            if (status.IsDisposed) { return; }
            if (!result.IsSuccess)
            {
                status.Text = result.Error is OperationCanceledException ? "Open cancelled." : result.Error.Message;
                return;
            }
            if (revision != (order.Revision, notes.Revision))
            {
                status.Text = "The draft changed while opening the file.";
                return;
            }
            if (ReadDraft(result.Value.Text) is not { } draft)
            {
                status.Text = "This file does not contain a valid order.";
                return;
            }
            order.Replace(0, order.Length, draft.Name);
            notes.Replace(0, notes.Length, draft.Notes);
            status.Text = $"Opened {result.Value.Name}.";
        };
        save.Click += async (_, _) =>
        {
            if (save.Window is not { } owner) { return; }
            var snapshot = WriteDraft(order.GetText(), notes.GetText());
            var result = await documents.Save(owner, "order.json", snapshot);
            if (status.IsDisposed) { return; }
            status.Text = result.IsSuccess ? "Saved the submitted order snapshot."
                : result.Error is OperationCanceledException ? "Save cancelled." : result.Error.Message;
        };
        actions.Controls.Add(open);
        actions.Controls.Add(save);
    }

    private static (string Name, string Notes)? ReadDraft(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text);
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { } orderName &&
                root.TryGetProperty("notes", out var notes) && notes.ValueKind == JsonValueKind.String &&
                notes.GetString() is { } orderNotes
                ? (orderName, orderNotes) : null;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException) { return null; }
    }

    private static string WriteDraft(string name, string notes)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("name", name);
            writer.WriteString("notes", notes);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static Panel Editor(TextDocument order, TextDocument notes) =>
        new()
        {
            Dock = Edges.Fill,
            Padding = new(0, 12),
            Controls =
            [
                new Label { Dock = Edges.Top, Text = "Order name" },
                new TextBox(order) { Dock = Edges.Top, Name = "OrderName", ToolTipText = "Order name" },
                new Label { Dock = Edges.Top, Text = "Notes" },
                new TextArea(notes)
                { Dock = Edges.Fill, Name = "OrderNotes", ToolTipText = "Notes", WordWrap = false, ShowLineNumbers = true },
            ],
        };

    private static TableView Orders(List<Order> orders)
    {
        var source = TableSource.FromItems(orders, columns =>
        [
            columns.Column("Order", order => order.Id, sortable: true),
            columns.Column("Name", order => order.Name, sortable: true),
            columns.Column("Status", order => order.Status),
        ], key: order => order.Id);
        return new TableView { Name = "OrdersTable", Dock = Edges.Fill, Items = source, Columns = source.Columns };
    }

    private enum Page { Edit, List }
    private sealed record Order(int Id, string Name, string Status);
}
