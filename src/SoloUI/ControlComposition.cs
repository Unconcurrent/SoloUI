using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI;

/// <summary>The position of a visual part in its owner's drawing order.</summary>
public enum CompositionLayer
{
    /// <summary>Draws beneath the control's content.</summary>
    Background,
    /// <summary>Draws before the owner's child controls.</summary>
    Content,
    /// <summary>Draws after the owner's child controls.</summary>
    Overlay,
}

/// <summary>Owns the visual and behavior parts of a control.</summary>
public sealed class ControlComposition
{
    private readonly Control _owner;
    private readonly List<PartEntry> _parts = [];
    private int _visualLayers;

    internal ControlComposition(Control owner) => _owner = owner;

    /// <summary>Adopts a fully constructed part.</summary>
    /// <param name="part">The part to adopt.</param>
    /// <param name="layer">Where the part draws if it is visual.</param>
    public void Add(ControlPart part, CompositionLayer layer) => Add(part, layer, adoptedPart: null);

    internal void Add(ControlPart part, CompositionLayer layer, Action<ControlPart>? adoptedPart)
    {
        ArgumentNullException.ThrowIfNull(part);
        _owner.VerifyPartOwnerAccess();
        part.VerifyAvailable();
        if (layer is < CompositionLayer.Background or > CompositionLayer.Overlay)
        {
            throw new ArgumentOutOfRangeException(nameof(layer));
        }

        var dependencies = part.GetDependencies().ToArray();
        // Reading custom declarations can invoke outside code. Validate ownership again before adoption.
        _owner.VerifyPartOwnerAccess();
        part.VerifyAvailable();
        foreach (var dependency in dependencies)
        {
            if (dependency?.Owner != _owner)
            {
                throw new InvalidOperationException("Adopt a part's dependencies in the same control first.");
            }
        }

        if (part is InputBehavior behavior && (InputAt(behavior.Phase) is not null ||
            behavior.Phase == InputBehaviorPhase.Activation && _owner.HasActivation))
        {
            throw new InvalidOperationException("A control can have one behavior in each input phase.");
        }

        if (part is TextInputPart && TextInput is not null)
        {
            throw new InvalidOperationException("A control can have one native text input part.");
        }

        var index = _parts.Count;
        if (part is TextInputPart input)
        {
            TextInput = input;
        }

        _parts.Add(new PartEntry(part, layer, dependencies));
        if (part is VisualPart) { _visualLayers |= 1 << (int)layer; }
        var adopted = false;
        try
        {
            part.Adopt(_owner);
            HasInputBehaviors |= part is InputBehavior;
            adopted = true;
        }
        finally
        {
            if (!adopted)
            {
                _parts.RemoveAt(index);
                if (part is VisualPart) { RefreshVisualLayer(layer); }
                if (part == TextInput)
                {
                    TextInput = null;
                }
            }
        }

        if (part is VisualPart { PaintBounds: not null } bounded) { _owner.Surface?.TrackVisual(bounded); }
        adoptedPart?.Invoke(part);
        _owner.Invalidate(Affects.Measure | Affects.Paint);
        _owner.InvalidateSelectionOrder();
        if (part is TextInputPart && part.Owner == _owner)
        {
            _owner.Surface?.UpdateTextInputRecipient();
        }
    }

    /// <summary>Releases a part from this composition. The caller then owns its disposal.</summary>
    /// <param name="part">The part to release.</param>
    /// <returns>Whether this composition contained the part.</returns>
    public bool Remove(ControlPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        _owner.VerifyPartOwnerAccess();
        if (part.Owner != _owner)
        {
            return false;
        }

        foreach (var entry in _parts)
        {
            foreach (var dependency in entry.Dependencies)
            {
                if (ReferenceEquals(dependency, part))
                {
                    throw new InvalidOperationException("A part still in use by the composition cannot be removed.");
                }
            }
        }

        var index = 0;
        while (!ReferenceEquals(_parts[index].Part, part))
        {
            index++;
        }
        var removed = _parts[index];
        _parts.RemoveAt(index);
        if (part is VisualPart) { RefreshVisualLayer(removed.Layer); }
        bool boundedOverlay = removed.Layer == CompositionLayer.Overlay && part is VisualPart { PaintBounds: not null };
        if (part is VisualPart { PaintBounds: not null } bounded) { _owner.Surface?.UntrackVisual(bounded); }
        if (part is InputBehavior)
        {
            HasInputBehaviors = _parts.Exists(static entry => entry.Part is InputBehavior);
        }

        if (part == TextInput)
        {
            TextInput = null;
        }

        var failures = default(CleanupFailures);
        failures.Capture(part, static current => current.Release());
        if (!boundedOverlay || !_owner.HasVisualComposition) { _owner.Invalidate(Affects.Measure | Affects.Paint); }
        failures.Capture(_owner, static owner => owner.InvalidateSelectionOrder());
        failures.ThrowIfAny();

        return true;
    }

    /// <summary>Raises a current-state event after this source commits and updates all dependent views.</summary>
    /// <param name="source">The source observed by this composition.</param>
    /// <param name="notification">This control's coalesced event.</param>
    public void BindChangeNotification(TextSource source, ValueChangeEvent<EventArgs> notification)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(notification);
        _owner.VerifyPartOwnerAccess();
        if (notification.Owner != _owner)
        {
            throw new ArgumentException("The event must belong to this control.", nameof(notification));
        }

        foreach (var entry in _parts)
        {
            if (entry.Part is TextNotification binding && binding.Source == source && binding.Notification == notification)
            {
                return;
            }
        }

        Add(new TextNotification(source, notification), CompositionLayer.Content);
    }

    internal bool HasInputBehaviors { get; private set; }
    internal bool HasVisuals => _visualLayers != 0;
    internal bool HasVisualLayer(CompositionLayer layer) => (_visualLayers & (1 << (int)layer)) != 0;

    private void RefreshVisualLayer(CompositionLayer layer)
    {
        foreach (var entry in _parts)
        {
            if (entry.Layer == layer && entry.Part is VisualPart) { return; }
        }
        _visualLayers &= ~(1 << (int)layer);
    }


    internal InputBehavior? InputAt(InputBehaviorPhase phase)
    {
        foreach (var entry in _parts)
        {
            if (entry.Part is InputBehavior behavior && behavior.Phase == phase)
            {
                return behavior;
            }
        }

        return null;
    }

    internal TextInputPart? TextInput { get; private set; }

    internal List<PartEntry> Parts => _parts;

    internal void DisposeParts(ref CleanupFailures failures)
    {
        while (_parts.Count != 0)
        {
            var entry = _parts[^1];
            var part = entry.Part;
            _parts.RemoveAt(_parts.Count - 1);
            if (part is VisualPart) { RefreshVisualLayer(entry.Layer); }
            if (part == TextInput)
            {
                TextInput = null;
            }

            Control.DisposeOwnedPart(part, ref failures);
        }
    }

    private sealed class TextNotification(TextSource source, ValueChangeEvent<EventArgs> notification) : ControlPart
    {
        private IDisposable? _subscription;

        internal TextSource Source { get; } = source;

        internal ValueChangeEvent<EventArgs> Notification { get; } = notification;

        internal override void Adopted() => _subscription = Source.Subscribe(apply: null, Publish);

        internal override void Released()
        {
            _subscription?.Dispose();
            _subscription = null;
        }

        private void Publish()
        {
            if (Owner is { CanDeliverOwnedEvent: true })
            {
                Notification.Raise(EventArgs.Empty);
            }
        }
    }

    internal readonly record struct PartEntry(ControlPart Part, CompositionLayer Layer, ControlPart[] Dependencies);
}
