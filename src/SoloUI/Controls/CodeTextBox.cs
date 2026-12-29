// Design: CodeTextBox.
// Retains TextArea layout, selection and IME. Completion sits next to the insertion point and never takes focus.
// A provider describes one snapshot. Moving, editing or changing the language environment retires that snapshot.
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A multiline editor with replaceable language services and caret-anchored suggestions.</summary>
public sealed partial class CodeTextBox : TextArea
{
    private readonly ValueChangeEvent<EventArgs> _changed;
    private ICodeLanguageProvider? _language;
    private CancellationTokenSource? _pending;
    private long _environment;
    private CodeRequest? _request;
    private bool _editingCompletion;

    /// <summary>Creates an empty editor.</summary>
    public CodeTextBox() : this(new TextDocument()) { }

    /// <summary>Edits the given document using the same selection and undo machinery as TextArea.</summary>
    public CodeTextBox(TextDocument document) : base(document)
    {
        _changed = new(this);
        Editing.CaretChanged += CaretMoved;
        Editing.CommitText = CommitPair;
        PointerLeave += (_, _) => { CancelHover(); return default; };
        Composition.Add(new CodeMarks(this), CompositionLayer.Overlay);
        Editing.CompositionStarted += Cancel;
        Editing.CompositionCancelled += CaretMoved;
    }

    /// <summary>Describes editor properties and events available to SoloUI tools.</summary>
    public static new DesignTable<CodeTextBox> DesignInfo { get; } =
        DesignTable.Extend<CodeTextBox>(TextArea.DesignInfo, static () => new CodeTextBox())
            .CodeOnly(nameof(Language), "The application supplies the language service and its project environment.")
            .Event<EventArgs>(nameof(AnalysisChanged), static (field, handler) => field.AnalysisChanged += handler,
                static (field, handler) => field.AnalysisChanged -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the language service. The caller owns the provider.</summary>
    public ICodeLanguageProvider? Language
    {
        get => _language;
        set
        {
            VerifyMutable();
            if (ReferenceEquals(value, _language)) return;
            _language = value;
            RefreshLanguage();
        }
    }

    /// <summary>Gets the analysis for the current snapshot, or null while it is unavailable.</summary>
    public CodeAnalysis? Analysis { get; private set; }

    /// <summary>Occurs when a result becomes available or stale.</summary>
    public event UIHandler<EventArgs>? AnalysisChanged
    {
        add => _changed.Add(value);
        remove => _changed.Remove(value);
    }

    /// <summary>Invalidates all assistance after external declarations or settings change.</summary>
    public void RefreshLanguage()
    {
        VerifyMutable();
        _environment++;
        _issues = [];
        SetColoredRanges([]);
        Request(false);
    }

    /// <summary>Requests suggestions at the focused caret, as with Ctrl+Space.</summary>
    public void RequestCompletion()
    {
        VerifyMutable();
        Request(true);
    }

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        Request(false);
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        Cancel();
        CloseTools(window);
        if (_popup != null)
        {
            window.Popups.Remove(_popup);
            _popup.Dispose();
            _popup = null;
            _list = null;
            _choices = null;
            _memberHelp = null;
            _helpView = null;
        }
        base.OnDetached(window);
    }

    internal override void FocusEntered()
    {
        base.FocusEntered();
        CaretMoved();
    }

    internal override void FocusLeft()
    {
        // Reading diagnostics elsewhere must not erase them. Retire pending suggestions.
        _popup?.Close();
        if (_request?.Complete == true)
        {
            if (_pending != null) Request(false);
            else _request = _request with { Complete = false };
        }
        base.FocusLeft();
    }

    private void CaretMoved()
    {
        if (Editing.HasPreedit) { Cancel(); return; }
        // A committed edit stages the new caret before TextChanged. Let that notification
        // decide whether the user is extending an active completion.
        if (_request is { } prior && (prior.Revision != Document.Revision || prior.Caret == Editing.CaretOffset)) return;
        Request(false);
    }

    /// <inheritdoc/>
    protected override ValueTask OnTextChanged(EventArgs e)
    {
        int caret = Editing.CaretOffset;
        char previous = caret > 0 && caret <= Document.Length ? Text[caret - 1] : default;
        bool complete = !_editingCompletion && HasKeyboardFocus && (previous == '.' ||
            (_request?.Complete == true && (char.IsLetterOrDigit(previous) || previous is '_' or '$')));
        Request(complete);
        return base.OnTextChanged(e);
    }

    private void Cancel()
    {
        CancelHover();
        if (_request?.Revision != Document.Revision || Editing.HasPreedit) _issues = [];
        var old = _pending;
        _pending = null;
        _request = null;
        _popup?.Close();
        if (old != null) _ = old.CancelAsync();
        if (Analysis == null) return;
        Analysis = null;
        Invalidate(Affects.Paint);
        if (!IsDisposingOrDisposed) _changed.Raise(EventArgs.Empty);
    }

    private void Request(bool complete)
    {
        Cancel();
        if (IsDisposingOrDisposed || _request != null || _language is not { } provider || Window == null ||
            Application.Current == null || Editing.HasPreedit) return;
        var request = _request = new CodeRequest(Text, Document.Revision, Editing.CaretOffset, _environment,
            complete && HasKeyboardFocus && !ReadOnly)
        { Dark = EffectiveTheme.Background.GetBrightness() < 0.5f };
        var pending = _pending = new CancellationTokenSource();
        _ = AnalyzeAsync(provider, request, pending);
    }

    private async Task AnalyzeAsync(ICodeLanguageProvider provider, CodeRequest request, CancellationTokenSource work)
    {
        var token = work.Token;
        try
        {
            if (!request.Complete) await Task.Delay(100, token);
            var result = await provider.AnalyzeAsync(request, token);
            if (!token.IsCancellationRequested) Present(request, result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
                Present(request, new CodeAnalysis { Diagnostics = [new(0, 0, error.Message)] });
        }
        finally
        {
            if (_pending == work) _pending = null;
            work.Dispose();
        }
    }

    private bool Current(CodeRequest request) => !IsDisposingOrDisposed && ReferenceEquals(request, _request) &&
        request.Revision == Document.Revision && request.Caret == Editing.CaretOffset &&
        request.EnvironmentVersion == _environment && !Editing.HasPreedit && Window != null;

    private void Present(CodeRequest request, CodeAnalysis result)
    {
        if (!Current(request)) return;
        SetColoredRanges(result.Colors);
        Analysis = result;
        _issues = result.Diagnostics;
        Invalidate(Affects.Paint);
        if (request.Complete && result.Completions.Count > 0 && HasKeyboardFocus && !ReadOnly)
            ShowChoices(result.Completions);
        _changed.Raise(EventArgs.Empty);
    }
}
