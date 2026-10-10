namespace Engine.Physics;

public readonly record struct RigidBodyPageStatistics(int PageCount, int ChangedPages, int SharedPages);

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Derived ownership statistics, excluded from simulation state and Save.</summary>
    public RigidBodyPageStatistics LastBodyPageStatistics => _bodyPages.Statistics;

    // Each retained page is its own small allocation, never a slice that keeps an
    // entire old solver slab alive. Dense is a private immutable read adapter for
    // legacy kernels. It is shared by Fork and detached before any solver write.
    private sealed class FrozenBodyPages
    {
        internal const int PageSize = 32;
        internal static readonly FrozenBodyPages Empty = new([], [], default);
        private readonly ContactBody[][] _pages;
        internal readonly ContactBody[] Dense;
        internal readonly RigidBodyPageStatistics Statistics;
        private FrozenBodyPages(ContactBody[] dense, ContactBody[][] pages, RigidBodyPageStatistics statistics)
        { Dense = dense; _pages = pages; Statistics = statistics; }
        internal ContactBody[] DetachDense() => (ContactBody[])Dense.Clone();
        internal FrozenBodyPages AllShared() => new(Dense, _pages, new(_pages.Length, 0, _pages.Length));

        internal static FrozenBodyPages Accept(ContactBody[] owned, FrozenBodyPages prior)
        {
            ArgumentNullException.ThrowIfNull(owned);
            if (ReferenceEquals(owned, prior.Dense)) return prior;
            int count = (owned.Length + PageSize - 1) / PageSize;
            var pages = new ContactBody[count][]; int shared = 0;
            for (int page = 0; page < count; page++)
            {
                int start = page * PageSize, length = Math.Min(PageSize, owned.Length - start);
                var current = owned.AsSpan(start, length);
                if (page < prior._pages.Length && current.SequenceEqual(prior._pages[page]))
                { pages[page] = prior._pages[page]; shared++; }
                else pages[page] = current.ToArray();
            }
            // Keep the old dense adapter for a completely unchanged state; the
            // detached scratch can then be reclaimed without another retained slab.
            var dense = shared == count && owned.Length == prior.Dense.Length ? prior.Dense : owned;
            return new(dense, pages, new(count, count - shared, shared));
        }
    }
}
