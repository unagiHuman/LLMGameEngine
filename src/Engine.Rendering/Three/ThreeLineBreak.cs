using System.Globalization;
using System.Text;

namespace Engine.Three;

/// <summary>Where a line of text can break: the table of linebreak.js (Engine.Js.Game), read from Chrome's layout of every pair of characters.</summary>
internal static class ThreeLineBreak
{
    private static readonly string[] Classes =
    [
        "21 7d",
        "22",
        "23 26 2a 3d-3e 7e",
        "24",
        "25",
        "27",
        "28 5b 7b",
        "29 2c 2e 3a-3b 5d",
        "2b 5c",
        "2d",
        "2f",
        "30-39",
        "3c",
        "3f",
        "40-5a 5e-7a",
        "7c",
        "a0 2011",
        "a1 bf 201a 201e 2045",
        "a2 b0 2030-2037 2057 2103 ff05 ffe0",
        "a3-a5 b1 20ac 2116 ff04 ffe1 ffe5-ffe6",
        "ffe8-ffee",
        "ab bb 2018-2019 201b-201d 201f 2039-203a",
        "ad",
        "b4",
        "200b",
        "2010 2012-2013",
        "2014",
        "2024-2026 203c-203d 2047-2049 3005 301c 303b-303c 309b-309e 30a0 30fb 30fd-30fe ff1a-ff1b ff65 ff9e-ff9f",
        "2027 2056 2058-205b 205d-205e",
        "2044",
        "2046 3001-3002 3009 300b 300d 300f 3011 3015 3017 3019 301b 301e-301f ff01 ff09 ff0c ff0e ff1f ff3d ff5d ff60-ff61 ff63-ff64",
        "2060",
        "2600-2603 2614-2615 2618 261a-261f 2639-263b 2668 2764",
        "3008 300a 300c 300e 3010 3014 3016 3018 301a 301d ff08 ff3b ff5b ff5f ff62",
        "302e-302f 3035",
        "1f1ef",
        "fffc",
    ];
    private static readonly string[] Rows =
    [
        "0000001000001000011110010010000011011",
        "0000001000001000000000000000000000000",
        "0000001000001000000000010010000011011",
        "0000000000000000011100010010000001011",
        "0000001000001000011100010010000011011",
        "0000000000000000000000000000000000000",
        "0000000000000000000000000000000000000",
        "0000001000001000011100010010000011011",
        "0000001000001000011100010010000001011",
        "0110111011001011111100010010000011011",
        "0000000000000000011110010010000011011",
        "0000000000000000000000010010000011011",
        "0000000000000000000000010010000011011",
        "0011101011011011011110010010000011011",
        "0000000000000000000000010010000011011",
        "0000001000001000111110010010000011011",
        "0000000000000000000000000000000000000",
        "0000000000000000000000000000000000000",
        "0001101010000000011100010010000011011",
        "0001101010000000011100010010000001011",
        "0000000000000000000000010010000011011",
        "0000000000000000000000000000000000000",
        "0011101010011010111110010010000011011",
        "0000000000000000000000000000000000001",
        "1111111111111111111111010111111011111",
        "0001101010010000111100010010000011011",
        "0011101010011010011110010000000011011",
        "0011101010011010011110010010000011011",
        "0011101010011010111110010010000011011",
        "0001101010000000011100010010000011011",
        "0011101010011010011110010010000011011",
        "0000000000000000000000000000000000000",
        "0011001010011010010110010010000011011",
        "0000000000000000000000000000000000000",
        "0000000000000000000000010010000011011",
        "0011101010011010011110010010000011001",
        "0011101011011011011110110111100011011",
    ];
    private const int Ideograph = 32, Letter = 20, Latin = 14, Digit = 11;
    internal const int Object = 0xfffc;
    private static readonly (int First, int Last)[] Ideographs = [(0x2e80, 0xa4cf), (0xac00, 0xd7af), (0xf900, 0xfaff), (0xfe30, 0xfe4f), (0xff00, 0xffef), (0x1f000, 0x1faff), (0x20000, 0x3ffff)];
    private static readonly Dictionary<int, int> Table = Read();
    private static Dictionary<int, int> Read()
    {
        var table = new Dictionary<int, int>();
        for (int k = 0; k < Classes.Length; k++)
            foreach (var r in Classes[k].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var ends = r.Split('-');
                int first = int.Parse(ends[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), last = int.Parse(ends[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                for (int c = first; c <= last; c++) table[c] = k;
            }
        return table;
    }

    // -1: belongs to the character before it.
    private static int ClassOf(int c)
    {
        if (Table.TryGetValue(c, out int k)) return k;
        if (c == 0x200d || c is >= 0x1f3fb and <= 0x1f3ff || c >= 0x300 && Rune.IsValid(c)
            && Rune.GetUnicodeCategory(new(c)) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) return -1;
        foreach (var (first, last) in Ideographs) if (c >= first && c <= last) return Ideograph;
        return Letter;
    }

    private static bool Word(int k) => k is Letter or Latin or Digit;
    /// <summary>how: the word-break of the text. before: the character a mark at a belongs to; earlier: what is before a.</summary>
    internal static bool Breaks(int a, int b, string? how, int before, int earlier)
    {
        if (a == 0x200d) return false;
        if (a == '-' && b is >= '0' and <= '9') return earlier is >= 0 and < 128 && char.IsAsciiLetterOrDigit((char)earlier); // 10-20
        int p = ClassOf(a), q = ClassOf(b);
        if (q < 0) return false;
        if (p < 0) p = Math.Max(0, ClassOf(before));
        if (how == "break-all") { if (Word(p)) p = Ideograph; if (Word(q)) q = Ideograph; }
        else if (how == "keep-all" && (p == Ideograph || Word(p)) && (q == Ideograph || Word(q))) return false;
        return Rows[p][q] == '1';
    }

    private static int At(string t, int k) => char.IsHighSurrogate(t[k]) && k + 1 < t.Length && char.IsLowSurrogate(t[k + 1]) ? char.ConvertToUtf32(t[k], t[k + 1]) : t[k];
    internal static int First(string t) => At(t, 0);
    internal static int Last(string t) => t.Length > 1 && char.IsLowSurrogate(t[^1]) ? At(t, t.Length - 2) : t[^1];

    /// <summary>The parts of t between which a line can break: runs of spaces, and text without a place to break.</summary>
    internal static List<string> Pieces(string t, string? how)
    {
        var parts = new List<string>();
        int from = 0, last = -1, before = -1, earlier = -1;
        bool space = false;
        for (int k = 0; k < t.Length;)
        {
            int c = At(t, k);
            bool blank = c == ' ';
            if (k > 0 && (blank != space || !blank && Breaks(last, c, how, before, earlier))) { parts.Add(t[from..k]); from = k; }
            space = blank; earlier = last; last = c;
            if (ClassOf(c) >= 0) before = c;
            k += c > 0xffff ? 2 : 1;
        }
        if (from < t.Length) parts.Add(t[from..]);
        return parts;
    }
}
