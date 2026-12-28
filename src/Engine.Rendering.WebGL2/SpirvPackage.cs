using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.WebGL2;

/// <summary>The SPIR-V of every shader a game linked, in one file for systems without shaderc (iOS). Written on the developer's
/// machine (<see cref="WebGl2Backend.WriteShaderPackage"/>), read in the app (<see cref="WebGl2BackendOptions.ShaderPackage"/>).
/// Keys are the SHA-256 of the translated GLSL and its stage, so a shader is found only when its text is the same. The one exception: three.js
/// (WebGPURenderer) names a buffer after a running number, NodeBuffer_2101, which is another one whenever things were made in another
/// order (a file arrived later). The package counts them 0, 1, ... in the order of the text, and the page gets its own names back.</summary>
internal sealed partial class SpirvPackage
{
    // magic(8) rules sha256(32) count(4), then per shader key(32) words(4) payload; sha256 of all before it(32).
    private static readonly byte[] Magic = "WGL2PKG2"u8.ToArray();
    private readonly Dictionary<string, (int At, int Words)> index = new(StringComparer.Ordinal);
    // Read again for each shader: the whole package need not stay in memory. Open only while reading: .NET locks every file it holds open,
    // and iOS ends an app that is put to sleep with a file lock (0xDEAD10CC).
    private readonly (long Length, DateTime Written) state;
    public int Count => index.Count;
    public string Path { get; }

    /// <summary>Contraction (unfused arithmetic) is part of the rules: a package made with the other setting is refused.</summary>
    private static byte[] Rules(bool unfused) => SHA256.HashData(Encoding.UTF8.GetBytes(SpirvDiskCache.RulesVersion + (unfused ? "" : ", but arithmetic may be fused")));
    /// <summary>What a shader is called in every package.</summary>
    public static string Key(string text)
    {
        if (Numbers(text) is { } n) text = Numbered().Replace(text, m => m.Groups[1].Value + n[m.Groups[2].Value]);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(NodeBuffer_|buffer)([0-9]+)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Numbered();
    // three.js's number -> the package's: the stage's letter and a count, so that the first buffers of two stages are never taken for one. Null: the text has none.
    private static Dictionary<string, string> Numbers(string text)
    {
        if (!text.Contains("NodeBuffer_", StringComparison.Ordinal)) return null;
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match m in Numbered().Matches(text)) to.TryAdd(m.Groups[2].Value, text[0] + to.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return to;
    }
    /// <summary>Both stages use one numbered buffer. The package's names do not say so: such a program is not named, and its pipelines are not in the list.</summary>
    public static bool SharesNumbered(string vertex, string fragment) =>
        Numbers("v:" + vertex) is { } v && Numbers("f:" + fragment) is { } f && v.Keys.Any(f.ContainsKey);
    // The names of SPIR-V's OpName and OpMemberName with other numbers.
    private static uint[] Renamed(uint[] words, Dictionary<string, string> to)
    {
        if (to == null) return words;
        var all = new List<uint>(words.Length + 16); all.AddRange(words.AsSpan(0, 5));
        for (int i = 5, n; i < words.Length; i += n)
        {
            n = (int)(words[i] >> 16); uint op = words[i] & 0xFFFF; int head = op == 5 ? 2 : op == 6 ? 3 : 0;
            if (n == 0) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_SPIRV: an instruction without a length");
            if (head != 0)
            {
                string name = Encoding.UTF8.GetString(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan(i + head, n - head))).TrimEnd('\0');
                foreach (string prefix in (string[])["NodeBuffer_", "buffer"])
                    if (name.StartsWith(prefix, StringComparison.Ordinal) && to.TryGetValue(name[prefix.Length..], out string number))
                    {
                        byte[] text = Encoding.UTF8.GetBytes(prefix + number); var packed = new uint[text.Length / 4 + 1]; Buffer.BlockCopy(text, 0, packed, 0, text.Length);
                        all.Add((uint)(head + packed.Length) << 16 | op); all.AddRange(words.AsSpan(i + 1, head - 1)); all.AddRange(packed); head = -1; break;
                    }
                if (head == -1) continue;
            }
            all.AddRange(words.AsSpan(i, n));
        }
        return [.. all];
    }

    public SpirvPackage(string path, bool unfused)
    {
        Path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(Path)) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_MISSING: " + Path);
        byte[] b; using (var file = Open()) { state = State(file); b = new byte[checked((int)state.Length)]; Read(file, b, 0); }
        InvalidOperationException Bad(string why) => new("WEBGL2_SHADER_PACKAGE_REFUSED: " + Path + ": " + why);
        if (b.Length < 76 || !b.AsSpan(0, 8).SequenceEqual(Magic)) throw Bad("not a shader package");
        if (!SHA256.HashData(b.AsSpan(0, b.Length - 32)).AsSpan().SequenceEqual(b.AsSpan(b.Length - 32))) throw Bad("damaged (checksum)");
        if (!b.AsSpan(8, 32).SequenceEqual(Rules(unfused))) throw Bad("made by another engine version or with another UnfusedArithmetic; make it again");
        int at = 44, count = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(40));
        for (int i = 0; i < count; i++)
        {
            string key = Convert.ToHexStringLower(b.AsSpan(at, 32)); int words = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 32));
            index[key] = (at + 36, words); at += 36 + 4 * words;
        }
    }

    public uint[] Find(string text, out string name) =>
        FindName(name = Key(text)) is { } words ? Renamed(words, Numbers(text)?.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal)) : null;
    /// <summary>By the key itself. Any thread.</summary>
    public uint[] FindName(string name) => index.TryGetValue(name, out var e) ? Words(e.At, e.Words) : null;
    private uint[] Words(int at, int count)
    {
        using var file = Open(); var words = new uint[count];
        if (State(file) != state) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_REFUSED: " + Path + ": the file changed while the game runs; start the game again");
        Read(file, System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()), at); return words;
    }
    private Microsoft.Win32.SafeHandles.SafeFileHandle Open() => File.OpenHandle(Path, share: FileShare.Read | FileShare.Delete);
    private static (long, DateTime) State(Microsoft.Win32.SafeHandles.SafeFileHandle file) => (RandomAccess.GetLength(file), File.GetLastWriteTimeUtc(file));
    private void Read(Microsoft.Win32.SafeHandles.SafeFileHandle file, Span<byte> to, long at)
    {
        for (int n; to.Length > 0; to = to[n..], at += n)
            if ((n = RandomAccess.Read(file, to, at)) == 0) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_REFUSED: " + Path + ": the file became shorter while the game runs");
    }

    /// <summary>three.js writes the material's type and name into each shader; "" without them.</summary>
    public static string Material(string text)
    {
        string Define(string what) => text.Split('\n').FirstOrDefault(l => l.StartsWith("#define " + what + " ", StringComparison.Ordinal))?[(what.Length + 9)..].Trim();
        return string.Join(' ', new[] { Define("SHADER_TYPE"), Define("SHADER_NAME") }.Where(s => !string.IsNullOrEmpty(s)));
    }

    public static ShaderError Missing(string text, bool vertex, string path)
    {
        string name = Material(text);
        return new($"{(vertex ? "vertex" : "fragment")}: WEBGL2_SHADER_NOT_PACKAGED {(name.Length == 0 ? "(unnamed shader)" : name)} {Key(text)[..16]} is not in {path}. "
            + "This app cannot translate GLSL: run the game on the Mac through the scenes that use this material with --shader-package-out, and pack the app again.");
    }

    /// <summary>Writes the shaders, with those of an existing package of the same rules at that path. Same shaders, same bytes.</summary>
    public static int Write(string path, bool unfused, IEnumerable<KeyValuePair<string, uint[]>> shaders)
    {
        var all = new SortedDictionary<string, uint[]>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            var old = new SpirvPackage(path, unfused);
            foreach (var (key, e) in old.index) all[key] = old.Words(e.At, e.Words);
        }
        foreach (var (text, words) in shaders) all[Key(text)] = Renamed(words, Numbers(text));
        using var to = new MemoryStream(); var number = new byte[4];
        void Int(int v) { BinaryPrimitives.WriteInt32LittleEndian(number, v); to.Write(number); }
        to.Write(Magic); to.Write(Rules(unfused)); Int(all.Count);
        foreach (var (key, words) in all) { to.Write(Convert.FromHexString(key)); Int(words.Length); to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan())); }
        to.Write(SHA256.HashData(to.ToArray()));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
        File.WriteAllBytes(path + ".new", to.ToArray()); File.Move(path + ".new", path, true);
        return all.Count;
    }
}
