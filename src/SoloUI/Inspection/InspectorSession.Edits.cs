using System.Globalization;

namespace SoloUI.Inspection;

/// <summary>A reversible declared-value edit. Restoring refuses to overwrite a later edit.</summary>
public sealed class InspectorEdit
{
    private readonly Func<Result<InspectorState, InspectorException>> _restore;

    internal InspectorEdit(int id, string property, string before, string after,
        Func<Result<InspectorState, InspectorException>> restore)
    { Id = id; Property = property; Before = before; After = after; _restore = restore; }

    /// <summary>Gets the session edit reference.</summary>
    public int Id { get; }
    /// <summary>Gets the edited declaration.</summary>
    public string Property { get; }
    /// <summary>Gets the original declaration's description.</summary>
    public string Before { get; }
    /// <summary>Gets the applied value's description.</summary>
    public string After { get; }
    /// <summary>Restores the original declaration once, unless the application has since changed it.</summary>
    /// <returns>The state after restoration or a conflict/stale-target refusal.</returns>
    public Result<InspectorState, InspectorException> Restore() => _restore();
}

public sealed partial class InspectorSession
{
    private readonly Dictionary<int, InspectorEdit> _edits = [];
    private int _nextEdit;

    /// <summary>Edits any public typed design declaration using its ordinary setter and exact declaration reader.</summary>
    /// <typeparam name="TOwner">The declaration owner.</typeparam>
    /// <typeparam name="TValue">The declared value type.</typeparam>
    /// <param name="target">The owner target.</param>
    /// <param name="member">The existing public design member.</param>
    /// <param name="value">The new value.</param>
    /// <returns>The reversible edit or a refusal.</returns>
    public Result<InspectorEdit, InspectorException> Edit<TOwner, TValue>(InspectorTarget target,
        DesignValue<TOwner, TValue> member, TValue value) where TOwner : class => Run(() =>
    {
        ArgumentNullException.ThrowIfNull(member);
        var control = Validate(target).Control;
        if (control is not TOwner owner || !control.Design.Contains(member))
        { throw Failure("Unavailable", "The declaration does not belong to this control."); }
        return EditDeclaration(Target(control), member.Name, (IDesignValue)member, value, owner);
    });

    /// <summary>Changes the window's immutable row-height theme metric and preserves its original theme declaration.</summary>
    /// <param name="target">Any control in the affected window.</param>
    /// <param name="height">The positive logical row height.</param>
    /// <returns>The reversible window theme edit.</returns>
    public Result<InspectorEdit, InspectorException> EditRowHeight(InspectorTarget target, float height) => Run(() =>
    {
        var control = Validate(target).Control;
        target = Target(control);
        var window = control.Window ?? throw Failure("StaleTarget", "The owner window has retired.");
        var original = window.Theme;
        var effective = window.EffectiveTheme;
        var replacement = effective with { Metrics = effective.Metrics with { RowHeight = height } };
        window.Theme = replacement;
        _pump?.Invoke();
        int id = ++_nextEdit;
        var edit = new InspectorEdit(id, "Window.Theme.Metrics.RowHeight",
            original is null ? "inherited" : effective.Metrics.RowHeight.ToString(CultureInfo.InvariantCulture),
            height.ToString(CultureInfo.InvariantCulture), () => Run(() =>
            {
                Validate(target);
                if (!_edits.ContainsKey(id)) { throw Failure("StaleEdit", "This edit was already restored."); }
                if (!ReferenceEquals(window.Theme, replacement))
                { throw Failure("Conflict", "The window theme changed after this edit; it has not been overwritten."); }
                window.Theme = original;
                _edits.Remove(id);
                _pump?.Invoke();
                return State(Target(control));
            }));
        _edits.Add(id, edit);
        return edit;
    });

    private InspectorEdit EditDeclaration(InspectorTarget target, string name, IDesignValue member, object? value, object owner)
    {
        if (Sensitive(target.Control)) { throw Failure("Refused", "Sensitive declarations cannot be read or edited."); }
        bool declared = member.TryReadDeclared(owner, out var before);
        member.SetValue(owner, value);
        bool appliedDeclaration = member.TryReadDeclared(owner, out var applied);
        _pump?.Invoke();
        int id = ++_nextEdit;
        var edit = new InspectorEdit(id, name, declared ? Describe(before) : "inherited", Describe(applied), () => Run(() =>
        {
            Validate(target);
            if (!_edits.ContainsKey(id)) { throw Failure("StaleEdit", "This edit was already restored."); }
            bool currentDeclaration = member.TryReadDeclared(owner, out var current);
            if (appliedDeclaration != currentDeclaration || !Equals(applied, current))
            { throw Failure("Conflict", "The declaration changed after this edit; it has not been overwritten."); }
            if (declared) { member.SetValue(owner, before); } else { member.Reset(owner); }
            _edits.Remove(id);
            _pump?.Invoke();
            return State(Target(target.Control));
        }));
        _edits.Add(id, edit);
        return edit;
    }

    private static string Describe(object? value) => value switch
    {
        null => "null",
        IFormattable formatted => formatted.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
