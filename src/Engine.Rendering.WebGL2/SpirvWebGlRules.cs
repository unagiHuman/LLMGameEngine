namespace Engine.Rendering.WebGL2;

// Two WebGL behaviours that a browser gives three.js shaders and a plain Vulkan driver does not, applied to the SPIR-V that
// shaderc makes (J16e, found on the fish demo; Chrome with ANGLE was right both times):
//  1. Uninitialized variables read as zero. WebGL implementations zero-initialize locals (ANGLE's "initialize uninitialized
//     locals"); three.js relies on it, e.g. PhysicalMaterial's iridescenceFresnel/iridescenceF0 are only written when
//     iridescence > 0 but are read through mix(F, iridescenceFresnel, 0.0), where a garbage NaN gives NaN, a black pixel.
//     Every Function/Private OpVariable without an initializer gets OpConstantNull of its type.
//     The outputs of a fragment shader start at zero too (ANGLE's "init output variables"): SSRShader returns without
//     writing gl_FragColor where nothing is reflected, and its result is blended over the picture.
//  2. Float arithmetic is not fused or regrouped. The driver otherwise contracts a*b+c into an FMA and refolds constants, so
//     the same expression gives a different last bit in different places; float hashes (fract(p * 233.34) ...) turn that bit
//     into a different value, e.g. a value noise whose two cells disagree on their shared corner, a visible seam. Every
//     float arithmetic result gets the NoContraction decoration (what GLSL's `precise` does). Left out where the backend
//     asks for it (WebGl2BackendOptions.UnfusedArithmetic): on Metal every marked operation becomes a call of a function
//     that may not be optimized, which made a fish game's long shaders about eight times slower.
static class SpirvWebGlRules {
    const int OpDecorate = 71, OpTypePointer = 32, OpConstantNull = 46, OpVariable = 59, OpFunction = 54;
    const int StorageFunction = 7, StoragePrivate = 6, StorageOutput = 3, ExecutionModelFragment = 4, OpEntryPoint = 15, DecorationNoContraction = 42;
    // OpFNegate, OpFAdd, OpFSub, OpFMul, OpFDiv, OpFRem, OpFMod, OpVectorTimesScalar, OpMatrixTimesScalar,
    // OpVectorTimesMatrix, OpMatrixTimesVector, OpMatrixTimesMatrix, OpDot: the instructions `precise` marks.
    static readonly HashSet<int> FloatArithmetic = [127, 129, 131, 133, 136, 140, 141, 142, 143, 144, 145, 146, 148];

    public readonly record struct Counts(int ZeroInitialized, int NoContraction);

    public static uint[] Apply(uint[] w, bool unfused, out Counts counts) {
        if (w.Length < 5 || w[0] != 0x07230203) throw new ShaderError("SPIR-V rules: not SPIR-V");
        uint bound = w[3];
        var typeOp = new Dictionary<uint, int>();          // result id -> opcode, for the types (to skip opaque ones)
        var structMembers = new Dictionary<uint, uint[]>();
        var arrayElem = new Dictionary<uint, uint>();
        var pointee = new Dictionary<uint, (uint type, int storage, int at)>();   // pointer type id -> pointee, its position
        var floatTypes = new HashSet<uint>();               // OpTypeFloat and vectors/matrices of it
        int firstType = -1, firstFunction = w.Length;
        bool fragment = false;
        // the uninitialized variables (position) and the float arithmetic results
        var uninit = new List<int>();
        var arith = new List<uint>();
        var marked = new HashSet<uint>();                   // already NoContraction (a `precise` in the source)
        for (int i = 5; i < w.Length;) {
            int op = (int)(w[i] & 0xFFFF), n = (int)(w[i] >> 16);
            if (n == 0 || i + n > w.Length) throw new ShaderError("SPIR-V rules: bad instruction length");
            if (firstType < 0 && (op is >= 19 and <= 39 || op is >= 41 and <= 52 || op == OpVariable || op == OpFunction)) firstType = i;
            if (op is >= 19 and <= 39) typeOp[w[i + 1]] = op;
            switch (op) {
                case OpEntryPoint: fragment |= w[i + 1] == ExecutionModelFragment; break;
                case 22: floatTypes.Add(w[i + 1]); break;                                  // OpTypeFloat
                case 23: case 24: if (floatTypes.Contains(w[i + 2])) floatTypes.Add(w[i + 1]); break;   // vector, matrix
                case 28: case 29: arrayElem[w[i + 1]] = w[i + 2]; break;                   // array, runtime array
                case 30: structMembers[w[i + 1]] = w.AsSpan(i + 2, n - 2).ToArray(); break;
                case OpTypePointer: pointee[w[i + 1]] = (w[i + 3], (int)w[i + 2], i); break;
                case OpDecorate: if (n >= 3 && w[i + 2] == DecorationNoContraction) marked.Add(w[i + 1]); break;
                case OpFunction: if (firstFunction == w.Length) firstFunction = i; break;
                case OpVariable:
                    if (n == 4 && (w[i + 3] == StorageFunction || w[i + 3] == StoragePrivate || fragment && w[i + 3] == StorageOutput)) uninit.Add(i);
                    break;
                default:
                    if (FloatArithmetic.Contains(op) && n >= 4 && floatTypes.Contains(w[i + 1])) arith.Add(w[i + 2]);
                    break;
            }
            i += n;
        }
        if (firstType < 0) firstType = w.Length;
        if (unfused) arith.RemoveAll(marked.Contains); else arith.Clear();

        bool Opaque(uint t) {
            if (!typeOp.TryGetValue(t, out var op)) return true;
            if (op is 25 or 26 or 27 or 29 or 31 or 32 or 34 or 35 or 36 or 37 or 38 or 39) return true;  // images, samplers, runtime arrays, pointers, ...
            if (op == 28) return Opaque(arrayElem[t]);
            if (op == 30) { foreach (var m in structMembers[t]) if (Opaque(m)) return true; }
            return false;
        }

        // one OpConstantNull per pointee type, placed right after the first pointer type to it (after the type, before any
        // variable that uses the pointer); the variables get it as their initializer
        var nullOf = new Dictionary<uint, uint>();
        var insertAfter = new SortedDictionary<int, List<uint>>();   // pointer instruction position -> new words
        var initFor = new Dictionary<int, uint>();                    // variable position -> initializer id
        foreach (int at in uninit) {
            uint ptr = w[at + 1];
            if (!pointee.TryGetValue(ptr, out var p) || Opaque(p.type)) continue;
            if (!nullOf.TryGetValue(p.type, out var id)) {
                id = bound++;
                nullOf[p.type] = id;
                if (!insertAfter.TryGetValue(p.at, out var l)) insertAfter[p.at] = l = [];
                l.AddRange([(3u << 16) | OpConstantNull, p.type, id]);
            }
            initFor[at] = id;
        }

        var o = new List<uint>(w.Length + 4 * arith.Count + 4 * nullOf.Count + initFor.Count);
        o.AddRange(w.AsSpan(0, 5));
        for (int i = 5; i < w.Length;) {
            int op = (int)(w[i] & 0xFFFF), n = (int)(w[i] >> 16);
            if (i == firstType) foreach (var id in arith) o.AddRange([(3u << 16) | OpDecorate, id, (uint)DecorationNoContraction]);
            if (initFor.TryGetValue(i, out var init)) o.AddRange([(5u << 16) | OpVariable, w[i + 1], w[i + 2], w[i + 3], init]);
            else o.AddRange(w.AsSpan(i, n));
            if (insertAfter.TryGetValue(i, out var extra)) o.AddRange(extra);
            i += n;
        }
        if (firstType == w.Length) foreach (var id in arith) o.AddRange([(3u << 16) | OpDecorate, id, (uint)DecorationNoContraction]);
        o[3] = bound;
        counts = new(initFor.Count, arith.Count);
        return o.ToArray();
    }
}
