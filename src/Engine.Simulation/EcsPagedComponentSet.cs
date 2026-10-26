using System.Collections;
using System.Numerics;

namespace Engine.Simulation;

/// <summary>Private 32-slot COW pages. Numeric-only schemas keep authoritative
/// values in field columns; mixed schemas retain immutable component references.</summary>
internal sealed class EcsPagedComponentSet : IEnumerable<KeyValuePair<int, EcsComponent>>
{
    internal const int PageSize = 32;
    private readonly Dictionary<int, Page> _pages;
    private readonly EcsComponentSchema _schema;
    internal bool IsNumeric { get; }
    internal long NumericEncodedSize { get; }
    private object _writeOwner = new();

    private sealed class Page(object owner, EcsComponent?[] values, long[][]? columns, uint present)
    {
        internal readonly object Owner = owner;
        // Numeric values are authoritative in Columns; Values is only an
        // immutable boundary cache. Materialization does not alter a value.
        internal readonly EcsComponent?[] Values = values;
        internal readonly long[][]? Columns = columns;
        internal uint Present = present;
    }

    internal EcsPagedComponentSet(EcsComponentSchema schema)
    {
        _schema = schema; _pages = [];
        IsNumeric = schema.FieldSpan.ToArray().All(field => field.Kind is EcsValueKind.Int64 or EcsValueKind.Boolean);
        if (IsNumeric)
        {
            NumericEncodedSize = 40;
            foreach (var field in schema.FieldSpan) NumericEncodedSize += 40 + (field.Kind == EcsValueKind.Int64 ? 8 : 1);
        }
    }
    private EcsPagedComponentSet(EcsPagedComponentSet source, Dictionary<int, Page> pages)
    { _schema = source._schema; IsNumeric = source.IsNumeric; NumericEncodedSize = source.NumericEncodedSize; _pages = pages; }

    internal EcsPagedComponentSet Copy()
    {
        // The coordinator rotates both owners before workers receive wrappers.
        _writeOwner = new();
        return new(this, new Dictionary<int, Page>(_pages));
    }
    internal bool ContainsKey(int index) => _pages.TryGetValue(index / PageSize, out var page)
        && (page.Present & (1u << (index % PageSize))) != 0;
    internal bool SharesPage(EcsPagedComponentSet other, int index)
    {
        bool left = _pages.TryGetValue(index / PageSize, out var a);
        bool right = other._pages.TryGetValue(index / PageSize, out var b);
        return !left && !right || left && right && ReferenceEquals(a, b);
    }
    internal bool SharesAllPages(EcsPagedComponentSet other)
    {
        if (_pages.Count != other._pages.Count) return false;
        foreach (var page in _pages)
            if (!other._pages.TryGetValue(page.Key, out var value) || !ReferenceEquals(page.Value, value)) return false;
        return true;
    }
    internal bool SameValue(EcsPagedComponentSet other, int index)
    {
        bool left = ContainsKey(index), right = other.ContainsKey(index);
        if (left != right) return false;
        if (!left) return true;
        if (!IsNumeric || !other.IsNumeric) return this[index].Equals(other[index]);
        var a = _pages[index / PageSize].Columns!; var b = other._pages[index / PageSize].Columns!;
        int offset = index % PageSize;
        for (int field = 0; field < a.Length; field++) if (a[field][offset] != b[field][offset]) return false;
        return true;
    }
    internal bool Matches(int index, EcsComponent value)
    {
        if (!ContainsKey(index)) return false;
        if (!IsNumeric) return this[index].Equals(value);
        var fields = value.FieldSpan; var columns = _pages[index / PageSize].Columns!;
        int offset = index % PageSize;
        for (int field = 0; field < columns.Length; field++) if (columns[field][offset] != fields[field].Value.Raw) return false;
        return true;
    }
    internal bool MatchesNumericRow(int index, ReadOnlySpan<long> values)
    {
        if (!ContainsKey(index)) return false;
        var columns = _pages[index / PageSize].Columns!; int offset = index % PageSize;
        for (int field = 0; field < columns.Length; field++) if (columns[field][offset] != values[field]) return false;
        return true;
    }
    internal void CopyNumericRow(int index, Span<long> destination)
    {
        var columns = _pages[index / PageSize].Columns!; int offset = index % PageSize;
        for (int field = 0; field < columns.Length; field++) destination[field] = columns[field][offset];
    }
    internal void SetNumericRow(int index, ReadOnlySpan<long> values)
    {
        if (MatchesNumericRow(index, values)) return;
        var page = WritablePage(index / PageSize); int offset = index % PageSize;
        for (int field = 0; field < values.Length; field++) page.Columns![field][offset] = values[field];
        page.Present |= 1u << offset; page.Values[offset] = null;
    }
    internal bool TryGetValue(int index, out EcsComponent value)
    {
        if (!ContainsKey(index)) { value = null!; return false; }
        var page = _pages[index / PageSize]; int offset = index % PageSize;
        if (page.Values[offset] is { } cached) { value = cached; return true; }
        var fields = new EcsFieldValue[_schema.FieldSpan.Length];
        for (int field = 0; field < fields.Length; field++)
        {
            var schema = _schema.FieldSpan[field];
            fields[field] = new(schema.Id, new EcsValue(schema.Kind, page.Columns![field][offset]));
        }
        var created = new EcsComponent(_schema.Id, fields);
        value = Interlocked.CompareExchange(ref page.Values[offset], created, null) ?? created;
        return true;
    }
    internal EcsComponent this[int index]
    {
        get => TryGetValue(index, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Matches(index, value)) return;
            var page = WritablePage(index / PageSize); int offset = index % PageSize;
            if (IsNumeric)
                for (int field = 0; field < page.Columns!.Length; field++) page.Columns[field][offset] = value.FieldSpan[field].Value.Raw;
            page.Present |= 1u << offset; page.Values[offset] = value;
        }
    }
    internal bool Remove(int index)
    {
        int pageIndex = index / PageSize, offset = index % PageSize;
        if (!_pages.TryGetValue(pageIndex, out var prior) || (prior.Present & (1u << offset)) == 0) return false;
        if (BitOperations.PopCount(prior.Present) == 1) { _pages.Remove(pageIndex); return true; }
        var page = WritablePage(pageIndex); page.Values[offset] = null; page.Present &= ~(1u << offset);
        if (page.Columns is { } columns) foreach (var column in columns) column[offset] = 0;
        return true;
    }
    internal IEnumerable<int> Indices()
    {
        foreach (var entry in _pages)
        {
            uint present = entry.Value.Present;
            while (present != 0)
            {
                int offset = BitOperations.TrailingZeroCount(present); present &= present - 1;
                yield return entry.Key * PageSize + offset;
            }
        }
    }
    internal IEnumerable<int> PageIndices() => _pages.Keys.Order();
    internal uint Presence(int pageIndex) => _pages[pageIndex].Present;
    internal void CopyNumericColumn(int pageIndex, int field, Span<long> destination)
        => _pages[pageIndex].Columns![field].AsSpan().CopyTo(destination);
    internal void ValidateNumericValues(int index)
    {
        int offset = index % PageSize; var columns = _pages[index / PageSize].Columns!;
        for (int field = 0; field < columns.Length; field++)
        {
            var schema = _schema.FieldSpan[field]; long raw = columns[field][offset];
            if (schema.Kind == EcsValueKind.Boolean)
            { if (raw is not (0 or 1)) throw new EcsException("ECS_VALUE_BOOLEAN"); }
            else if (raw < schema.MinimumRaw || raw > schema.MaximumRaw) throw new EcsException("ECS_VALUE_RANGE");
        }
        if (NumericEncodedSize > EcsWorld.MaximumComponentBytes) throw new EcsException("ECS_COMPONENT_SIZE");
    }
    private Page WritablePage(int pageIndex)
    {
        if (!_pages.TryGetValue(pageIndex, out var page))
        {
            long[][]? columns = IsNumeric ? new long[_schema.FieldSpan.Length][] : null;
            if (columns is not null) for (int field = 0; field < columns.Length; field++) columns[field] = new long[PageSize];
            page = new(_writeOwner, new EcsComponent?[PageSize], columns, 0); _pages.Add(pageIndex, page);
        }
        else if (!ReferenceEquals(page.Owner, _writeOwner))
        {
            long[][]? columns = null;
            if (page.Columns is { } source)
            {
                columns = new long[source.Length][];
                for (int field = 0; field < source.Length; field++) columns[field] = (long[])source[field].Clone();
            }
            page = new(_writeOwner, (EcsComponent?[])page.Values.Clone(), columns, page.Present); _pages[pageIndex] = page;
        }
        return page;
    }
    public IEnumerator<KeyValuePair<int, EcsComponent>> GetEnumerator()
    {
        foreach (int index in Indices()) yield return new(index, this[index]);
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
