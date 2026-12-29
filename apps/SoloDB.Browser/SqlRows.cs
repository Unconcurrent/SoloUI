using System.Collections;
using System.Text;

namespace SoloDB.Browser;

// The original SQLite statement can mutate data. Spool completed pages once
// so scrolling and export never replay it or retain a database reader.
internal sealed class SqlRows(int width) : IReadOnlyList<SqlCell[]>, IDisposable
{
    private const int _pageSize = 128;
    private readonly List<SqlCell[]> _tail = new(_pageSize);
    private readonly List<long> _offsets = [];
    private SqlCell[][]? _page;
    private int _loaded = -1;
    private FileStream? _file;
    public int Count => _offsets.Count * _pageSize + _tail.Count;

    internal void Add(SqlCell[] row)
    {
        if (_tail.Count == _pageSize)
        {
            _file ??= new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            _offsets.Add(_file.Position);
            using var writer = new BinaryWriter(_file, Encoding.UTF8, leaveOpen: true);
            foreach (var item in _tail)
                foreach (var cell in item)
                {
                    writer.Write(cell.Kind);
                    writer.Write(cell.Display);
                }
            _tail.Clear();
        }
        _tail.Add(row);
    }

    public SqlCell[] this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            int page = index / _pageSize;
            if (page == _offsets.Count) return _tail[index % _pageSize];
            lock (_offsets)
            {
                if (page != _loaded)
                {
                    _file!.Position = _offsets[page];
                    using var reader = new BinaryReader(_file, Encoding.UTF8, leaveOpen: true);
                    _page = new SqlCell[_pageSize][];
                    for (int i = 0; i < _pageSize; i++)
                    {
                        var cells = _page[i] = new SqlCell[width];
                        for (int j = 0; j < width; j++)
                        {
                            var kind = reader.ReadString();
                            var display = reader.ReadString();
                            cells[j] = kind == "TEXT" ? SqlCell.Read(display) : new(kind, display);
                        }
                    }
                    _loaded = page;
                }
                return _page![index % _pageSize];
            }
        }
    }

    public IEnumerator<SqlCell[]> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public void Dispose() => _file?.Dispose();
}
