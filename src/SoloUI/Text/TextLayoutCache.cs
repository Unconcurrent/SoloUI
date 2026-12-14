using System.Drawing;

namespace SoloUI.Text;

internal sealed class TextLayoutCache
{
    private readonly FontRegistry _registry;
    private readonly TextLayoutBuilder _builder;
    private readonly TextLruCache<Key, TextLayoutBuffer> _layouts;
    private readonly TextLruCache<Key, SnapshotSlot> _snapshots = new(32, 4 * 1024 * 1024, static () => new(), maximumSpares: 0);

    internal object RowCacheIdentity { get; } = new();
    internal long FontGeneration => _registry.Generation;

    internal TextLayoutCache(FontRegistry registry, int maximumEntries = 8192, long maximumBytes = 32 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        _registry = registry;
        // A caller may disable result caching while still reusing bounded memory to prepare each new row.
        _layouts = new(maximumEntries, maximumBytes - (maximumBytes / 2), static () => new(),
            retainedSize: static value => value.CapacityBytes, maximumSpareBytes: 2 * 1024 * 1024);
        _builder = new(new TextRunCache(registry, Math.Max(4, maximumEntries), maximumBytes / 2));
    }

    internal TextLruCache<Key, TextLayoutBuffer>.Lease Acquire(string text, Font font, TextLayoutOptions options,
        RowTextBatch? rowBatch = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Acquire(new TextInput(text, rowBatch), font, options);
    }

    internal TextLruCache<Key, TextLayoutBuffer>.Lease Acquire(TextSource source, int start, int length, Font font,
        TextLayoutOptions options, TextStyles? styles = null, RowTextBatch? rowBatch = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var read = source.Read();
        ReadOnlySpan<char> characters = read.Span.Slice(start, length);
        var key = source.GetContentKey(start, length) with { Style = styles?.Identity };
        // An immutable string identifies its content independently of the revision of the document presenting it.
        long revision = key.Text is null ? read.Revision : 0;
        if (key.Text is null || styles is not null) { rowBatch = null; }
        return Acquire(new TextInput(key, revision, characters, styles, rowBatch: rowBatch), font, options);
    }

    private TextLruCache<Key, TextLayoutBuffer>.Lease Acquire(scoped TextInput input, Font font, TextLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(font);
        Key key = new(input.Key, font, options, _registry.Generation);
        if (_layouts.TryAcquire(key, out var cached, input.Revision, input.RowBatch)) { return cached; }
        var lease = _layouts.AcquireForBuild(key, input.RowBatch);
        bool complete = false;
        try
        {
            _builder.BuildInto(input, font, options, lease.Value);
            key = key with { Generation = _registry.Generation };
            _layouts.Publish(key, lease, lease.Value.CapacityBytes, input.Revision);
            complete = true;
            return lease;
        }
        finally
        {
            if (!complete) { lease.Dispose(); }
        }
    }

    internal SizeF Measure(string text, Font font, TextLayoutOptions options)
    {
        using var lease = Acquire(text, font, options);
        return new((float)lease.Value.Width, (float)lease.Value.Height);
    }

    internal void BuildTransient(ReadOnlySpan<char> text, Font font, TextLayoutOptions options, TextLayoutBuffer destination) =>
        _builder.BuildInto(new TextInput(default, 0, text, transient: true), font, options, destination);

    internal TextLayout CreateSnapshot(string text, Font font, TextLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        Key key = new(new TextInput(text).Key, font, options, _registry.Generation);
        if (_snapshots.TryAcquire(key, out var cached))
        {
            using var held = cached;
            return held.Value.Layout ?? throw new InvalidOperationException("No prepared text snapshot.");
        }

        using var source = Acquire(text, font, options);
        using var destination = _snapshots.AcquireForBuild(key);
        TextLayout result = source.Value.Snapshot();
        destination.Value.Layout = result;
        key = key with { Generation = _registry.Generation };
        _snapshots.Publish(key, destination, result.StorageBytes);
        return result;
    }

    internal readonly record struct Key(TextContentKey Text, Font Font, TextLayoutOptions Options, long Generation);

    private sealed class SnapshotSlot
    {
        internal TextLayout? Layout { get; set; }
    }
}
