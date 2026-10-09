using System.Collections;

namespace Engine.Simulation;

/// <summary>Private sparse component pages. Components themselves are immutable;
/// a writable page belongs to exactly one set token until its next Copy.</summary>
internal sealed class EcsPagedComponentSet : IEnumerable<KeyValuePair<int, EcsComponent>>
{
    private const int PageSize = 32;
    private readonly Dictionary<int, Page> _pages;
    private object _writeOwner = new();

    private sealed class Page(object owner, EcsComponent?[] values, int count)
    {
        internal readonly object Owner = owner;
        internal readonly EcsComponent?[] Values = values;
        internal int Count = count;
    }

    internal EcsPagedComponentSet() => _pages = [];
    private EcsPagedComponentSet(Dictionary<int, Page> pages) => _pages = pages;

    internal EcsPagedComponentSet Copy()
    {
        // Rotating the source token is essential: merely giving the destination
        // a new token would leave the source free to mutate a shared old page.
        // The owner/coordinator copies before any worker starts; workers only
        // mutate their own resulting wrappers and never copy a common source.
        _writeOwner = new();
        return new(new Dictionary<int, Page>(_pages));
    }

    internal bool ContainsKey(int index) => TryGetValue(index, out _);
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
    internal bool TryGetValue(int index, out EcsComponent value)
    {
        if (_pages.TryGetValue(index / PageSize, out var page) && page.Values[index % PageSize] is { } found)
        { value = found; return true; }
        value = null!; return false;
    }

    internal EcsComponent this[int index]
    {
        get => TryGetValue(index, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (TryGetValue(index, out var current) && current.Equals(value)) return;
            int pageIndex = index / PageSize, offset = index % PageSize;
            var page = WritablePage(pageIndex);
            if (page.Values[offset] is null) page.Count++;
            page.Values[offset] = value;
        }
    }

    internal bool Remove(int index)
    {
        int pageIndex = index / PageSize, offset = index % PageSize;
        if (!_pages.TryGetValue(pageIndex, out var prior) || prior.Values[offset] is null) return false;
        // Dropping the sole value needs only this private page table, without
        // cloning or touching an array still observed by accepted owners.
        if (prior.Count == 1) { _pages.Remove(pageIndex); return true; }
        var page = WritablePage(pageIndex);
        page.Values[offset] = null; page.Count--; return true;
    }

    private Page WritablePage(int pageIndex)
    {
        if (!_pages.TryGetValue(pageIndex, out var page))
        {
            page = new(_writeOwner, new EcsComponent?[PageSize], 0); _pages.Add(pageIndex, page);
        }
        else if (!ReferenceEquals(page.Owner, _writeOwner))
        {
            page = new(_writeOwner, (EcsComponent?[])page.Values.Clone(), page.Count); _pages[pageIndex] = page;
        }
        return page;
    }

    public IEnumerator<KeyValuePair<int, EcsComponent>> GetEnumerator()
    {
        foreach (var entry in _pages)
            for (int offset = 0; offset < PageSize; offset++)
                if (entry.Value.Values[offset] is { } component)
                    yield return new(entry.Key * PageSize + offset, component);
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
