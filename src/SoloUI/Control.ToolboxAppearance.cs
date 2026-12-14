namespace SoloUI;

public abstract partial class Control
{
    [ThreadStatic]
    private static ToolboxPaintAppearance? _toolboxAppearance;

    private static ToolboxPaintAppearance? ToolboxAppearance => _toolboxAppearance;

    private Control? AppearanceParent => ReferenceEquals(_toolboxAppearance?.Specimen, this)
        ? _toolboxAppearance.Destination : _parent;

    private sealed record ToolboxPaintAppearance(Control Specimen, Control Destination, Theme Theme)
    {
        internal bool Contains(Control control)
        {
            for (Control? candidate = control; candidate is not null; candidate = candidate._parent)
            {
                if (ReferenceEquals(candidate, Specimen)) { return true; }
            }
            return false;
        }
    }

    internal readonly struct ToolboxAppearanceScope : IDisposable
    {
        private readonly ToolboxPaintAppearance? _previous;
        private readonly bool _applied;

        internal ToolboxAppearanceScope(Control specimen, Control destination)
        {
            _previous = _toolboxAppearance;
            _toolboxAppearance = new(specimen, destination, destination.EffectiveTheme);
            _applied = true;
        }

        public void Dispose()
        {
            if (_applied) { _toolboxAppearance = _previous; }
        }
    }
}
