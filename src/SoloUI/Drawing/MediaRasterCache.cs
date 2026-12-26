using System.Drawing;

namespace SoloUI.Drawing;

internal sealed class MediaRasterCache(int capacity = 32)
{
    private const int _maximumBytes = 64 * 1024 * 1024;
    private readonly Entry[] _entries = CreateEntries(capacity);
    private long _clock;
    private long _bytes;

    internal Bitmap? GetIcon(Icon icon, int width, int height, float scale, Color color)
        => Get(icon, null, new(width, height, scale, ImageSizing.Fit, color, 0));

    internal Bitmap? GetImage(Bitmap source, int width, int height, Rectangle crop, float scale, ImageSizing sizing,
        Color background, float amount)
        => Get(null, source, new(width, height, scale, sizing, amount == 0 ? Color.Empty : background, amount, crop));

    private Bitmap? Get(Icon? icon, Bitmap? source, RasterRequest request)
    {
        object owner = (object?)icon ?? source ?? throw new InvalidOperationException("A raster request needs source artwork.");
        int width = source is null ? request.Width : request.Crop.Width;
        int height = source is null ? request.Height : request.Crop.Height;
        long pixels = (long)width * height;
        if (pixels > _maximumBytes / 4) { return null; }
        long bytes = pixels * 4;
        Entry? oldest = null;
        foreach (Entry entry in _entries)
        {
            if (entry.Request.Equals(request) && entry.Source is { } reference
                && reference.TryGetTarget(out object? previous) && ReferenceEquals(previous, owner))
            {
                entry.Used = ++_clock;
                return entry.Image;
            }
            if (oldest is null || entry.Used < oldest.Used) { oldest = entry; }
        }
        Entry target = oldest ?? throw new InvalidOperationException("The icon cache has no storage slots.");
        long oldBytes = target.Image is { } old ? (long)old.Stride * old.Height : 0;
        _bytes -= oldBytes;
        target.Request = default;
        EvictToFit(target, bytes);
        if (target.Image is null || target.Width != width || target.Height != height)
        {
            target.Release();
            target.Image = new(width, height);
            target.Canvas = new(target.Image);
            target.Width = width;
            target.Height = height;
            target.Damage = new Rectangle[] { new(0, 0, width, height) };
        }
        Bitmap image = target.Image;
        Canvas canvas = target.Canvas ?? throw new InvalidOperationException("The icon cache has no canvas.");
        image.WritablePixels.Clear();
        canvas.BeginPaint(Point.Empty, 1, target.Damage);
        try
        {
            if (icon is not null) { canvas.DrawIconArtwork(icon, 0, 0, width, height, request.Scale, request.Color); }
            else if (source is not null)
            {
                // Keep sampling coordinates relative to the complete destination, including for Fit and Fill.
                canvas.DrawImageArtwork(source, -request.Crop.X, -request.Crop.Y, request.Width, request.Height,
                    request.Scale, request.Sizing, request.Color, request.Amount);
            }
            if (target.Source is { } reference) { reference.SetTarget(owner); }
            else { target.Source = new(owner); }
            target.Request = request;
        }
        finally { canvas.AbortPaint(); _bytes += bytes; }
        target.Used = ++_clock;
        return image;
    }

    private void EvictToFit(Entry target, long bytes)
    {
        while (_bytes + bytes > _maximumBytes)
        {
            Entry? victim = null;
            foreach (Entry entry in _entries)
            {
                if (entry != target && entry.Image is not null && (victim is null || entry.Used < victim.Used)) { victim = entry; }
            }
            if (victim is null) { break; }
            _bytes -= (long)victim.Width * victim.Height * 4;
            victim.Release();
        }
    }

    private static Entry[] CreateEntries(int capacity)
    {
        Entry[] entries = new Entry[capacity];
        for (int i = 0; i < entries.Length; i++) { entries[i] = new(); }
        return entries;
    }

    private readonly record struct RasterRequest(int Width, int Height, float Scale, ImageSizing Sizing, Color Color,
        float Amount, Rectangle Crop = default);

    private sealed class Entry
    {
        internal RasterRequest Request;
        // A cached raster never extends the lifetime of the source artwork.
        internal WeakReference<object>? Source;
        internal Bitmap? Image;
        internal Canvas? Canvas;
        internal Rectangle[] Damage = [];
        internal int Width;
        internal int Height;
        internal long Used;

        internal void Release()
        {
            Request = default;
            Image?.Dispose();
            Image = null;
            Canvas = null;
            Damage = [];
            Used = 0;
        }
    }
}
