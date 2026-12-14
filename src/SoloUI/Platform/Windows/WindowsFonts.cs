using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// DirectWrite owns the installed catalogue, including user fonts and collection face indices.
internal sealed unsafe partial class WindowsFonts : IFontFallbackOrder, IDisposable
{
    private static readonly Guid _factoryId = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    private static readonly Guid _family1 = new("da20d8ef-812a-4c43-9802-62ec4abd7adf");
    private static readonly Guid _font3 = new("29748ed6-8c9c-4a6a-be0b-d912e8538944");
    private static readonly Guid _localFileLoader = new("b2d9f3ec-c9fe-4a11-a2ec-d86208f7c0a2");
    private const uint _cmapTag = 0x70616d63;
    private const int _maximumCatalogueCoverageBytes = 8 * 1024 * 1024;
    private const int _maximumTableBytes = 256 * 1024;
    private const int _coverageOverheadBytes = 96;
    // One prefix of a fixed collection snapshot. Cmap copies have a separate byte budget.
    private readonly List<SystemFontFace> _systemOrder = [];
    private Dictionary<SystemFontFace, FontCoverage>? _maps;
    private HashSet<SystemFontFace>? _seen;
    private int _coverageBudget = _maximumCatalogueCoverageBytes;
    private long _descriptorBytes;
    private nint _collection;
    private nint _family;
    private uint _familyCount;
    private uint _familyIndex;
    private uint _memberCount;
    private uint _memberIndex;
    private bool _complete;

    internal long RetainedBytes => _descriptorBytes + _maximumCatalogueCoverageBytes - _coverageBudget
        + (24L * (_systemOrder.Capacity - _systemOrder.Count)) + (32L * (_seen?.Capacity ?? 0))
        + (48L * (_maps?.EnsureCapacity(0) ?? 0));

    internal static List<SystemFontFace> Family(string family) => Family(family, catalogue: null);

    internal static IReadOnlyList<string> FamilyNames()
    {
        var collection = OpenCollection();
        if (collection == 0) { return []; }
        var result = new List<string>();
        try
        {
            uint count = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(collection, 3))(collection);
            for (uint index = 0; index < count; index++)
            {
                nint family = 0;
                if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(collection, 4))(
                    collection, index, &family) < 0) { continue; }
                try
                {
                    if (ReadFamilyName(family) is { Length: > 0 } name) { result.Add(name); }
                }
                finally { WindowsCom.Release(family); }
            }
            return result;
        }
        finally { WindowsCom.Release(collection); }
    }

    private static string? ReadFamilyName(nint family)
    {
        nint names = 0;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(family, 6))(family, &names) < 0) { return null; }
        try
        {
            uint length = 0;
            if (((delegate* unmanaged[Stdcall]<nint, uint, uint*, int>)WindowsCom.Method(names, 7))(names, 0, &length) < 0)
            {
                return null;
            }
            var buffer = new char[checked((int)length + 1)];
            fixed (char* destination = buffer)
            {
                return ((delegate* unmanaged[Stdcall]<nint, uint, char*, uint, int>)WindowsCom.Method(names, 8))(
                    names, 0, destination, (uint)buffer.Length) >= 0 ? new string(buffer, 0, (int)length) : null;
            }
        }
        finally { WindowsCom.Release(names); }
    }

    private static List<SystemFontFace> Family(string family, WindowsFonts? catalogue)
    {
        if (string.IsNullOrWhiteSpace(family) || family.Contains('\0', StringComparison.Ordinal))
        {
            return [];
        }

        var collection = OpenCollection();
        if (collection == 0)
        {
            return [];
        }

        try
        {
            uint index = 0;
            int exists = 0;
            fixed (char* name = family)
            {
                var hr = ((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)WindowsCom.Method(collection, 5))(
                    collection, name, &index, &exists);
                if (hr < 0 || exists == 0)
                {
                    return [];
                }
            }

            var faces = new List<SystemFontFace>();
            ReadFamily(collection, index, faces, catalogue);
            return faces;
        }
        finally
        {
            WindowsCom.Release(collection);
        }
    }

    internal FontFallbackCandidates Fallback(FontQuery query)
        => new(Family(query.Family, this), this);

    public SystemFontFace WithKnownCoverage(SystemFontFace face)
        => face.Coverage is null && _maps?.TryGetValue(face, out var coverage) == true ? face with { Coverage = coverage } : face;

    public bool TryGetAt(int index, out SystemFontFace face)
    {
        while (index >= _systemOrder.Count && TryReadNext(out var next))
        {
            _descriptorBytes += FontFallbackCandidates.DescriptorBytes(next);
            _systemOrder.Add(next);
        }

        if (index < _systemOrder.Count)
        {
            face = WithKnownCoverage(_systemOrder[index]);
            return true;
        }

        face = default;
        return false;
    }

    private bool TryReadNext(out SystemFontFace face)
    {
        if (!_complete && (_collection != 0 || OpenSystemOrder()))
        {
            while (_memberIndex < _memberCount || AdvanceFamily())
            {
                if (ReadFont(_family, _memberIndex++, this, _seen) is { } next)
                {
                    face = next;
                    return true;
                }
            }
            CloseSystemOrder();
        }

        face = default;
        return false;
    }

    private bool OpenSystemOrder()
    {
        _collection = OpenCollection();
        if (_collection == 0)
        {
            _complete = true;
            return false;
        }

        _familyCount = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(_collection, 3))(_collection);
        _seen = [];
        return true;
    }

    private bool AdvanceFamily()
    {
        WindowsCom.Release(_family);
        _family = 0;
        while (_familyIndex < _familyCount)
        {
            nint family = 0;
            var getFamily = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(_collection, 4);
            if (getFamily(_collection, _familyIndex++, &family) < 0) { continue; }

            uint count = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(family, 4))(family);
            if (count == 0)
            {
                WindowsCom.Release(family);
                continue;
            }

            _family = family;
            _memberCount = count;
            _memberIndex = 0;
            return true;
        }

        return false;
    }

    private void CloseSystemOrder()
    {
        WindowsCom.Release(_family);
        WindowsCom.Release(_collection);
        _family = 0;
        _collection = 0;
        _seen = null;
        _complete = true;
    }

    public void Dispose()
    {
        CloseSystemOrder();
        _systemOrder.Clear();
        _systemOrder.Capacity = 0;
        _maps = null;
        _descriptorBytes = 0;
        _coverageBudget = _maximumCatalogueCoverageBytes;
    }

    private static nint OpenCollection()
    {
        var hr = DWriteCreateFactory(0, in _factoryId, out var factory);
        if (hr < 0)
        {
            return 0;
        }

        try
        {
            nint collection = 0;
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)WindowsCom.Method(factory, 3))(factory, &collection, 0);
            return hr >= 0 ? collection : 0;
        }
        finally
        {
            WindowsCom.Release(factory);
        }
    }

    private static void ReadFamily(nint collection, uint index, List<SystemFontFace> result, WindowsFonts? catalogue)
    {
        nint family = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(collection, 4))(
            collection, index, &family) < 0)
        {
            return;
        }

        try
        {
            var count = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(family, 4))(family);
            HashSet<SystemFontFace>? seen = count > 1 ? [] : null;
            for (uint member = 0; member < count; member++)
            {
                if (ReadFont(family, member, catalogue, seen) is { } face)
                {
                    result.Add(face);
                }
            }
        }
        finally
        {
            WindowsCom.Release(family);
        }
    }

    private static SystemFontFace? ReadFont(nint family, uint member, WindowsFonts? catalogue, HashSet<SystemFontFace>? seen)
    {
        if (seen is { Count: > 0 } && IsIndexedDuplicate(family, member, seen)) { return null; }
        nint font = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(family, 5))(family, member, &font) < 0)
        {
            return null;
        }

        nint face = 0;
        nint file = 0;
        try
        {
            if (seen is { Count: > 0 } && IsKnownDuplicate(font, seen)) { return null; }
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(font, 13))(font, &face) < 0)
            {
                return null;
            }

            var files = (delegate* unmanaged[Stdcall]<nint, uint*, nint*, int>)WindowsCom.Method(face, 4);
            uint count = 0;
            if (files(face, &count, null) < 0 || count != 1 || files(face, &count, &file) < 0)
            {
                return null;
            }

            var index = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(face, 5))(face);
            var path = GetPath(file);
            if (path is null) { return null; }

            var descriptor = new SystemFontFace(path, checked((int)index));
            // Duplicate catalogue entries must not consume the shared cmap budget.
            if (seen is not null && !seen.Add(descriptor)) { return null; }
            catalogue?.RememberCoverage(descriptor, face);
            return descriptor;
        }
        finally
        {
            WindowsCom.Release(file);
            WindowsCom.Release(face);
            WindowsCom.Release(font);
        }
    }

    private static bool IsIndexedDuplicate(nint family, uint member, HashSet<SystemFontFace> seen)
    {
        if (WindowsCom.Query(family, _family1, out var family1) < 0) { return false; }
        nint reference = 0;
        try
        {
            // The newer interface indexes the same family list. Only accepted local identities can skip GetFont.
            return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)WindowsCom.Method(family1, 11))(
                family1, member, &reference) >= 0 && IsKnownReference(reference, seen);
        }
        finally
        {
            WindowsCom.Release(reference);
            WindowsCom.Release(family1);
        }
    }

    private static bool IsKnownDuplicate(nint font, HashSet<SystemFontFace> seen)
    {
        // IDWriteFont3 and IDWriteFont2 share an IID. The newer vtable starts with Windows 10.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10) || WindowsCom.Query(font, _font3, out var font3) < 0) { return false; }
        nint reference = 0;
        try
        {
            return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(font3, 21))(
                font3, &reference) >= 0 && IsKnownReference(reference, seen);
        }
        finally
        {
            WindowsCom.Release(reference);
            WindowsCom.Release(font3);
        }
    }

    private static bool IsKnownReference(nint reference, HashSet<SystemFontFace> seen)
    {
        if (reference == 0) { return false; }
        nint file = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(reference, 8))(reference, &file) < 0 ||
                file == 0)
            {
                return false;
            }

            var index = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(reference, 6))(reference);
            return index <= int.MaxValue && GetPath(file) is { } path && seen.Contains(new SystemFontFace(path, (int)index));
        }
        finally
        {
            WindowsCom.Release(file);
        }
    }

    private void RememberCoverage(SystemFontFace descriptor, nint face)
    {
        if (_maps?.ContainsKey(descriptor) != true && ReadCoverage(face, ref _coverageBudget) is { } coverage)
        {
            (_maps ??= []).Add(descriptor, coverage);
        }
    }

    private static FontCoverage? ReadCoverage(nint face, ref int coverageBudget)
    {
        if (coverageBudget <= _coverageOverheadBytes) { return null; }

        var tryGetTable = (delegate* unmanaged[Stdcall]<nint, uint, byte**, uint*, nint*, int*, int>)WindowsCom.Method(face, 12);
        byte* data = null;
        uint size = 0;
        nint context = 0;
        int exists = 0;
        if (tryGetTable(face, _cmapTag, &data, &size, &context, &exists) < 0 || exists == 0) { return null; }

        try
        {
            if (data is null || size == 0 || size > Math.Min(_maximumTableBytes, coverageBudget - _coverageOverheadBytes))
            {
                return null;
            }

            var coverage = FontCoverage.Copy(new ReadOnlySpan<byte>(data, (int)size));
            if (coverage is not null) { coverageBudget -= (int)size + _coverageOverheadBytes; }
            return coverage;
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, void>)WindowsCom.Method(face, 13))(face, context);
        }
    }

    private static string? GetPath(nint file)
    {
        nint key = 0;
        uint keySize = 0;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, uint*, int>)WindowsCom.Method(file, 3))(file, &key, &keySize) < 0)
        {
            return null;
        }

        nint loader = 0;
        nint local = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(file, 4))(file, &loader) < 0 ||
                WindowsCom.Query(loader, _localFileLoader, out local) < 0)
            {
                return null;
            }

            uint length = 0;
            if (((delegate* unmanaged[Stdcall]<nint, nint, uint, uint*, int>)WindowsCom.Method(local, 4))(
                local, key, keySize, &length) < 0 || length is 0 or > 32767)
            {
                return null;
            }

            Span<char> path = length <= 1023 ? stackalloc char[(int)length + 1] : new char[(int)length + 1];
            fixed (char* buffer = path)
            {
                var hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint, char*, uint, int>)WindowsCom.Method(local, 5))(
                    local, key, keySize, buffer, length + 1);
                return hr >= 0 ? new string(path[..(int)length]) : null;
            }
        }
        finally
        {
            WindowsCom.Release(local);
            WindowsCom.Release(loader);
        }
    }

    [LibraryImport("dwrite.dll")]
    private static partial int DWriteCreateFactory(uint type, in Guid iid, out nint factory);
}
