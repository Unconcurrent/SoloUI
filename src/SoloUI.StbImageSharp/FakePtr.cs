namespace StbImageSharp;

// Preserve the ordered decoder algorithms while replacing pointer arithmetic with checked managed spans.
internal struct FakePtr<T> where T : unmanaged
{
    internal static FakePtr<T> Null => default;
    private readonly T[]? _data;
    internal long Offset { get; set; }
    internal readonly bool IsNull => _data is null;
    internal readonly T[] Data => _data ?? throw new InvalidDataException("Missing image buffer.");
    internal readonly int Length => Data.Length;

    internal T this[long index]
    {
        readonly get => Data.AsSpan()[Index(index)];
        set => Data.AsSpan()[Index(index)] = value;
    }

    internal T FirstValue
    {
        readonly get => this[0];
        set => this[0] = value;
    }

    internal FakePtr(T[] data, long offset = 0) { _data = data; Offset = offset; }
    internal FakePtr(long size)
    {
        if (size < 0 || size > Array.MaxLength) { throw new InvalidDataException("Image storage exceeds the array limit."); }
        _data = new T[(int)size];
        Offset = 0;
    }

    internal readonly FakePtr<T> SubBuffer(long offset) => this + offset;
    internal void Write(T value) { this[0] = value; Offset++; }
    internal void Write(T[] value) { value.AsSpan().CopyTo(Slice(0, value.Length)); Offset += value.Length; }
    internal T Read() { T value = this[0]; Offset++; return value; }
    internal readonly void Set(T value, long size) => Slice(0, size).Fill(value);
    internal readonly void Set(T value) => Set(value, Data.Length - Offset);
    internal readonly void Copy(long offset, FakePtr<T> source, long sourceOffset, long size)
        => source.Slice(sourceOffset, size).CopyTo(Slice(offset, size));
    internal readonly void Copy(FakePtr<T> source, long size) => Copy(0, source, 0, size);
    internal readonly void Copy(long offset, T[] source, long sourceOffset, long size)
        => new FakePtr<T>(source).Slice(sourceOffset, size).CopyTo(Slice(offset, size));
    internal readonly FakePtr<T> Expand(long size)
    {
        if (size <= Data.Length) { return this; }
        FakePtr<T> larger = new(size);
        Data.AsSpan().CopyTo(larger.Data);
        larger.Offset = Offset;
        return larger;
    }

    internal readonly Span<T> Slice(long index, long length)
    {
        long start = checked(Offset + index);
        if (start < 0 || start > Data.Length || length < 0 || length > Data.Length - start)
        {
            throw new InvalidDataException("Image data refers outside its buffer.");
        }
        return Data.AsSpan((int)start, (int)length);
    }

    private readonly int Index(long index)
    {
        long position = checked(Offset + index);
        if (position < 0 || position >= Data.Length) { throw new InvalidDataException("Image sample lies outside its buffer."); }
        return (int)position;
    }

    public static FakePtr<T> operator +(FakePtr<T> buffer, long offset) => new(buffer.Data, checked(buffer.Offset + offset));
    public static FakePtr<T> operator -(FakePtr<T> buffer, long offset) => new(buffer.Data, checked(buffer.Offset - offset));
}
