namespace SoloUI.Platform;

// An eager prefix can stand alone or precede a provider-owned, demand-indexed order.
internal readonly struct FontFallbackCandidates(
    IReadOnlyList<SystemFontFace> prefix, IFontFallbackOrder? tail = null)
{
    internal long RetainedBytes
    {
        get
        {
            long bytes = 96;
            for (int index = 0; index < prefix.Count; index++)
            {
                bytes += DescriptorBytes(prefix[index]);
            }
            return bytes;
        }
    }

    internal static long DescriptorBytes(SystemFontFace face) => 56 + (2L * face.Path.Length);

    public Cursor GetEnumerator() => new(prefix, tail);

    internal struct Cursor(IReadOnlyList<SystemFontFace> prefix, IFontFallbackOrder? tail) : IDisposable
    {
        private int _prefixIndex;
        private int _tailIndex;
        public SystemFontFace Current { get; private set; }

        public bool MoveNext()
        {
            if (_prefixIndex < prefix.Count)
            {
                var requested = prefix[_prefixIndex++];
                Current = tail?.WithKnownCoverage(requested) ?? requested;
                return true;
            }

            while (tail is not null && tail.TryGetAt(_tailIndex++, out var face))
            {
                if (Contains(face)) { continue; }
                Current = face;
                return true;
            }

            return false;
        }

        public readonly void Dispose() => tail?.EndSearch();

        private readonly bool Contains(SystemFontFace face)
        {
            for (int index = 0; index < prefix.Count; index++)
            {
                if (prefix[index] == face) { return true; }
            }
            return false;
        }
    }
}

internal interface IFontFallbackOrder
{
    bool TryGetAt(int index, out SystemFontFace face);
    SystemFontFace WithKnownCoverage(SystemFontFace face) => face;
    void EndSearch() { }
}
