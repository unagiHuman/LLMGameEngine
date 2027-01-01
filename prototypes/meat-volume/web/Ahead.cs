using System.Runtime.InteropServices;
using Engine.Gameplay;

namespace MeatVolumePrototype;

/// <summary>
/// The start of a game in a page. What takes longest hangs on nothing but the settings of the stage: the lattice of the deer, the ways of its hide, the pattern of its meat, and the sounds.
/// A few helpers, each this same program in a worker of its own, make a share of it at the same time. The game takes over what they made, bit for bit what it would make itself; what is missing it makes itself.
/// </summary>
internal static unsafe class MeatAhead
{
    private enum What { Lattice, Hide, Sound, Pattern }
    [DllImport("__Internal", EntryPoint = "web_ahead_share")] private static extern int Share();
    [DllImport("__Internal", EntryPoint = "web_ahead_give")] private static extern void Give(int what, int number, void* from, int bytes);
    /// <summary>How many bytes there are, or -1. With a place to put them they are handed over, and the page forgets them.</summary>
    [DllImport("__Internal", EntryPoint = "web_ahead_take")] private static extern int Take(int what, int number, void* into);

    private static readonly int share = Share();
    /// <summary>This is a helper: it makes its share, and there is no game.</summary>
    internal static bool Helper => share != 0;
    private static void Give<T>(What what, int number, List<T> some) where T : unmanaged { fixed (T* p = CollectionsMarshal.AsSpan(some)) Give((int)what, number, p, some.Count * sizeof(T)); }
    private static bool Has(What what, int number) => !Helper && Take((int)what, number, null) >= 0;
    private static T[]? Taken<T>(What what, int number) where T : unmanaged
    {
        if (Helper) return null; int bytes = Take((int)what, number, null); if (bytes < 0) return null;
        var all = GC.AllocateUninitializedArray<T>(bytes / sizeof(T)); fixed (T* p = all) Take((int)what, number, p); return all;
    }

    internal static void Help(double grain)
    {
        int mine = (share & 255) - 1, of = share >> 8;
        var deer = MeatFlank.Lattice(grain);
        for (int n = mine; n < deer.Slabs; n += of)
        {
            var (runs, faces, pages) = deer.Slab(n, MeatFlank.Outer, MeatFlank.Kind, MeatFlank.Within, MeatFlank.Both);
            Give(What.Lattice, n * 2, runs); Give(What.Lattice, n * 2 + 1, faces); Give(What.Pattern, n, MeatTissue.Made(deer, pages));
        }
        var hide = new MeatSkin.Round(MeatSkin.LegSpacing, true); var column = new List<float>();
        for (int i = mine; i < hide.Nx; i += of)
        {
            hide.Column(i); var (low, high, first, last) = hide.Ends[i]; column.Clear(); column.AddRange([low, high, first, last]);
            for (int k = 0; k < hide.Nz; k++) column.Add(hide.Angle[i, k]);
            Give(What.Hide, i, column);
        }
        for (int n = mine; n < MeatSound.Parts.Length; n += of) MeatSound.Parts[n]();
    }

    [DllImport("__Internal", EntryPoint = "web_options")] private static extern int Options();
    private static readonly bool checking = (Options() & 32) != 0; private static int compared, wrong;
    /// <summary>For ?ahead=check: makes everything once more without the helpers and compares. Then the game starts as if there were none.</summary>
    internal static void Check(double grain)
    {
        if (!checking || Helper) return;
        void Same(string what, bool same) { Console.WriteLine($"{(same ? "ok  " : "FAIL")} ahead: {what}"); }
        bool there = Slabs(MeatFlank.Lattice(grain).Slabs); string from = MeatFlank.Make(grain).Item1.Fingerprint(); var own = MeatFlank.Make(grain).Item1; string alone = own.Fingerprint(); Same($"the deer {from}, alone {alone}", there && from == alone);
        int pages = 0, off = 0; for (int n = 0; Taken<byte>(What.Pattern, n) is { } all; n++) { int size = 4 + MeatTissue.Many * sizeof(MeatTissue.Small); for (int at = 0; at < all.Length; at += size, pages++) if (!MeatTissue.Made(own, [BitConverter.ToInt32(all, at)]).SequenceEqual(all[at..(at + size)])) off++; }
        Same($"{pages} pages of the pattern, {off} differ", pages > 0 && off == 0);
        MeatSkin.Round one = new(MeatSkin.LegSpacing, true), two = new(MeatSkin.LegSpacing, true); int lack = 0; for (int i = 0; i < one.Nx; i++) { if (!Has(What.Hide, i)) lack++; one.Column(i); two.Column(i); }
        Same($"{one.Nx} ways of the hide, {lack} lack", lack == 0 && one.Ends.SequenceEqual(two.Ends) && one.Angle.Cast<float>().SequenceEqual(two.Angle.Cast<float>()));
        foreach (var part in MeatSound.Parts) part(); Same($"{compared} sounds, {wrong} differ", compared > 0 && wrong == 0);
    }

    internal static (Run[] Runs, Face[] Faces)? Slab(int n) => Taken<Run>(What.Lattice, n * 2) is { } runs && Taken<Face>(What.Lattice, n * 2 + 1) is { } faces ? (runs, faces) : null;
    internal static bool Slabs(int count) { for (int n = 0; n < count * 2; n++) if (!Has(What.Lattice, n)) return false; return true; }
    /// <summary>Meat of one kind, from a grain along x.</summary>
    internal readonly record struct Run(int From, int Count, int Kind);
    /// <summary>Where the surface crosses the link of a grain along one axis (link = grain * 3 + axis).</summary>
    internal readonly record struct Face(int Link, float At, float X, float Y, float Z);

    internal static bool Column(MeatSkin.Round hide, int i)
    {
        if (Taken<float>(What.Hide, i) is not { } all || all.Length != 4 + hide.Nz) return false;
        hide.Ends[i] = (all[0], all[1], all[2], all[3]); for (int k = 0; k < hide.Nz; k++) hide.Angle[i, k] = all[4 + k]; return true;
    }

    /// <summary>The pages of the pattern that lie at the surface.</summary>
    internal static void Pages(MeatTissue.Small[]?[] pages)
    {
        for (int n = 0; Taken<byte>(What.Pattern, n) is { } all; n++)
        {
            int size = 4 + MeatTissue.Many * sizeof(MeatTissue.Small);
            for (int at = 0; at < all.Length; at += size) MemoryMarshal.Cast<byte, MeatTissue.Small>(all.AsSpan(at + 4, size - 4)).CopyTo(pages[BitConverter.ToInt32(all, at)] = new MeatTissue.Small[MeatTissue.Many]);
        }
    }

    internal static AudioClip[][] Sounds(int number, Func<AudioClip[][]> make)
    {
        if (Taken<int>(What.Sound, number) is { } all)
        {
            int at = 1; var sounds = new AudioClip[all[0]][];
            for (int a = 0; a < sounds.Length; a++) { sounds[a] = new AudioClip[all[at++]]; for (int b = 0; b < sounds[a].Length; b++) { int rate = all[at], sides = all[at + 1], many = all[at + 2]; var clip = new AudioClip(rate, sides, all.AsSpan(at + 3, many)); sounds[a][b] = number < 50 ? MeatSound.Remember(clip) : clip; /* the music is counted apart */ at += 3 + many; } }
            if (checking) { var own = make(); for (int a = 0; a < own.Length; a++) for (int b = 0; b < own[a].Length; b++) { compared++; if (own[a][b].ContentSha256 != sounds[a][b].ContentSha256) wrong++; } }
            return sounds;
        }
        var made = make(); if (!Helper) return made;
        var flat = new List<int> { made.Length }; foreach (var some in made) { flat.Add(some.Length); foreach (var clip in some) { var pcm = clip.CopyPcmQ31(); flat.AddRange([clip.SampleRate, clip.Channels, pcm.Length]); flat.AddRange(pcm); } }
        Give(What.Sound, number, flat); return made;
    }
}

public sealed partial class MeatVolume
{
    private const int SlabThick = 5;
    internal int Slabs => (Nz + SlabThick - 1) / SlabThick;
    /// <summary>Only the measures of a lattice, for a helper: nothing is in it.</summary>
    internal MeatVolume(P3 size, double grain, P3 middle)
    {
        H = grain; (Nx, Ny, Nz, Origin) = Measures(size, grain, middle);
        Inside = []; link = new(0); Piece = new(0); DirtyBlocks = []; Distance = _ => 0; Kind = []; // the pattern follows the deer only where there are kinds
    }

    /// <summary>A few layers of the lattice: the meat in them, its surface, and the pages of the pattern which that surface asks for.</summary>
    internal (List<MeatAhead.Run>, List<MeatAhead.Face>, SortedSet<int>) Slab(int slab, Func<P3, double> distance, Func<P3, byte> kind, Func<P3, bool> within, bool mirrored)
    {
        var runs = new List<MeatAhead.Run>(); var faces = new List<MeatAhead.Face>(); var pages = new SortedSet<int>(); int layer = Nx * Ny;
        int from = slab * SlabThick, to = Math.Min(Nz, from + SlabThick); var here = Layer(from);
        for (int z = from; z < to; z++)
        {
            var next = z + 1 < Nz ? Layer(z + 1) : null;
            for (int y = mirrored ? Ny / 2 : 0; y < Ny; y++) for (int x = 0; x < Nx;)
            {
                if (!here[y * Nx + x]) { x++; continue; }
                int first = x; byte what = kind(Position(x, y, z)); while (++x < Nx && here[y * Nx + x] && kind(Position(x, y, z)) == what) { }
                runs.Add(new(Index(first, y, z), x - first, what));
            }
            for (int y = 0; y < Ny; y++) for (int x = 0; x < Nx; x++) for (int axis = 0; axis < 3; axis++)
            {
                int i = y * Nx + x; if (!HasNeighbour(x, y, z, axis) || here[i] == (axis == 2 ? next![i] : here[i + Step(axis)])) continue;
                var (at, _, g) = Border(distance, Position(x, y, z), axis, here[i]); int grain = z * layer + i;
                faces.Add(new(grain * 3 + axis, (float)at, (float)g.X, (float)g.Y, (float)g.Z));
                for (int c = z == from ? 0 : -1; c <= (z + 1 == to ? 0 : 1); c++) for (int b = -1; b < 2; b++) { pages.Add(MeatTissue.PageOf(grain + c * layer + b * Nx - 1)); pages.Add(MeatTissue.PageOf(grain + c * layer + b * Nx + 2)); }
            }
            here = next!;
        }
        pages.RemoveWhere(n => n < 0 || n >= MeatTissue.PageOf(Places - 1)); return (runs, faces, pages);

        bool[] Layer(int z)
        {
            var all = new bool[layer];
            for (int y = mirrored ? Ny / 2 : 0; y < Ny; y++) for (int x = 0; x < Nx; x++) all[y * Nx + x] = x != 0 && y != 0 && z != 0 && x != Nx - 1 && y != Ny - 1 && z != Nz - 1 && within(Position(x, y, z));
            if (mirrored) for (int y = 0; y < Ny / 2; y++) Array.Copy(all, (Ny - 1 - y) * Nx, all, y * Nx, Nx);
            return all;
        }
    }

    /// <summary>Takes over what the helpers made.</summary>
    private void Fill(bool mirrored)
    {
        for (int n = 0; n < Slabs; n++)
        {
            var (runs, faces) = MeatAhead.Slab(n)!.Value;
            foreach (var r in runs)
            {
                Put(r.From); int y = r.From / Nx % Ny, other = Ny - 1 - y; if (mirrored && other < Ny / 2) Put(r.From + (other - y) * Nx);
                void Put(int at) { Inside.AsSpan(at, r.Count).Fill(true); Kind!.AsSpan(at, r.Count).Fill((byte)r.Kind); GrainCount += r.Count; }
            }
            foreach (var f in faces) { int slot = NewSlot(f.Link / 3, f.Link % 3); crossings[slot] = crossings[slot + 1] = new() { T = f.At, Nx = f.X, Ny = f.Y, Nz = f.Z }; }
        }
    }
}

public sealed partial class MeatTissue
{
    internal static int PageOf(int grain) => grain >> Bits;
    /// <summary>Some pages of the pattern, each with its number before it.</summary>
    internal static List<byte> Made(MeatVolume v, IEnumerable<int> pages) { var all = new List<byte>(); foreach (int n in pages) { all.AddRange(BitConverter.GetBytes(n)); all.AddRange(MemoryMarshal.AsBytes(Page(v, n).AsSpan())); } return all; }
}
