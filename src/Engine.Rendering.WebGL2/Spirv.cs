using System.Runtime.InteropServices;
using System.Text;

namespace Engine.Rendering.WebGL2;

// Minimal SPIR-V reader: names, decorations, types, constants and global variables. Used for reflection and patching.
sealed class SpvType { public int Op, A, B, C, D; public int[] Members; }
sealed class SpvVar { public int Id, Type, Storage; }
sealed class Leaf {
    public string Name; public int GlType, Size = 1, Offset, ArrayStride, MatrixStride, Cols = 1, Rows = 1; public bool RowMajor; public int Kind; // 0 float 1 int 2 uint 3 bool
    public int Extent => Offset + (Size - 1) * ArrayStride + (RowMajor ? (Rows - 1) * MatrixStride + Cols * 4 : (Cols - 1) * MatrixStride + Rows * 4);
}
sealed class BlockVar { public string Name; public int Size, Declared, BindingAt, SetAt; public bool Written; }
sealed class IoVar { public string Name; public int Id, Location, LocAt, Type, GlType, Locations = 1, Kind; }
sealed class SamplerVar { public string Name; public int GlType, Count = 1, BindingAt, SetAt; public int Dim; public bool Shadow, IsArray; }

sealed class Spirv {
    public readonly uint[] W;
    public readonly Dictionary<int, string> Names = new();
    public readonly Dictionary<(int, int), string> MemberNames = new();
    public readonly Dictionary<int, List<(int dec, int val, int at)>> Decs = new();
    public readonly Dictionary<(int, int, int), int> MemberDecs = new();
    public readonly Dictionary<int, SpvType> Types = new();
    public readonly Dictionary<int, uint> Consts = new();
    public readonly List<SpvVar> Vars = new();
    public readonly HashSet<int> BuiltinStructs = new();

    public Spirv(uint[] w) {
        W = w;
        if (w.Length < 5 || w[0] != 0x07230203) throw new Exception("not SPIR-V");
        for (int i = 5; i < w.Length;) {
            int op = (int)(w[i] & 0xFFFF), n = (int)(w[i] >> 16);
            if (n == 0) throw new Exception("bad SPIR-V");
            switch (op) {
                case 5: Names[(int)w[i + 1]] = Page(Str(i + 2)); break;
                case 6: MemberNames[((int)w[i + 1], (int)w[i + 2])] = Page(Str(i + 3)); break;
                case 71: {
                    int t = (int)w[i + 1];
                    if (!Decs.TryGetValue(t, out var l)) Decs[t] = l = new();
                    l.Add(((int)w[i + 2], n > 3 ? (int)w[i + 3] : 0, i + 3));
                    break;
                }
                case 72:
                    MemberDecs[((int)w[i + 1], (int)w[i + 2], (int)w[i + 3])] = n > 4 ? (int)w[i + 4] : 0;
                    if (w[i + 3] == 11) BuiltinStructs.Add((int)w[i + 1]);
                    break;
                case 20: Types[(int)w[i + 1]] = new() { Op = op }; break;
                case 21: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2], B = (int)w[i + 3] }; break;
                case 22: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2] }; break;
                case 23: case 24: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2], B = (int)w[i + 3] }; break;
                case 25: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2], B = (int)w[i + 3], C = (int)w[i + 4], D = (int)w[i + 5] }; break;
                case 26: Types[(int)w[i + 1]] = new() { Op = op }; break;
                case 27: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2] }; break;
                case 28: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2], B = (int)w[i + 3] }; break;
                case 29: Types[(int)w[i + 1]] = new() { Op = op, A = (int)w[i + 2] }; break;
                case 30: Types[(int)w[i + 1]] = new() { Op = op, Members = w.AsSpan(i + 2, n - 2).ToArray().Select(x => (int)x).ToArray() }; break;
                case 32: Types[(int)w[i + 1]] = new() { Op = op, B = (int)w[i + 2], A = (int)w[i + 3] }; break;
                case 43: Consts[(int)w[i + 2]] = w[i + 3]; break;
                case 59: if (w[i + 3] != 7) Vars.Add(new() { Type = (int)w[i + 1], Id = (int)w[i + 2], Storage = (int)w[i + 3] }); break;
                case 54: i = w.Length; continue;
            }
            i += n;
        }
    }
    // The names ShaderCompiler gives two words that GLSL for Vulkan reserves are the page's again.
    static string Page(string name) => name switch { "j2_average" => "average", "j2_sampler" => "sampler", _ => name };
    string Str(int at) {
        var b = MemoryMarshal.AsBytes(W.AsSpan(at));
        int len = b.IndexOf((byte)0);
        return Encoding.UTF8.GetString(b[..len]);
    }
    public string Name(int id) => Names.TryGetValue(id, out var s) ? s : "";
    public bool Dec(int id, int dec, out int val, out int at) {
        val = at = 0;
        if (Decs.TryGetValue(id, out var l)) foreach (var d in l) if (d.dec == dec) { val = d.val; at = d.at; return true; }
        return false;
    }
    public int DecVal(int id, int dec) => Dec(id, dec, out var v, out _) ? v : 0;
    SpvType Pointee(SpvVar v) => Types[Types[v.Type].A];
    int PointeeId(SpvVar v) => Types[v.Type].A;

    public (int gl, int kind, int cols, int rows) GlType(int t) {
        var ty = Types[t];
        switch (ty.Op) {
            case 20: return (0x8B56, 3, 1, 1);
            case 21: return ty.B == 1 ? (0x1404, 1, 1, 1) : (0x1405, 2, 1, 1);
            case 22: return (0x1406, 0, 1, 1);
            case 23: {
                var (g, k, _, _) = GlType(ty.A); int n = ty.B;
                int gl = k switch { 0 => 0x8B50 + n - 2, 1 => 0x8B53 + n - 2, 2 => 0x8DC6 + n - 2, _ => 0x8B57 + n - 2 };
                return (gl, k, 1, n);
            }
            case 24: {
                int rows = Types[ty.A].B, cols = ty.B;
                int gl = (cols, rows) switch {
                    (2, 2) => 0x8B5A, (3, 3) => 0x8B5B, (4, 4) => 0x8B5C, (2, 3) => 0x8B65, (2, 4) => 0x8B66,
                    (3, 2) => 0x8B67, (3, 4) => 0x8B68, (4, 2) => 0x8B69, (4, 3) => 0x8B6A, _ => 0
                };
                return (gl, 0, cols, rows);
            }
        }
        throw new Exception("unsupported uniform type op " + ty.Op);
    }

    // Default uniform block (relaxed rules: loose uniforms collected into one Block in Uniform storage).
    public (List<Leaf> leaves, int size, int bindingAt, int setAt, string block)? UniformBlock() {
        SpvVar found = null;
        foreach (var v in Vars) if (v.Storage == 2 && Types[v.Type].Op == 32 && Decs.TryGetValue(PointeeId(v), out var l) && l.Any(d => d.dec == 2) && Name(PointeeId(v)) == DefaultBlock) found = v;
        if (found == null) return null;
        int st = PointeeId(found);
        var leaves = new List<Leaf>();
        var ty = Types[st];
        for (int m = 0; m < ty.Members.Length; m++) {
            MemberDecs.TryGetValue((st, m, 35), out int off);
            MemberDecs.TryGetValue((st, m, 7), out int ms);
            Flatten(ty.Members[m], off, MemberNames.GetValueOrDefault((st, m), "m" + m), ms, MemberDecs.ContainsKey((st, m, 4)), leaves);
        }
        int size = 0; foreach (var lf in leaves) size = Math.Max(size, lf.Extent);
        Dec(found.Id, 33, out _, out int bAt); Dec(found.Id, 34, out _, out int sAt);
        return (leaves, (size + 15) & ~15, bAt, sAt, Name(st));
    }
    public const string DefaultBlock = "gl_DefaultUniformBlock";
    // Declared interface blocks: storage 2 = uniform blocks (std140; the default block above is not one), 12 = shader storage blocks.
    public List<BlockVar> Blocks(int storage) {
        var r = new List<BlockVar>();
        foreach (var v in Vars) {
            if (v.Storage != storage) continue;
            int st = PointeeId(v);
            if (Name(st) == DefaultBlock) continue;
            if (Types[st].Op == 28) throw new Exception("unsupported array of interface blocks " + Name(Types[st].A));
            int size = 0;
            if (storage == 2) {
                var leaves = new List<Leaf>(); var ty = Types[st];
                for (int m = 0; m < ty.Members.Length; m++) {
                    MemberDecs.TryGetValue((st, m, 35), out int off); MemberDecs.TryGetValue((st, m, 7), out int ms);
                    Flatten(ty.Members[m], off, "m" + m, ms, MemberDecs.ContainsKey((st, m, 4)), leaves);
                }
                foreach (var lf in leaves) size = Math.Max(size, lf.Extent);
                size = (size + 15) & ~15;
            }
            Dec(v.Id, 33, out int declared, out int bAt); Dec(v.Id, 34, out _, out int sAt);
            if (bAt == 0 || sAt == 0) throw new Exception("unsupported interface block without binding/set decoration " + Name(st));
            r.Add(new() { Name = Name(st), Size = size, Declared = declared, BindingAt = bAt, SetAt = sAt, Written = storage == 12 && !MemberDecs.ContainsKey((st, 0, 24)) && !Dec(v.Id, 24, out _, out _) });
        }
        return r;
    }
    void Flatten(int t, int offset, string name, int mstride, bool rowMajor, List<Leaf> outp) {
        var ty = Types[t];
        if (ty.Op == 28) {
            int len = (int)Consts[ty.B], stride = DecVal(t, 6);
            var e = Types[ty.A];
            if (e.Op == 30 || e.Op == 28) { for (int k = 0; k < len; k++) Flatten(ty.A, offset + k * stride, name + "[" + k + "]", mstride, rowMajor, outp); return; }
            var (gl, kind, cols, rows) = GlType(ty.A);
            outp.Add(new() { Name = name + "[0]", GlType = gl, Kind = kind, Cols = cols, Rows = rows, Size = len, Offset = offset, ArrayStride = stride, MatrixStride = mstride, RowMajor = rowMajor });
            return;
        }
        if (ty.Op == 30) {
            for (int m = 0; m < ty.Members.Length; m++) {
                MemberDecs.TryGetValue((t, m, 35), out int off);
                MemberDecs.TryGetValue((t, m, 7), out int ms);
                Flatten(ty.Members[m], offset + off, name + "." + MemberNames.GetValueOrDefault((t, m), "m" + m), ms, MemberDecs.ContainsKey((t, m, 4)), outp);
            }
            return;
        }
        var g = GlType(t);
        outp.Add(new() { Name = name, GlType = g.gl, Kind = g.kind, Cols = g.cols, Rows = g.rows, Offset = offset, MatrixStride = mstride, RowMajor = rowMajor });
    }

    public List<SamplerVar> Samplers() {
        var r = new List<SamplerVar>();
        foreach (var v in Vars) {
            if (v.Storage != 0) continue;
            int t = PointeeId(v); int count = 1; bool isArray = false;
            if (Types[t].Op == 28) { count = (int)Consts[Types[t].B]; t = Types[t].A; isArray = true; }
            if (Types[t].Op != 27) throw new Exception("unsupported UniformConstant type (separate image/sampler?) " + Name(v.Id));
            var img = Types[Types[t].A];
            var (_, kind, _, _) = GlType(img.A);
            bool shadow = img.C == 1, arrayed = img.D == 1;
            int dim = img.B; // 1=2D 2=3D 3=Cube
            int gl = (kind, dim, arrayed, shadow) switch {
                (0, 1, false, false) => 0x8B5E, (0, 2, false, false) => 0x8B5F, (0, 3, false, false) => 0x8B60,
                (0, 1, false, true) => 0x8B62, (0, 1, true, false) => 0x8DC1, (0, 1, true, true) => 0x8DC4, (0, 3, false, true) => 0x8DC5,
                (1, 1, false, _) => 0x8DCA, (1, 2, false, _) => 0x8DCB, (1, 3, false, _) => 0x8DCC, (1, 1, true, _) => 0x8DCF,
                (2, 1, false, _) => 0x8DD2, (2, 2, false, _) => 0x8DD3, (2, 3, false, _) => 0x8DD4, (2, 1, true, _) => 0x8DD7,
                _ => throw new Exception("sampler type")
            };
            Dec(v.Id, 33, out _, out int bAt); Dec(v.Id, 34, out _, out int sAt);
            if (bAt == 0 || sAt == 0) throw new Exception("sampler without binding/set decoration " + Name(v.Id));
            r.Add(new() { Name = Name(v.Id), GlType = gl, Count = count, BindingAt = bAt, SetAt = sAt, Dim = arrayed ? 4 : dim, Shadow = shadow, IsArray = isArray });
        }
        return r;
    }

    public List<IoVar> Io(int storage) {
        var r = new List<IoVar>();
        foreach (var v in Vars) {
            if (v.Storage != storage) continue;
            if (DecVal(v.Id, 11) != 0 || Decs.TryGetValue(v.Id, out var l) && l.Any(d => d.dec == 11)) continue;
            int t = PointeeId(v);
            if (BuiltinStructs.Contains(t)) continue;
            int locs = 1; int gl = 0, kind = 0;
            var ty = Types[t];
            if (ty.Op == 24) { locs = ty.B; (gl, kind, _, _) = GlType(t); }
            else if (ty.Op == 28) { locs = (int)Consts[ty.B]; if (Types[ty.A].Op is >= 20 and <= 23) (gl, kind, _, _) = GlType(ty.A); }
            else if (ty.Op != 30) (gl, kind, _, _) = GlType(t);
            if (!Dec(v.Id, 30, out int loc, out int at)) throw new Exception("io var without location " + Name(v.Id));
            r.Add(new() { Id = v.Id, Name = Name(v.Id), Location = loc, LocAt = at, Type = t, GlType = gl, Locations = locs, Kind = kind });
        }
        return r;
    }

    // MRT: the fragment outputs the shader statically uses (WebGL's active outputs; a declared but unused one stays an
    // OpVariable in the SPIR-V), as a bit per location, and those of them that are not float.
    public (int used, int notFloat) FragmentOutputs() {
        var touched = Touched(); int used = 0, notFloat = 0;
        foreach (var o in Io(3)) {
            if (!touched.Contains(o.Id)) continue;
            for (int k = 0; k < o.Locations && o.Location + k < 32; k++) { used |= 1 << (o.Location + k); if (o.Kind != 0) notFloat |= 1 << (o.Location + k); }
        }
        return (used, notFloat);
    }
    /// <summary>The variables the code uses, not only declares.</summary>
    public HashSet<int> Touched() {
        var touched = new HashSet<int>();
        for (int i = 5; i < W.Length;) {
            int op = (int)(W[i] & 0xFFFF), n = (int)(W[i] >> 16);
            switch (op) {
                case 61: case 65: case 66: touched.Add((int)W[i + 3]); break;           // OpLoad, OpAccessChain, OpInBoundsAccessChain
                case 62: touched.Add((int)W[i + 1]); break;                             // OpStore
                case 63: touched.Add((int)W[i + 1]); touched.Add((int)W[i + 2]); break; // OpCopyMemory
                case 57: for (int k = 4; k < n; k++) touched.Add((int)W[i + k]); break; // OpFunctionCall arguments
            }
            i += n;
        }
        return touched;
    }
}
