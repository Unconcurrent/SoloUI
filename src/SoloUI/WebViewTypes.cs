namespace SoloUI;

/// <summary>Describes whether an embedded web view can currently accept requests.</summary>
public enum WebViewStatus
{
    /// <summary>The control has no showing to attach to.</summary>
    Detached,
    /// <summary>The provider is opening or attaching to the showing.</summary>
    Opening,
    /// <summary>The provider can receive requests.</summary>
    Ready,
    /// <summary>The showing or its installed runtime does not support web embedding.</summary>
    Unavailable,
    /// <summary>The current web view failed and can be retried.</summary>
    Failed,
}

/// <summary>Identifies an expected web view request failure.</summary>
public enum WebViewFailure
{
    /// <summary>The control is detached or hidden from its showing.</summary>
    Detached,
    /// <summary>The installed embeddable engine or its required capabilities are unavailable.</summary>
    EngineUnavailable,
    /// <summary>The request was cancelled.</summary>
    Cancelled,
    /// <summary>The provider or application refused navigation.</summary>
    NavigationRefused,
    /// <summary>The engine could not complete the operation.</summary>
    ProviderFailure,
}

/// <summary>An expected failure returned by a web view operation.</summary>
/// <param name="reason">The machine-readable failure.</param>
/// <param name="message">The description of the failure.</param>
public sealed class WebViewException(WebViewFailure reason, string message) : Exception(message)
{
    /// <summary>Gets the machine-readable failure.</summary>
    public WebViewFailure Reason { get; } = reason;

    /// <summary>Gets the attempted address when the failure is tied to a navigation request.</summary>
    public Uri? NavigationAddress { get; init; }
}

/// <summary>Describes the requested lifetime of website data.</summary>
public enum WebViewDataMode
{
    /// <summary>Use the application's persistent website data.</summary>
    Persistent,
    /// <summary>Keep website data in a temporary provider session.</summary>
    Ephemeral,
}

/// <summary>The current document and browser history capabilities.</summary>
/// <param name="Address">The address the engine reports, when available.</param>
/// <param name="IsLoading">Whether the engine is loading a document.</param>
/// <param name="CanGoBack">Whether there is a previous entry.</param>
/// <param name="CanGoForward">Whether there is a later entry.</param>
/// <param name="Title">The title the engine reports, when available.</param>
/// <param name="Failure">An expected failure of the completed navigation, when applicable.</param>
public readonly record struct WebViewNavigation(
    Uri? Address, bool IsLoading, bool CanGoBack, bool CanGoForward, string? Title = null, WebViewException? Failure = null);

/// <summary>An address the engine is asking to navigate to.</summary>
/// <param name="address">The requested absolute address.</param>
public sealed class WebViewNavigationRequest(Uri address)
{
    /// <summary>Gets the requested address.</summary>
    public Uri Address { get; } = address;

    /// <summary>Gets or sets whether the application refuses the request.</summary>
    public bool Cancel { get; set; }
}

/// <summary>A page's request to open a new window from its current showing.</summary>
public sealed class WebViewNewWindowRequest
{
    internal WebViewNewWindowRequest(Window owner, Uri address, CancellationToken token)
    {
        Owner = owner;
        Address = address;
        CancellationToken = token;
    }

    /// <summary>Gets the showing that owned the page when it requested a window.</summary>
    public Window Owner { get; }
    /// <summary>Gets the requested address.</summary>
    public Uri Address { get; }
    /// <summary>Signals that the provider or original attachment has cancelled the request.</summary>
    public CancellationToken CancellationToken { get; }
}

/// <summary>The kind of dialog requested by a web document.</summary>
public enum WebViewPageDialogKind
{
    /// <summary>A message that can be acknowledged.</summary>
    Alert,
    /// <summary>A request to accept or decline.</summary>
    Confirm,
    /// <summary>A request to enter text or decline.</summary>
    Prompt,
}

/// <summary>An application opportunity to answer a page dialog instead of showing the stock dialog.</summary>
public sealed class WebViewPageDialogRequest
{
    internal WebViewPageDialogRequest(
        Window owner, WebViewPageDialogKind kind, Uri? address, string message, string? defaultText, CancellationToken token)
    {
        Owner = owner;
        Kind = kind;
        Address = address;
        Message = message;
        DefaultText = defaultText;
        CancellationToken = token;
    }

    /// <summary>Gets the window that owned the view when the page requested the dialog.</summary>
    public Window Owner { get; }
    /// <summary>Gets the type of answer the document expects.</summary>
    public WebViewPageDialogKind Kind { get; }
    /// <summary>Gets the requesting address, when available.</summary>
    public Uri? Address { get; }
    /// <summary>Gets the message supplied by the page.</summary>
    public string Message { get; }
    /// <summary>Gets the initial prompt text, when supplied.</summary>
    public string? DefaultText { get; }
    /// <summary>Signals that the provider or the original attachment has cancelled the request.</summary>
    public CancellationToken CancellationToken { get; }
    /// <summary>Gets or sets whether the handler supplied its own answer.</summary>
    public bool Handled { get; set; }
    /// <summary>Gets or sets whether the handler accepted the request.</summary>
    public bool Accepted { get; set; }
    /// <summary>Gets or sets the supplied prompt text.</summary>
    public string? Text { get; set; }
}
