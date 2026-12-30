using System.Security.Cryptography;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>The fonts a page brings itself (CSS @font-face, FontFace), read from memory with DirectWrite: TTF, OTF, WOFF and WOFF2.
/// The visible HTML and Canvas 2D share them. A font stays for the life of the process; the same bytes are one font.</summary>
internal static unsafe partial class WebFonts
{
    /// <summary>One look of a font: its weight and optical size axes, and a simulated bold and slant. <see cref="Collection"/> holds only the font,
    /// as <see cref="Family"/>, without the simulations: they change no width (as in Chrome) and are only in <see cref="Face"/>, which draws.</summary>
    internal sealed class Look
    {
        internal nint Face, Plain, Collection; internal string Family = ""; internal bool Simulated => Face != Plain;
        internal int Size, Em, Ascent, Descent, Gap, XHeight;
        private readonly Dictionary<int, bool> has = [];
        internal bool Has(int character)
        {
            if (has.TryGetValue(character, out bool found)) return found;
            uint c = (uint)character; ushort glyph = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint, ushort*, int>)Table(Face)[11])(Face, &c, 1, &glyph));
            return has[character] = glyph != 0;
        }
    }
    /// <summary>A font of a list, for the characters of its unicode-range (pairs of first and last; none: every character).</summary>
    internal sealed record Entry(int Font, int Weight, int Simulations, int[] Ranges)
    {
        internal Look At(double pixels) => Open(Font, Weight, Simulations, pixels);
        internal bool Covers(int character)
        {
            if (Ranges.Length == 0) return true;
            for (int i = 0; i + 1 < Ranges.Length; i += 2) if (character >= Ranges[i] && character <= Ranges[i + 1]) return true;
            return false;
        }
    }

    private static readonly object gate = new();
    private static readonly Dictionary<string, int> known = new(StringComparer.Ordinal);
    private static readonly List<nint> files = [];
    private static readonly HashSet<int> sized = []; // with an optical size axis
    private static readonly Dictionary<(int, int, int, int), Look> looks = [];
    private static readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);
    private static readonly List<Entry[]> lists = [[]];
    private static nint factory, loader;
    private const uint WeightAxis = 'w' | 'g' << 8 | 'h' << 16 | (uint)'t' << 24, SizeAxis = 'o' | 'p' << 8 | 's' << 16 | (uint)'z' << 24;

    /// <summary>The number of a font file, with an 's' after it when the font follows the text's size, or why it cannot be used.</summary>
    internal static string Add(byte[] data)
    {
        if (!OperatingSystem.IsWindows()) return "UNSUPPORTED: a page's own fonts are read on Windows only";
        lock (gate)
        {
            string hash = Convert.ToHexString(SHA256.HashData(data));
            if (known.TryGetValue(hash, out int id)) return Name(id);
            nint file = 0;
            try
            {
                Start();
                byte[] font = Unpacked(data);
                fixed (byte* p = font) Check(((delegate* unmanaged[Stdcall]<nint, nint, byte*, uint, nint, nint*, int>)Table(loader)[4])(loader, factory, p, (uint)font.Length, 0, &file));
                files.Add(file); id = files.Count - 1;
                sized.Add(id); if (Open(id, 400, 0, 16).Size == 0) sized.Remove(id); // a file that is no font is refused here
                known[hash] = id;
                return Name(id);
            }
            catch (InvalidOperationException e) { if (file != 0) { files.RemoveAt(files.Count - 1); Close(file); } return "INVALID: " + e.Message; }
        }
    }

    private static string Name(int id) => id.ToString(CultureInfo.InvariantCulture) + (sized.Contains(id) ? "s" : "");

    /// <summary>simulations: 1 bold, 2 slanted.</summary>
    internal static Look Open(int id, int weight, int simulations, double pixels)
    {
        lock (gate)
        {
            int size = sized.Contains(id) ? (int)Math.Round(Math.Clamp(pixels, 1, 1000)) : 0;
            if (looks.TryGetValue((id, weight, simulations, size), out var look)) return look;
            nint resource = 0, reference = 0, builder = 0, set = 0, collection = 0, face = 0, plain = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, nint*, int>)Table(factory)[49])(factory, files[id], 0, &resource));
                AxisValue* axis = stackalloc AxisValue[2]; uint axes = 0, count = ((delegate* unmanaged[Stdcall]<nint, uint>)Table(resource)[5])(resource); bool optical = false;
                if (count > 0)
                {
                    var ranges = new AxisRange[count];
                    fixed (AxisRange* r = ranges) Check(((delegate* unmanaged[Stdcall]<nint, AxisRange*, uint, int>)Table(resource)[7])(resource, r, count));
                    foreach (var r in ranges)
                        if (r.Tag is WeightAxis or SizeAxis && r.Maximum > r.Minimum && axes < 2)
                        { axis[axes++] = new() { Tag = r.Tag, Value = Math.Clamp(r.Tag == WeightAxis ? weight : size, r.Minimum, r.Maximum) }; optical |= r.Tag == SizeAxis; }
                }
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int, AxisValue*, uint, nint*, int>)Table(factory)[48])(factory, files[id], 0, 0, axis, axes, &reference));
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(reference)[3])(reference, &plain));
                if (simulations == 0) face = plain;
                else Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Table(reference)[4])(reference, simulations, &face)); // CreateFontFaceWithSimulations
                string family = string.Create(CultureInfo.InvariantCulture, $"page-font-{id}-{weight}-{size}");
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(factory)[36])(factory, &builder));
                fixed (char* name = family) fixed (char* four = "400") fixed (char* five = "5") fixed (char* zero = "0") fixed (char* regular = "Regular") fixed (char* none = "en-us")
                {
                    // Under a name of its own as an upright regular font, whatever the file says: the look is already chosen.
                    Property* p = stackalloc Property[7];
                    p[0] = new() { Id = 1, Value = name, Locale = none }; p[1] = new() { Id = 2, Value = name, Locale = none }; p[2] = new() { Id = 5, Value = name, Locale = none };
                    p[3] = new() { Id = 3, Value = regular, Locale = none }; p[4] = new() { Id = 10, Value = four, Locale = none };
                    p[5] = new() { Id = 11, Value = five, Locale = none }; p[6] = new() { Id = 12, Value = zero, Locale = none };
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, Property*, uint, int>)Table(builder)[3])(builder, reference, p, 7));
                    Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(builder)[6])(builder, &set));
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Table(factory)[37])(factory, set, &collection));
                    uint index; int exists;
                    Check(((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Table(collection)[5])(collection, name, &index, &exists));
                    if (exists == 0) throw new InvalidOperationException("DirectWrite does not list the font");
                }
                Metrics m;
                ((delegate* unmanaged[Stdcall]<nint, Metrics*, void>)Table(face)[8])(face, &m);
                look = new() { Face = face, Plain = plain, Size = optical ? size : 0, Collection = collection, Family = family, Em = m.UnitsPerEm, Ascent = m.Ascent, Descent = m.Descent, Gap = m.LineGap, XHeight = m.XHeight };
                face = plain = collection = 0;
                return looks[(id, weight, simulations, size)] = look;
            }
            finally { if (face != plain) Close(face); Close(collection); Close(set); Close(builder); Close(plain); Close(reference); Close(resource); }
        }
    }

    /// <summary>The number of a list of fonts, first choice first: "id/weight/simulations/first-last,first-last;..." (the ranges in decimal).</summary>
    internal static int List(string text)
    {
        lock (gate)
        {
            if (numbers.TryGetValue(text, out int n)) return n;
            var entries = text.Split(';').Select(e =>
            {
                var part = e.Split('/'); int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);
                return new Entry(Int(part[0]), Int(part[1]), Int(part[2]), part[3].Length == 0 ? [] : [.. part[3].Split(',', '-').Select(Int)]);
            }).ToArray();
            lists.Add(entries); return numbers[text] = lists.Count - 1;
        }
    }
    internal static Entry[] Of(int list) { lock (gate) return lists[list]; }

    /// <summary>"id/weight/simulations/pixels" as Canvas 2D names a look, after a U+0001. plain: the face for the widths.</summary>
    internal static nint CanvasFace(string name, bool plain = false)
    {
        var part = name[1..].Split('/'); int Int(int i) => int.Parse(part[i], CultureInfo.InvariantCulture);
        var look = Open(Int(0), Int(1), Int(2), double.Parse(part[3], CultureInfo.InvariantCulture)); return plain ? look.Plain : look.Face;
    }

    private static void Start()
    {
        if (factory != 0) return;
        Guid iid = new("f3744d80-21f7-42eb-b35d-995bc72fc223"); // IDWriteFactory6 (Windows 10 1809 and later)
        nint f, l;
        if (CreateFactory(0, &iid, &f) < 0) throw new InvalidOperationException("Windows 10 version 1809 or later is needed for a page's own fonts");
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(f)[44])(f, &l));
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Table(f)[13])(f, l));
        factory = f; loader = l;
    }

    // The TrueType or OpenType data inside a WOFF or WOFF2 file.
    private static byte[] Unpacked(byte[] data)
    {
        fixed (byte* p = data)
        {
            int kind = ((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Table(factory)[46])(factory, p, (uint)data.Length);
            if (kind == 0) return data;
            nint stream = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, int, byte*, uint, nint*, int>)Table(factory)[47])(factory, kind, p, (uint)data.Length, &stream));
                ulong size; Check(((delegate* unmanaged[Stdcall]<nint, ulong*, int>)Table(stream)[5])(stream, &size));
                void* start; nint context;
                Check(((delegate* unmanaged[Stdcall]<nint, void**, ulong, ulong, nint*, int>)Table(stream)[3])(stream, &start, 0, size, &context));
                byte[] font = new ReadOnlySpan<byte>(start, checked((int)size)).ToArray();
                ((delegate* unmanaged[Stdcall]<nint, nint, void>)Table(stream)[4])(stream, context);
                return font;
            }
            finally { Close(stream); }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct AxisValue { internal uint Tag; internal float Value; }
    [StructLayout(LayoutKind.Sequential)] private struct AxisRange { internal uint Tag; internal float Minimum, Maximum; }
    [StructLayout(LayoutKind.Sequential)] private struct Property { internal int Id; internal char* Value, Locale; }
    [StructLayout(LayoutKind.Sequential)] private struct Metrics { internal ushort UnitsPerEm, Ascent, Descent; internal short LineGap; internal ushort CapHeight, XHeight; internal short UnderlinePosition; internal ushort UnderlineThickness; internal short StrikethroughPosition; internal ushort StrikethroughThickness; }
    private static nint* Table(nint value) => *(nint**)value;
    private static void Check(int hr) { if (hr < 0) throw new InvalidOperationException("DirectWrite 0x" + unchecked((uint)hr).ToString("x8", CultureInfo.InvariantCulture)); }
    private static void Close(nint value) { if (value != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Table(value)[2])(value); }
    [LibraryImport("dwrite.dll", EntryPoint = "DWriteCreateFactory")] private static partial int CreateFactory(uint type, Guid* iid, nint* factory);
}
