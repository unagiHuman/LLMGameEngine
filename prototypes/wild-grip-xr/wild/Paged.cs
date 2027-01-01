using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

/// <summary>One value for every grain, of which only the places that ever differed from the first value take memory. Most of the deer is never cooked and never wet.</summary>
public sealed class Paged<T> : IEnumerable<T> where T : struct, IEquatable<T>
{
    private const int Bits = 10, Many = 1 << Bits;
    // Untouched pages all are the same blank one, so reading needs no question.
    private readonly T[][] pages; private readonly T[] blank = new T[Many];
    public readonly int Length;
    public Paged(int length, T first = default) { Length = length; Array.Fill(blank, first); pages = new T[(length + Many - 1) >> Bits][]; Array.Fill(pages, blank); }
    public T this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(pages[i >> Bits]), i & Many - 1);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set { var page = pages[i >> Bits]; if (ReferenceEquals(page, blank)) { if (value.Equals(blank[0])) return; page = Open(i >> Bits); } Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(page), i & Many - 1) = value; }
    }
    // Several threads may touch the same page first.
    private T[] Open(int at) { var page = (T[])blank.Clone(); var was = Interlocked.CompareExchange(ref pages[at], page, blank); return ReferenceEquals(was, blank) ? page : was; }
    /// <summary>The last place of the stretch around it, when nothing there was ever written; else the place before it. For loops that look for what differs.</summary>
    public int Skip(int i) => ReferenceEquals(pages[i >> Bits], blank) ? i | Many - 1 : i - 1;
    /// <summary>Everything as it was at first.</summary>
    public void Clear() => Array.Fill(pages, blank);
    public IEnumerator<T> GetEnumerator() { for (int i = 0; i < Length; i++) yield return this[i]; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>As <see cref="Paged{T}"/>, in pages of 64: for what follows the outline of the meat. A deer fills a sixth of the box it stands in, and long pages take the air along.</summary>
public sealed class Thin<T> where T : struct, IEquatable<T>
{
    private const int Bits = 6, Many = 1 << Bits;
    private readonly T[][] pages; private readonly T[] blank = new T[Many];
    public readonly int Length;
    // A prepared cut owns the pages it edits. The source must stay at the
    // same topology revision until adoption or disposal.
    private bool[]? shared;
    internal Thin<T> Fork()
    {
        var result = new Thin<T>(Length, blank[0]) { shared = new bool[pages.Length] };
        for (int i = 0; i < pages.Length; i++) if (pages[i] != blank)
        {
            result.pages[i] = pages[i]; result.shared[i] = true;
        }
        return result;
    }
    public Thin(int length, T first = default) { Length = length; Array.Fill(blank, first); pages = new T[(length + Many - 1) >> Bits][]; Array.Fill(pages, blank); }
    public T this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(pages[i >> Bits]), i & Many - 1);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set
        {
            int n = i >> Bits;
            var page = pages[n];
            if (ReferenceEquals(page, blank)) { if (value.Equals(blank[0])) return; page = Open(n); }
            else if (shared != null && shared[n]) { pages[n] = page = (T[])page.Clone(); shared[n] = false; }
            Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(page), i & Many - 1) = value;
        }
    }
    // Several threads may touch the same page first.
    private T[] Open(int at) { var page = (T[])blank.Clone(); var was = Interlocked.CompareExchange(ref pages[at], page, blank); return ReferenceEquals(was, blank) ? page : was; }
    /// <summary>Whether nothing was ever written around this place. Then <see cref="Last"/> is as far as that holds.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)] public bool Blank(int i) => ReferenceEquals(pages[i >> Bits], blank);
    public static int Last(int i) => i | Many - 1;
    /// <summary>Everything as it was at first. The pages stay, for the next use fills the same ones.</summary>
    public void Clear() { foreach (var page in pages) if (!ReferenceEquals(page, blank)) Array.Fill(page, blank[0]); }
}
