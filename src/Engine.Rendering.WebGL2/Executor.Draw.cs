using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.WebGL2;

unsafe sealed partial class Executor {
    // ---------------- programs ----------------
    // Game thread, at linkProgram: GLSL -> SPIR-V, reflection and patching (no GPU). The render thread creates the Vulkan objects.
    // dFdy and gl_FragCoord.y change sign/origin when the default framebuffer is the y-flipped engine output.
    // Read from the compiled fragment SPIR-V: OpDPdy/OpDPdyFine/OpDPdyCoarse, or a BuiltIn FragCoord decoration.
    static bool UsesWindowY(uint[] spv) {
        for (int i = 5; i < spv.Length;) {
            int n = (int)(spv[i] >> 16), op = (int)(spv[i] & 0xFFFF);
            if (n == 0) break;
            if (op is 208 or 211 or 214) return true;
            if (op == 71 && n >= 4 && spv[i + 2] == 11 && spv[i + 3] is 15 or 16) return true; // FragCoord, PointCoord
            i += n;
        }
        return false;
    }
    public static GlProgram Link(ShaderCompiler compiler, int id, string vsSrc, string fsSrc, string glslDir, HashSet<string> notes, List<object> log) {
        var p = new GlProgram { Id = id };
        if (glslDir != null) { p.VsFile = SaveGlsl(vsSrc, "vert", glslDir); p.FsFile = SaveGlsl(fsSrc, "frag", glslDir); }
        var sw = Stopwatch.GetTimestamp();
        string rv = null, rf = null; double vms = 0, fms = 0;
        try {
            var vs0 = compiler.Compile(vsSrc, true, out vms, out rv);
            var fs0 = compiler.Compile(PointY(fsSrc), false, out fms, out rf);
            var vs = (uint[])vs0.Clone(); var fs = (uint[])fs0.Clone();
            BuildProgram(p, vs, fs, notes);
            p.VsWords = vs; p.FsWords = fs;
            if (compiler.PackageName(vs0) is { } vn && compiler.PackageName(fs0) is { } fn && !SpirvPackage.SharesNumbered(vsSrc, fsSrc)) p.PackageName = vn + " " + fn;
            p.UsesWindowY = UsesWindowY(fs);
            (p.FsOutputs, p.FsNotFloat) = new Spirv(fs).FragmentOutputs();
            if (p.UsesWindowY) {
                // A second fragment stage for drawing straight into the y-flipped engine output; same interface, so the
                // same reflection patches apply (BuildProgram on copies).
                var ff0 = compiler.Compile(FlipWindowY(fsSrc), false, out double flipMs, out _); var ff = (uint[])ff0.Clone();
                if (p.PackageName != null) p.PackageName = compiler.PackageName(ff0) is { } n ? p.PackageName + " " + n : null;
                fms += flipMs;
                BuildProgram(new GlProgram { Id = id }, (uint[])vs0.Clone(), ff, new HashSet<string>());
                p.FsFlipWords = ff;
            }
            p.Ok = true;
        } catch (Exception e) when (e is ShaderError || e.Message.Contains("unsupported") || e.Message.Contains("J2")) {
            p.Ok = false; p.Log = e.Message;
            notes.Add("link failed: " + e.Message.Split('\n')[0]);
        }
        p.CompileMs = Stopwatch.GetElapsedTime(sw).TotalMilliseconds;
        log.Add(new Dictionary<string, object> {
            ["id"] = id, ["ok"] = p.Ok, ["vs"] = p.VsFile ?? "", ["fs"] = p.FsFile ?? "", ["linkMs"] = p.CompileMs, ["vsCompileMs"] = vms, ["fsCompileMs"] = fms,
            ["rewrite"] = rv ?? rf ?? "", ["uniforms"] = p.Uniforms.Count, ["attribs"] = p.Attribs.Count, ["samplers"] = p.Samplers.Count,
            ["vsUbo"] = p.VsData?.Length ?? 0, ["fsUbo"] = p.FsData?.Length ?? 0, ["log"] = p.Log
        });
        return p;
    }
    // ENGINE_compute: one GLSL ES 3.10 compute stage. Storage blocks read the binding points they declare (layout(binding = N)).
    public static GlProgram LinkCompute(ShaderCompiler compiler, int id, string src, HashSet<string> notes, List<object> log) {
        var p = new GlProgram { Id = id, IsCompute = true };
        double ms = 0;
        try {
            var packed = compiler.Compile(src, false, out ms, out _, compute: true); var words = (uint[])packed.Clone();
            BuildCompute(p, words);
            p.PackageName = compiler.PackageName(packed); p.VsWords = words; p.Ok = true;
        } catch (Exception e) when (e is ShaderError || e.Message.Contains("unsupported")) {
            p.Ok = false; p.Log = e.Message; notes.Add("compute link failed: " + e.Message.Split('\n')[0]);
        }
        p.CompileMs = ms;
        log.Add(new Dictionary<string, object> { ["id"] = id, ["ok"] = p.Ok, ["compute"] = true, ["csCompileMs"] = ms, ["uniforms"] = p.Uniforms.Count, ["samplers"] = p.Samplers.Count, ["storage"] = p.Storage.Count, ["log"] = p.Log });
        return p;
    }
    /// <summary>Bindings and uniforms of a compute stage; its words are patched in place.</summary>
    internal static void BuildCompute(GlProgram p, uint[] words) {
        var cs = new Spirv(words);
        var byName = new Dictionary<string, UniformInfo>();
        if (cs.UniformBlock() is { } d) {
            words[d.bindingAt] = 0; words[d.setAt] = 0; p.VsData = new byte[d.size];
            foreach (var lf in d.leaves) { var u = new UniformInfo { Name = lf.Name, GlType = lf.GlType, Size = lf.Size }; u.Targets.Add((0, lf)); byName[lf.Name] = u; p.Uniforms.Add(u); }
        }
        uint next = 1;
        AddSamplers(p, cs, words, byName, new(), ref next);
        AddBlocks(p.Blocks, cs, words, ref next);
        foreach (var b in cs.Blocks(12)) {
            if (b.Declared >= 16) throw new Exception("unsupported storage block binding " + b.Declared + " (0..15)");
            p.Storage.Add(new() { Name = b.Name, Binding = next, Point = b.Declared, Written = b.Written }); words[b.BindingAt] = next++; words[b.SetAt] = 0;
        }
        AddLocations(p);
    }
    static string SaveGlsl(string src, string ext, string glslDir) {
        var h = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(src)))[..12].ToLowerInvariant();
        var name = h + "." + ext;
        var path = Path.Combine(glslDir, name);
        if (!File.Exists(path)) File.WriteAllText(path, src);
        return name;
    }
    // GL's window y points up: gl_FragCoord.y = height - Vulkan's y, and dFdy changes sign. The flipped variant reads the
    // height from specialization constant 7 (set per pipeline to the render height).
    internal static string FlipWindowY(string src) => Insert(src, "layout(constant_id = 7) const highp float j2_windowHeight = 1.0;\n" +
        "#define gl_FragCoord vec4(gl_FragCoord.x, j2_windowHeight - gl_FragCoord.y, gl_FragCoord.z, gl_FragCoord.w)\n#define dFdy(x) (-dFdy(x))");
    // gl_PointCoord.y runs down the window in GL and down the image in Vulkan: the same in the engine output, opposite in every other target.
    static string PointY(string src) => src.Contains("gl_PointCoord") ? Insert(src, "#define gl_PointCoord vec2(gl_PointCoord.x, 1.0 - gl_PointCoord.y)") : src;
    // After the #version and #extension lines: behind the #endif of a condition they stand in, which may not hold.
    static string Insert(string src, string text) {
        var lines = src.Split('\n').ToList();
        int at = 0, depth = 0; bool wanted = false;
        for (int k = 0; k < lines.Count; k++) {
            var t = lines[k].AsSpan().TrimStart();
            if (t.Length == 0 || t[0] != '#') continue;
            t = t[1..].TrimStart();
            if (t.StartsWith("if")) depth++; else if (t.StartsWith("endif")) depth--;
            else if (t.StartsWith("version") || t.StartsWith("extension")) wanted = true;
            if (wanted && depth <= 0) { at = k + 1; wanted = false; }
        }
        lines.Insert(at, text + "\n#line " + (at + 1)); // the compiler goes on counting the page's lines
        return string.Join('\n', lines);
    }
    internal static void BuildProgram(GlProgram p, uint[] vsw, uint[] fsw, HashSet<string> Unsupported) {
        var vs = new Spirv(vsw); var fs = new Spirv(fsw);
        // varyings: match fragment inputs to vertex outputs by name, patch locations
        var vouts = vs.Io(3);
        var outs = vouts.ToDictionary(v => v.Name); HashSet<int> used = null;
        int spare = vouts.Count == 0 ? 0 : vouts.Max(v => v.Location + v.Locations);
        foreach (var inp in fs.Io(1)) {
            if (!outs.TryGetValue(inp.Name, out var o)) {
                // GL only requires statically used inputs to match; one that is only declared gets its own location.
                if ((used ??= fs.Touched()).Contains(inp.Id)) throw new ShaderError("FRAGMENT varying " + inp.Name + " does not match any VERTEX varying");
                fsw[inp.LocAt] = (uint)spare; spare += inp.Locations;
                Unsupported.Add("note: fragment input without vertex output (left unmatched): " + inp.Name);
                continue;
            }
            if (o.Location != inp.Location) { fsw[inp.LocAt] = (uint)o.Location; Unsupported.Add("note: patched varying location " + inp.Name); }
        }
        // uniform blocks -> set 0 binding 0 (vertex) / 1 (fragment)
        var vb = vs.UniformBlock(); var fb = fs.UniformBlock();
        if (vb is { } v) { vsw[v.bindingAt] = 0; vsw[v.setAt] = 0; p.VsData = new byte[v.size]; }
        if (fb is { } f) { fsw[f.bindingAt] = 1; fsw[f.setAt] = 0; p.FsData = new byte[f.size]; }
        var byName = new Dictionary<string, UniformInfo>();
        void AddLeaves(List<Leaf> leaves, int stage) {
            foreach (var lf in leaves) {
                if (!byName.TryGetValue(lf.Name, out var u)) { byName[lf.Name] = u = new UniformInfo { Name = lf.Name, GlType = lf.GlType, Size = lf.Size }; p.Uniforms.Add(u); }
                u.Targets.Add((stage, lf));
            }
        }
        if (vb is { } v2) {
            AddLeaves(v2.leaves, 0);
            int At(string name) => v2.leaves.Find(l => l.Name == name && l.GlType == 0x8B5C && l.MatrixStride == 16)?.Offset ?? -1;
            (p.ViewAt, p.ModelViewAt) = (At("viewMatrix"), At("modelViewMatrix"));
        }
        if (fb is { } f2) AddLeaves(f2.leaves, 1);
        // samplers: shared binding by name across stages, from binding 2
        uint next = 2;
        var sb = new Dictionary<string, SamplerBinding>();
        AddSamplers(p, vs, vsw, byName, sb, ref next); AddSamplers(p, fs, fsw, byName, sb, ref next);
        // declared uniform blocks: one binding per name, shared by the stages (three.js WebGPURenderer's WebGL2 backend)
        AddBlocks(p.Blocks, vs, vsw, ref next); AddBlocks(p.Blocks, fs, fsw, ref next);
        AddLocations(p);
        // attributes
        p.Inputs = vs.Io(1);
        foreach (var a in p.Inputs) p.Attribs.Add((a.Name, a.GlType, 1, a.Location));
    }
    static void AddBlocks(List<BlockBinding> blocks, Spirv spv, uint[] words, ref uint next) {
        foreach (var v in spv.Blocks(2)) {
            var b = blocks.Find(x => x.Name == v.Name);
            if (b == null) blocks.Add(b = new() { Name = v.Name, Binding = next++, Size = v.Size });
            else if (b.Size != v.Size) throw new Exception("unsupported uniform block with different declarations per stage " + v.Name);
            words[v.BindingAt] = b.Binding; words[v.SetAt] = 0;
        }
    }
    static void AddSamplers(GlProgram p, Spirv spv, uint[] words, Dictionary<string, UniformInfo> byName, Dictionary<string, SamplerBinding> sb, ref uint next) {
            foreach (var s in spv.Samplers()) {
                if (!sb.TryGetValue(s.Name, out var b)) {
                    sb[s.Name] = b = new SamplerBinding { Name = s.Name, Binding = next++, Count = s.Count, Dim = s.Dim, Shadow = s.Shadow, Units = new int[s.Count], GlType = s.GlType };
                    p.Samplers.Add(b);
                    var name = s.IsArray ? s.Name + "[0]" : s.Name; // GL names arrays (even of length 1) "x[0]"
                    var u = new UniformInfo { Name = name, GlType = s.GlType, Size = s.Count, Sampler = b };
                    byName[name] = u; p.Uniforms.Add(u);
                }
                words[s.BindingAt] = b.Binding; words[s.SetAt] = 0;
            }
    }
    static void AddLocations(GlProgram p) {
        // GL-style locations: "a", "a[0]".."a[n-1]"
        foreach (var u in p.Uniforms) {
            if (u.Name.EndsWith("[0]")) {
                var bse = u.Name[..^3];
                for (int k = 0; k < u.Size; k++) AddLoc(p, bse + "[" + k + "]", u, k);
                AddLoc(p, bse, u, 0);
            } else AddLoc(p, u.Name, u, 0);
        }
    }
    // Render thread: modules and layouts for a linked program.
    void CreateProgramObjects(GlProgram p) => CreateProgramObjects(g, p);
    internal static void CreateProgramObjects(Gpu g, GlProgram p) {
        var vk = g.vk; ShaderModule Module(uint[] words) => Executor.Module(g, words);
        var vertexWords = p.VsWords;
#if ENGINE_ANDROID_DIAGNOSTICS
        if (!p.IsCompute) vertexWords = AndroidDiagnosticDepth.ConvertVertex(vertexWords);
#endif
        p.Vs = Module(vertexWords); if (!p.IsCompute) p.Fs = Module(p.FsWords);
        var both = p.IsCompute ? ShaderStageFlags.ComputeBit : ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;
        if (p.FsFlipWords != null) p.FsFlip = Module(p.FsFlipWords);
        var binds = new List<DescriptorSetLayoutBinding>();
        if (p.VsData != null) binds.Add(new DescriptorSetLayoutBinding(0, DescriptorType.UniformBuffer, 1, p.IsCompute ? both : ShaderStageFlags.VertexBit));
        if (p.FsData != null) binds.Add(new DescriptorSetLayoutBinding(1, DescriptorType.UniformBuffer, 1, ShaderStageFlags.FragmentBit));
        foreach (var s in p.Samplers) binds.Add(new DescriptorSetLayoutBinding(s.Binding, DescriptorType.CombinedImageSampler, (uint)s.Count, both));
        foreach (var b in p.Blocks) binds.Add(new DescriptorSetLayoutBinding(b.Binding, DescriptorType.UniformBuffer, 1, both));
        foreach (var b in p.Storage) binds.Add(new DescriptorSetLayoutBinding(b.Binding, DescriptorType.StorageBuffer, 1, both));
        var arr = binds.ToArray();
        fixed (DescriptorSetLayoutBinding* pb = arr) {
            var ci = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, Flags = Gpu.DescriptorFlags, BindingCount = (uint)arr.Length, PBindings = pb };
            DescriptorSetLayout dsl; Gpu.Check(vk.CreateDescriptorSetLayout(g.Device, &ci, null, &dsl)); p.SetLayout = dsl;
        }
        var sl = p.SetLayout;
        var pci = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &sl };
        PipelineLayout pl; Gpu.Check(vk.CreatePipelineLayout(g.Device, &pci, null, &pl)); p.Layout = pl;
    }
    static void AddLoc(GlProgram p, string name, UniformInfo u, int element) {
        if (p.LocByName.ContainsKey(name)) return;
        p.LocByName[name] = (int)((uint)p.Id * 65536u) + p.Locs.Count;
        p.Locs.Add((u, element));
    }
    static ShaderModule Module(Gpu g, uint[] words) {
        fixed (uint* pw = words) {
            var ci = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)(words.Length * 4), PCode = pw };
            ShaderModule m; Gpu.Check(g.vk.CreateShaderModule(g.Device, &ci, null, &m)); return m;
        }
    }
    /// <summary>Told when a deleted program is no longer needed here.</summary>
    public Action<GlProgram> Forgotten;
    void Forget(GlProgram p) {
        if (programs.GetValueOrDefault(p.Id) == p) programs.Remove(p.Id);
        if (program == p) program = null;
        Forgotten?.Invoke(p); Release(p);
    }
    // The program's pipelines and objects go when the frame that may still use them is over.
    void Release(GlProgram p) {
        int motion = p.Motion?.Serial ?? 0;
        foreach (var (key, pipe) in pipelines) { // Dictionary allows removal while it is enumerated
            if (key.Program != p.Serial && (motion == 0 || key.Program != motion)) continue;
            pipelines.Remove(key); drawnState.Remove(pipe.Handle); if (boundPipeline.Handle == pipe.Handle) boundPipeline = default;
            var gone = pipe; g.Later(() => vk.DestroyPipeline(g.Device, gone, null));
        }
        g.Later(() => DestroyProgram(p));
    }
    void DestroyProgram(GlProgram p) {
        if (p.Motion is { MotionReady: true } motion) DestroyProgram(motion);
        p.Parts?.Dispose();
        if (p.ComputePipe.Handle != 0) vk.DestroyPipeline(g.Device, p.ComputePipe, null);
        DestroyProgramObjects(g, p);
    }
    internal static void DestroyProgramObjects(Gpu g, GlProgram p) {
        var vk = g.vk;
        if (p.Vs.Handle != 0) vk.DestroyShaderModule(g.Device, p.Vs, null);
        if (p.Fs.Handle != 0) vk.DestroyShaderModule(g.Device, p.Fs, null);
        if (p.FsFlip.Handle != 0) vk.DestroyShaderModule(g.Device, p.FsFlip, null);
        if (p.Layout.Handle != 0) vk.DestroyPipelineLayout(g.Device, p.Layout, null);
        if (p.SetLayout.Handle != 0) vk.DestroyDescriptorSetLayout(g.Device, p.SetLayout, null);
    }
    public static string ProgramInfo(GlProgram p) {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms)) {
            j.WriteStartObject();
            j.WriteBoolean("ok", p.Ok); j.WriteString("log", p.Ok ? "" : p.Log);
            j.WriteStartArray("uniforms");
            foreach (var u in p.Uniforms) { j.WriteStartArray(); j.WriteStringValue(u.Name); j.WriteNumberValue(u.GlType); j.WriteNumberValue(u.Size); j.WriteEndArray(); }
            j.WriteEndArray();
            j.WriteStartArray("attribs");
            foreach (var a in p.Attribs) { j.WriteStartArray(); j.WriteStringValue(a.name); j.WriteNumberValue(a.type); j.WriteNumberValue(a.size); j.WriteNumberValue(a.loc); j.WriteEndArray(); }
            j.WriteEndArray();
            j.WriteStartArray("blocks");
            foreach (var b in p.Blocks) { j.WriteStartArray(); j.WriteStringValue(b.Name); j.WriteNumberValue(b.Size); j.WriteEndArray(); }
            j.WriteEndArray();
            j.WriteStartObject("locs");
            foreach (var (k, v) in p.LocByName) j.WriteNumber(k, v); // from program 32768 on negative, as an Int32Array takes it
            j.WriteEndObject();
            j.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    // ---------------- uniforms ----------------
    void SetUniform(int loc, bool isFloat, int cols, int rows, int count, ReadOnlySpan<int> data) {
        // J25: three.js sets the uniforms of the program in use: no dictionary lookup for it.
        int pid = (int)((uint)loc >> 16);
        var p = program is { } current && current.Id == pid && !current.Replaced ? current : programs.GetValueOrDefault(pid);
        if (p == null) return; // deleted
        var (u, element) = p.Locs[loc & 0xFFFF];
        if (u.Sampler != null) { for (int k = 0; k < count && element + k < u.Sampler.Count; k++) u.Sampler.Units[element + k] = data[k]; return; }
        foreach (var (stage, lf) in u.Targets) {
            var dst = stage == 0 ? p.VsData : p.FsData;
            if (stage == 0) p.VsDirty = true; else p.FsDirty = true;
            int n = Math.Min(count, lf.Size - element), src = 0;
            int lc = lf.Cols, lr = lf.Rows;
            if (cols == lc && rows == lr && isFloat == (lf.Kind == 0)) {
                // J21: the same shape and number type (three.js's matrices and vectors): each column is one copy.
                var bytes = MemoryMarshal.AsBytes(data);
                int colBytes = rows * 4;
                // J25: columns (and elements) that lie together in the block (a mat4, a vec4 array): one copy.
                if (n > 0 && (cols == 1 || lf.MatrixStride == colBytes) && (n == 1 || lf.ArrayStride == cols * colBytes)) {
                    bytes.Slice(0, n * cols * colBytes).CopyTo(dst.AsSpan(lf.Offset + element * lf.ArrayStride));
                    continue;
                }
                for (int e = 0; e < n; e++) {
                    int b = lf.Offset + (element + e) * lf.ArrayStride;
                    for (int c = 0; c < cols; c++, src += rows) bytes.Slice(src * 4, rows * 4).CopyTo(dst.AsSpan(b + c * lf.MatrixStride));
                }
                continue;
            }
            for (int e = 0; e < n; e++) {
                int b = lf.Offset + (element + e) * lf.ArrayStride;
                for (int c = 0; c < cols; c++)
                    for (int r = 0; r < rows; r++, src++) {
                        if (c >= lc || r >= lr) continue;
                        int v = data[src];
                        if (!isFloat && lf.Kind == 0) v = BitConverter.SingleToInt32Bits(v);
                        else if (isFloat && lf.Kind != 0) v = (int)BitConverter.Int32BitsToSingle(v);
                        MemoryMarshal.Write(dst.AsSpan(b + c * lf.MatrixStride + r * 4), v);
                    }
            }
        }
    }

    // ---------------- rendering ----------------
    (ImageView view, Format fmt, uint w, uint h, bool stencil, int samples) Resolve(Attachment a) {
        if (a == null) return default;
        var t = Attached(a);
        if (t == null || t.Img.Handle == 0) return default;
        uint w = Math.Max(1, t.W >> a.Level), h = Math.Max(1, t.H >> a.Level);
        if (t.ViewType == ImageViewType.Type3D) return (Flat(t, a.Level, a.Layer).View, t.Fmt, w, h, false, 1);
        if (t.Layers == 2 && (t == DefaultColor || t == DefaultDepth)) {
            if (!t.AttViews.TryGetValue(-2, out var both))
                t.AttViews[-2] = both = g.CreateView(t.Img, ImageViewType.Type2DArray, t.Fmt,
                    t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit, 0, 1, 0, 2);
            return (both, t.Fmt, w, h, t.Stencil, t.Samples);
        }
        if (a.Rb || t.Levels == 1 && t.Layers == 1 && t.ViewType == ImageViewType.Type2D) {
            if (t.Levels == 1 && t.Layers == 1) {
                long key = -1;
                if (!t.AttViews.TryGetValue(key, out var v0)) t.AttViews[key] = v0 = g.CreateView(t.Img, ImageViewType.Type2D, t.Fmt, t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit, 0, 1, 0, 1);
                return (v0, t.Fmt, w, h, t.Stencil, t.Samples);
            }
        }
        long k = ((long)a.Level << 32) | (uint)a.Layer;
        if (!t.AttViews.TryGetValue(k, out var v)) t.AttViews[k] = v = g.CreateView(t.Img, ImageViewType.Type2D, t.Fmt, t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit, (uint)a.Level, 1, (uint)a.Layer, 1);
        return (v, t.Fmt, w, h, t.Stencil, t.Samples);
    }
    // A layer of a 3D image is drawn into as a 2D image, copied there before the pass and back after it: Vulkan has a 2D view of a 3D
    // image only where the image was made for it, and Metal has none.
    readonly List<(GlTexture volume, GlTexture flat, int level, int layer)> passLayers = new();
    GlTexture Flat(GlTexture t, int level, int layer) {
        long key = ((long)level << 32) | (uint)layer;
        if (!(t.Flats ??= new()).TryGetValue(key, out var f)) t.Flats[key] = f = NewImage(0, t.Fmt, 0x0DE1, Math.Max(1, t.W >> level), Math.Max(1, t.H >> level), 1, 1);
        return f;
    }
    void CopyLayer((GlTexture volume, GlTexture flat, int level, int layer) l, bool back) {
        var flat = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1); var volume = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)l.level, 0, 1);
        var z = new Offset3D(0, 0, l.layer); var size = new Extent3D(l.flat.W, l.flat.H, 1);
        var region = back ? new ImageCopy { SrcSubresource = flat, DstSubresource = volume, DstOffset = z, Extent = size } : new ImageCopy { SrcSubresource = volume, SrcOffset = z, DstSubresource = flat, Extent = size };
        vk.CmdCopyImage(g.Cmd, back ? l.flat.Img : l.volume.Img, ImageLayout.General, back ? l.volume.Img : l.flat.Img, ImageLayout.General, 1, &region);
        needBarrier = true;
    }
    // ---------------- discarded targets (gl.invalidateFramebuffer) ----------------
    SharedTargets shared; const int FreshDepth = 1 << MaxColorAttachments;
    // Transient targets: WholePasses only, where a pass is recorded when it is over and its attachments are still open to choice.
    TransientTargets transient; public bool UsesTransientTargets;
    public SharedTargetMemory SharedTargetMemory => (shared?.Memory ?? default) with { Transient = transient?.Count ?? 0 };
    // partOfFrame: the page reads pixels back, which sends its commands so far, and goes on with the same frame.
    public void EndFrame(bool partOfFrame) { shared?.EndFrame(partOfFrame); if (!partOfFrame) transient?.EndFrame(); }
    GlTexture Attached(Attachment a) => a == null ? null : a.Rb ? rbs.GetValueOrDefault(a.Id) : textures.GetValueOrDefault(a.Id);
    // colors: a bit per attachment; rest: 1 depth, 2 stencil. Only a whole 2D image of one level is given up; for other images, and
    // for one half of a depth-stencil image, the call does nothing, as WebGL allows.
    void Invalidate(Fbo fb, int colors, int rest) {
        if (canvasDepthPristine && fb == fbos[0]) {
            if (rest != 0) canvasDepthPristine = false; // an explicit discard keeps the usual read diagnostic
            else if ((colors & 1) != 0) rest = 3;
        }
        // First what lived in the open pass only: giving up anything else ends that pass.
        if (inRendering) {
            for (int k = 0; k < MaxColorAttachments; k++) if (((colors >> k) & 1) != 0) GiveUp(Attached(fb.Colors[k]), 3);
            GiveUp(Attached(fb.Depth ?? fb.Stencil), rest);
        }
        for (int k = 0; k < MaxColorAttachments; k++) if (((colors >> k) & 1) != 0) Discard(Attached(fb.Colors[k]), 3);
        if (rest != 0 && Attached(fb.Depth ?? fb.Stencil) is { } d) Discard(d, d.Stencil ? rest : (rest & 1) != 0 ? 3 : 0);
    }
    void GiveUp(GlTexture t, int parts) {
        if (t is not { Transient: true } || parts != 3 && (t.Stencil || (parts & 1) == 0)) return;
        for (int k = 0; k < passColorCount; k++) if (passAttachments[k] is { } a && Attached(a) == t) passGiven |= 1 << k;
        if (passDepthAttachment is { } d && Attached(d) == t) passGiven |= FreshDepth;
        t.Transient = false; t.Img = default; t.View = default; t.AttViews = new(); t.Discarded = true;
    }
    void Discard(GlTexture t, int parts) {
        if (t == null || parts != 3 || t.Img.Handle == 0 || t.External || t.Levels != 1 || t.Layers != 1 || t.D != 1 || t.ViewType != ImageViewType.Type2D || BlockBytes(t.Fmt) != 0) return;
        if (inRendering) EndRendering();
        shared ??= new(g);
        Destroy(t); // the first time memory of its own, later a place in the shared blocks
        t.View = default; t.AttViews = new(); t.Mem = default; t.Discarded = true;
    }
    // A discarded target gets an image again. clear: start as a new image does (colour 0, depth 1); without it the caller writes all of it.
    // inPass: the open pass stays open (WholePasses): nothing it uses lies there.
    void Revive(GlTexture t, bool clear, bool inPass = false) {
        if (!t.Discarded) return;
        if (!inPass || !g.WholePasses) EndRendering();
        // A colour image of one sample is drawn to be read later.
        if (!clear && !inPass && g.WholePasses && UsesTransientTargets && (t.Depth || t.Samples > 1)) {
            transient ??= new(g);
            if (transient.Take(new(t.Fmt, t.W, t.H, t.Samples, default, t.Depth, t.Stencil), t.Serial) is { } e) {
                t.Discarded = false; t.Transient = true; t.Img = e.Image; t.View = e.View; t.AttViews = e.Views; t.DrawnPass = -1; t.Written = -1;
                return;
            }
            UsesTransientTargets = false; // no such memory on this device
        }
        TakePlace(t, clear);
    }
    void TakePlace(GlTexture t, bool clear) {
        var p = shared.Take(new(t.Fmt, t.W, t.H, t.Samples, UsageOf(t.Fmt, t.Samples, false), t.Depth, t.Stencil), t.Serial);
        t.Discarded = false; t.Place = p; t.Img = p.Image; t.View = p.View; t.AttViews = p.Views; t.DrawnPass = -1; t.Written = -1;
        var range = new ImageSubresourceRange(t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        // Everything that used this memory as another image finishes first.
        var before = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.MemoryWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        var to = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.General, Image = t.Img, SubresourceRange = range,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, SrcAccessMask = AccessFlags.MemoryWriteBit, DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        vk.CmdPipelineBarrier(g.Frame, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit, 0, 1, &before, 0, null, 1, &to);
        if (!clear) return;
        if (t.Depth) { var c = new ClearDepthStencilValue(1, 0); vk.CmdClearDepthStencilImage(g.Frame, t.Img, ImageLayout.General, &c, 1, &range); }
        else { var c = new ClearColorValue(0, 0, 0, 0); vk.CmdClearColorImage(g.Frame, t.Img, ImageLayout.General, &c, 1, &range); }
        needBarrier = true; t.Written = barriers;
    }
    // Before a pass: which attachments (a bit per colour, FreshDepth) start cleared by the pass itself.
    int ReviveAttachments(Fbo fb) {
        var depth = Attached(fb.Depth ?? fb.Stencil); bool any = depth is { Discarded: true };
        uint w = depth?.W ?? uint.MaxValue, h = depth?.H ?? uint.MaxValue;
        for (int k = 0; k < MaxColorAttachments; k++)
            if (fb.Colors[k] is { } a && Attached(a) is { } t) { any |= t.Discarded; w = Math.Min(w, Math.Max(1, t.W >> a.Level)); h = Math.Min(h, Math.Max(1, t.H >> a.Level)); }
        if (!any) return 0;
        int fresh = 0;
        if (depth is { Discarded: true }) { bool whole = depth.W == w && depth.H == h; Revive(depth, !whole); if (whole) fresh |= FreshDepth; }
        for (int k = 0; k < MaxColorAttachments; k++)
            if (Attached(fb.Colors[k]) is { Discarded: true } t) { bool whole = t.W == w && t.H == h && ((fb.DrawMask >> k) & 1) != 0; Revive(t, !whole); if (whole) fresh |= 1 << k; }
        return fresh;
    }
    void ReviveSource(Attachment a) {
        if (Attached(a) is not { Discarded: true } t) return;
        if (t != DefaultDepth || !canvasDepthPristine) NoteDiscarded(t, "blitFramebuffer reads");
        Revive(t, true);
    }
    void ReviveTarget(Attachment a) { if (Attached(a) is { Discarded: true } t) Revive(t, t.Stencil, inPass: true); }
    void NoteDiscarded(GlTexture t, string who) {
        string note = $"WEBGL2_DISCARDED_TARGET_READ: {who} the {t.W}x{t.H} {t.Fmt} render target after gl.invalidateFramebuffer gave its contents up and before it was drawn again: undefined in WebGL2, zero here (harmless when the shader does not use the value)";
        if (Unsupported.Add(note)) Console.Error.WriteLine(note);
    }

    void EnsureRendering() {
        if (inRendering && renderFb == drawFb && !passResolved && passGiven == 0) return;
        EndRendering();
        var fb = fbos[drawFb];
        int fresh = shared == null ? 0 : ReviveAttachments(fb);
        foreach (var a in fb.Colors) if (a != null && Attached(a) is { ViewType: ImageViewType.Type3D } volume && volume.Img.Handle != 0) passLayers.Add((volume, Flat(volume, a.Level, a.Layer), a.Level, a.Layer));
        if (needBarrier) FullBarrier();
        if (passLayers.Count > 0) { foreach (var l in passLayers) CopyLayer(l, back: false); FullBarrier(); }
        var d = Resolve(fb.Depth ?? fb.Stencil);
        // GL draws into the intersection of the attached images, drawn into (gl.drawBuffers) or not.
        uint w = uint.MaxValue, h = uint.MaxValue, count = 0; int samples = 0, drawMask = 0; ulong formats = 0; Format first = Format.Undefined;
        if (d.view.Handle != 0) { w = d.w; h = d.h; samples = d.samples; }
        var ca = stackalloc RenderingAttachmentInfo[MaxColorAttachments];
        for (int k = 0; k < MaxColorAttachments; k++) {
            // A gap (NONE, or nothing attached) stays a null view: output k is discarded there.
            ca[k] = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageLayout = ImageLayout.General, LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store };
            var c = Resolve(ColorOf(fb, k));
            if (c.view.Handle == 0) continue;
            w = Math.Min(w, c.w); h = Math.Min(h, c.h);
            if (samples != 0 && samples != c.samples) throw new Exception("framebuffer attachments with different samples (GL: FRAMEBUFFER_INCOMPLETE_MULTISAMPLE)");
            samples = c.samples;
            bool motion = k == MotionShaders.Slot && HasMotion(fb);
            if (motion && samples != 1) { Unsupported.Add("ENGINE_motion: a multisampled target takes no motion"); continue; }
            if (((fb.DrawMask >> k) & 1) == 0 && !motion) continue;
            if (motion && fb.MotionFresh) { ca[k].LoadOp = AttachmentLoadOp.Clear; ca[k].ClearValue = new ClearValue(new ClearColorValue(NoMotion, NoMotion, 0, 0)); fresh |= 1 << k; fb.MotionFresh = false; }
            else
            if (((fresh >> k) & 1) != 0) ca[k].LoadOp = AttachmentLoadOp.Clear; // to 0, as a new image
            ca[k].ImageView = c.view; count = (uint)k + 1; drawMask |= 1 << k; formats |= (ulong)(byte)c.fmt << 8 * k;
            if (first == Format.Undefined) first = c.fmt;
        }
        if (samples == 0) { samples = 1; w = h = 0; }
        if (g.Marking) Mark(passLabel = $"pass fb{drawFb} {w}x{h} s{samples} {(drawMask != 0 ? first : "-")}{(count > 1 ? "x" + System.Numerics.BitOperations.PopCount((uint)drawMask) : "")}/{(d.view.Handle != 0 ? d.fmt : "-")}");
        Passes++;
        if (g.WholePasses) {
            // Begun in ReplayPass, when it is known how the pass starts and ends.
            var formatsOf = stackalloc Format[MaxColorAttachments];
            for (int k = 0; k < MaxColorAttachments; k++) {
                bool drawn = ((drawMask >> k) & 1) != 0;
                passColors[k] = ca[k].ImageView; formatsOf[k] = drawn ? (Format)(byte)(formats >> 8 * k) : Format.Undefined;
                passAttachments[k] = drawn ? ColorOf(fb, k) : null;
                if (drawn) Use(ColorOf(fb, k));
            }
            passColorCount = count; passDepth = d.view; passStencil = d.stencil; passFresh = fresh; passClears = 0; passColorClears = 0; passEmpty = true; passColorTo = passDepthTo = default;
            passDepthAttachment = d.view.Handle != 0 ? fb.Depth ?? fb.Stencil : null; passGiven = 0; passResolved = false;
            Use(fb.Depth ?? fb.Stencil);
            g.OpenPass(count, formatsOf, d.view.Handle != 0 ? d.fmt : Format.Undefined, d.stencil, samples);
        } else {
            var da = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = d.view, ImageLayout = ImageLayout.General, LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store };
            if ((fresh & FreshDepth) != 0) { da.LoadOp = AttachmentLoadOp.Clear; da.ClearValue = new ClearValue(depthStencil: new ClearDepthStencilValue(1, 0)); }
            var ri = new RenderingInfo {
                SType = StructureType.RenderingInfo, RenderArea = new Rect2D(new Offset2D(0, 0), new Extent2D(w, h)), LayerCount = 1,
                ViewMask = ViewMaskFor(drawFb), ColorAttachmentCount = count, PColorAttachments = ca,
                PDepthAttachment = d.view.Handle != 0 ? &da : null, PStencilAttachment = d.view.Handle != 0 && d.stencil ? &da : null
            };
            BeginShadedRendering(&ri);
        }
        renderMotion = HasMotion(fb) && (drawMask & 1 << MotionShaders.Slot) != 0; if (renderMotion && !g.WholePasses) Use(fb.Motion);
        inRendering = true; renderFb = drawFb; renderExtent = new Extent2D(w, h); if (drawFb == 0) canvasDrawn = true;
        renderFlip = drawFb == 0 && DefaultColor.External;
        renderDrawMask = drawMask; renderColorFmts = formats; renderIntegers = 0;
        for (int k = 0; k < count; k++) if (((drawMask >> k) & 1) != 0 && IntegerKind((Format)(byte)(formats >> 8 * k)) != 0) renderIntegers |= 1 << k;
        renderDepthFmt = d.view.Handle != 0 ? d.fmt : Format.Undefined;
        renderSamples = samples;
        boundPipeline = default; ForgetCommandState();
    }
    uint ViewMaskFor(int framebuffer) => framebuffer == 0 && DefaultColor.Layers == 2 ? 3u : 0u;
    int renderIntegers; // of renderDrawMask, those with an integer format
    bool StencilOn => stencilTest && HasStencil(renderDepthFmt) && (renderFb != 0 || canvasStencil);
    // WholePasses: the open pass (its draws are in g.Cmd). Passes numbers the passes, from the first frame on.
    public int Passes; readonly ImageView[] passColors = new ImageView[MaxColorAttachments]; uint passColorCount; int passColorToIndex; ImageView passDepth, passColorTo, passDepthTo; bool passStencil, passEmpty; ImageAspectFlags passClears; int passFresh;
    readonly ClearColorValue[] passClearColors = new ClearColorValue[MaxColorAttachments]; int passColorClears; ClearDepthStencilValue passClearDepth; // passClears: depth and stencil
    // passGiven: attachments (as passFresh) the page gave up while the pass was open. passResolved: the pass is over, and waits for
    // the next command to say what becomes of its attachments.
    readonly Attachment[] passAttachments = new Attachment[MaxColorAttachments]; Attachment passDepthAttachment; int passGiven; bool passResolved;
    // Transient and not given up: its contents are needed after the pass.
    ImageView Keep(Attachment a, ImageView view) {
        if (a == null || Attached(a) is not { Transient: true } t) return view;
        long pass = t.DrawnPass; t.Transient = false;
        TakePlace(t, false); t.DrawnPass = pass;
        return Resolve(a).view;
    }
    void Use(Attachment a) { if (Attached(a) is { } t) t.DrawnPass = Passes; }
    void ReplayPass() {
        var pass = g.ClosePass();
#if ENGINE_ANDROID_DIAGNOSTICS
        g.Uniforms.UploadPending();
#endif
        if (needBarrier) FullBarrier(); // the copies that came while the pass was open
        for (int k = 0; k < passColorCount; k++) if (((passGiven >> k) & 1) == 0) passColors[k] = Keep(passAttachments[k], passColors[k]);
        if ((passGiven & FreshDepth) == 0) passDepth = Keep(passDepthAttachment, passDepth);
        AttachmentLoadOp Load(ImageAspectFlags aspect) => (passClears & aspect) != 0 ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load;
        var ca = stackalloc RenderingAttachmentInfo[MaxColorAttachments];
        for (int k = 0; k < passColorCount; k++) ca[k] = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = passColors[k], ImageLayout = ImageLayout.General, LoadOp = ((passColorClears >> k) & 1) != 0 ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load, StoreOp = ((passGiven >> k) & 1) != 0 ? AttachmentStoreOp.DontCare : AttachmentStoreOp.Store, ClearValue = new ClearValue(passClearColors[k]) };
        for (int k = 0; k < passColorCount; k++) if (((passFresh & ~passColorClears) >> k & 1) != 0) { ca[k].LoadOp = AttachmentLoadOp.Clear; ca[k].ClearValue = default; }
        if (renderMotion) { ref var c = ref ca[MotionShaders.Slot]; c.LoadOp = ((passFresh >> MotionShaders.Slot) & 1) != 0 ? AttachmentLoadOp.Clear : AttachmentLoadOp.Load; c.ClearValue = new ClearValue(new ClearColorValue(NoMotion, NoMotion, 0, 0)); }
        if (passColorTo.Handle != 0) { ref var c = ref ca[passColorToIndex]; c.ResolveMode = ResolveModeFlags.AverageBit; c.ResolveImageView = passColorTo; c.ResolveImageLayout = ImageLayout.General; }
        var da = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = passDepth, ImageLayout = ImageLayout.General, LoadOp = Load(ImageAspectFlags.DepthBit), StoreOp = (passGiven & FreshDepth) != 0 ? AttachmentStoreOp.DontCare : AttachmentStoreOp.Store, ClearValue = new ClearValue(depthStencil: passClearDepth) };
        if (passDepthTo.Handle != 0) { da.ResolveMode = ResolveModeFlags.SampleZeroBit; da.ResolveImageView = passDepthTo; da.ResolveImageLayout = ImageLayout.General; }
        var sa = da; sa.LoadOp = Load(ImageAspectFlags.StencilBit);
        if ((passFresh & FreshDepth) != 0) {
            if (da.LoadOp == AttachmentLoadOp.Load) { da.LoadOp = AttachmentLoadOp.Clear; da.ClearValue = new ClearValue(depthStencil: new ClearDepthStencilValue(1, 0)); }
            if (sa.LoadOp == AttachmentLoadOp.Load) { sa.LoadOp = AttachmentLoadOp.Clear; sa.ClearValue = default; }
        }
        var ri = new RenderingInfo {
            SType = StructureType.RenderingInfo, Flags = RenderingFlags.ContentsSecondaryCommandBuffersBit, RenderArea = new Rect2D(new Offset2D(0, 0), renderExtent), LayerCount = 1,
            ColorAttachmentCount = passColorCount, PColorAttachments = ca,
            PDepthAttachment = passDepth.Handle != 0 ? &da : null, PStencilAttachment = passDepth.Handle != 0 && passStencil ? &sa : null
        };
        vk.CmdBeginRendering(g.Cmd, &ri);
        vk.CmdExecuteCommands(g.Cmd, 1, &pass);
        vk.CmdEndRendering(g.Cmd);
    }
    // J21: the command buffer's state set by the last draw (viewport, scissor, depth bias, blend constants, vertex and index
    // buffers): a draw records only what changed. Forgotten at every render pass start (a frame's first draw included).
    Viewport cmdViewport; Rect2D cmdScissor; float cmdBiasUnits = float.NaN, cmdBiasFactor; float cmdB0, cmdB1, cmdB2, cmdB3;
    readonly ulong[] cmdVb = new ulong[32], cmdVbOff = new ulong[32];
    ulong cmdIb, cmdIbOff; IndexType cmdIbType; bool cmdStateKnown;
    void ForgetCommandState() { cmdStateKnown = false; cmdStencil = 0; Array.Clear(cmdVb); cmdIb = 0; }
    ulong cmdStencil; // reference and masks of both faces; bit 48: set
    Rect2D ScissorRect() {
        if (!scissorTest) return new Rect2D(new Offset2D(0, 0), renderExtent);
        int x0 = Math.Clamp(sx, 0, (int)renderExtent.Width), y0 = Math.Clamp(sy, 0, (int)renderExtent.Height);
        int x1 = Math.Clamp(sx + sw, 0, (int)renderExtent.Width), y1 = Math.Clamp(sy + sh, 0, (int)renderExtent.Height);
        if (renderFlip) (y0, y1) = ((int)renderExtent.Height - y1, (int)renderExtent.Height - y0);
        return new Rect2D(new Offset2D(x0, y0), new Extent2D((uint)Math.Max(0, x1 - x0), (uint)Math.Max(0, y1 - y0)));
    }
    void Clear(int bits) {
        if (drawFb == 0 && (bits & 0x500) != 0) canvasDepthPristine = false;
        EnsureRendering();
        var atts = stackalloc ClearAttachment[MaxColorAttachments + 1]; uint n = 0; bool some = false;
        if ((bits & 0x4000) != 0 && renderDrawMask != 0 && colorMask != 0) {
            some = colorMask != 15 && MaskedColors(-1);
            for (int k = 0; !some && k < MaxColorAttachments; k++)
                if ((((renderDrawMask & ~renderIntegers) >> k) & 1) != 0 && !(renderMotion && k == MotionShaders.Slot)) atts[n++] = new ClearAttachment(ImageAspectFlags.ColorBit, (uint)k, new ClearValue(new ClearColorValue(clearColor[0], clearColor[1], clearColor[2], clearColor[3])));
        }
        var aspect = (ImageAspectFlags)0;
        if ((bits & 0x100) != 0 && depthMask && renderDepthFmt != Format.Undefined) aspect |= ImageAspectFlags.DepthBit;
        if ((bits & 0x400) != 0 && StencilWritten()) aspect |= ImageAspectFlags.StencilBit;
        if (aspect != 0) atts[n++] = new ClearAttachment(aspect, 0, new ClearValue(depthStencil: new ClearDepthStencilValue(clearDepth, (uint)clearStencil)));
        ClearWhole(n, atts, aspect);
        int bitsOfStencil = (bits & 0x400) != 0 ? PartOfStencil() : 0;
        if (some || bitsOfStencil != 0) MaskedClear(some ? colorMask : 0, -1, new(clearColor[0], clearColor[1], clearColor[2], clearColor[3]), bitsOfStencil, clearStencil);
    }
    void ClearWhole(uint n, ClearAttachment* atts, ImageAspectFlags aspect) {
        if (n == 0) return;
        var rect = new ClearRect(ScissorRect(), 0, 1);
        if (rect.Rect.Extent.Width == 0 || rect.Rect.Extent.Height == 0) return;
        if (g.WholePasses) {
            if (StartsCleared(atts, n, rect.Rect)) return;
            passEmpty = false;
        }
        if (g.Marking) Mark("clear " + (aspect != 0 && n > 1 ? "color+depth" : atts[0].AspectMask == ImageAspectFlags.ColorBit ? "color" : "depth") + " in " + passLabel);
        vk.CmdClearAttachments(g.Cmd, n, atts, 1, &rect);
        if (g.Marking) Mark(passLabel + " draws");
        // MoltenVK does not restore all draw state after a clear inside a pass (seen as wrong shadow edges): the next draw starts a new pass.
        if (g.WholePasses) EndRendering();
    }
    // WholePasses: a clear of everything before the first draw is how the pass starts. Else false.
    bool StartsCleared(ClearAttachment* atts, uint n, Rect2D rect) {
        if (!passEmpty || rect.Offset.X != 0 || rect.Offset.Y != 0 || rect.Extent.Width != renderExtent.Width || rect.Extent.Height != renderExtent.Height) return false;
        for (int k = 0; k < n; k++) {
            if (atts[k].AspectMask == ImageAspectFlags.ColorBit) { int c = (int)atts[k].ColorAttachment; passColorClears |= 1 << c; passClearColors[c] = atts[k].ClearValue.Color; continue; }
            passClears |= atts[k].AspectMask;
            if ((atts[k].AspectMask & ImageAspectFlags.DepthBit) != 0) passClearDepth.Depth = atts[k].ClearValue.DepthStencil.Depth;
            if ((atts[k].AspectMask & ImageAspectFlags.StencilBit) != 0) passClearDepth.Stencil = atts[k].ClearValue.DepthStencil.Stencil;
        }
        return true;
    }
    // Whether a clear writes every bit of the stencil buffer (gl.stencilMask of the front face), and which when only some.
    bool StencilWritten() => HasStencil(renderDepthFmt) && (stencil[0].Write & 0xFF) == 0xFF;
    int PartOfStencil() => HasStencil(renderDepthFmt) && (stencil[0].Write & 0xFF) is var mask and not 0xFF ? (int)mask : 0;
    // A clear under a mask is a triangle over the whole target: Vulkan's clears know no masks.
    bool MaskedColors(int only) {
        if (((only < 0 ? renderDrawMask : 1 << only) & renderIntegers) == 0) return true;
        Unsupported.Add("clear of an integer image with partial colorMask"); return false;
    }
    GlProgram maskedClear; readonly Dictionary<(int, int, ulong, int, int, int, int, bool), Pipeline> maskedClears = new();
    // only: one attachment, or -1 for all; stencilMask 0: the stencil stays.
    void MaskedClear(int mask, int only, (float r, float g, float b, float a) color, int stencilMask, int stencilValue) {
        EnsureRendering();
        var sc = ScissorRect(); if (sc.Extent.Width == 0 || sc.Extent.Height == 0) return;
        if (maskedClear == null) {
            var p = new GlProgram { Vs = Module(g, MaskedClearShaders.Vertex), Fs = Module(g, MaskedClearShaders.Fragment) };
            var dsl = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo }; DescriptorSetLayout none; Gpu.Check(vk.CreateDescriptorSetLayout(g.Device, &dsl, null, &none)); p.SetLayout = none;
            var range = new PushConstantRange(ShaderStageFlags.FragmentBit, 0, 16);
            var li = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &none, PushConstantRangeCount = 1, PPushConstantRanges = &range };
            PipelineLayout layout; Gpu.Check(vk.CreatePipelineLayout(g.Device, &li, null, &layout)); p.Layout = layout; maskedClear = p;
        }
        const int replace = 7 | 2 << 3 | 2 << 6 | 2 << 9; int st = stencilMask != 0 ? 1 << 24 | replace | replace << 12 : 0;
        var key = (mask, only, renderColorFmts, renderDrawMask, (int)renderDepthFmt, renderSamples, st, renderMotion);
        if (!maskedClears.TryGetValue(key, out var pipe)) {
            var state = new PipeState(false, 1, 0, 1, 0, 0x8006, 0x8006, false, false, 0x207, false, 0x405, false, mask, false, false, renderColorFmts, renderDrawMask, (int)renderDepthFmt, 4, renderSamples, st);
            maskedClears[key] = pipe = MakePipeline(g, maskedClear, ([], [], []), state, 0, renderExtent, out _, renderMotion, true, only); PipelinesCreated++;
        }
        var cmd = g.Cmd; passEmpty = false; Mark("masked clear");
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, pipe);
        var viewport = new Viewport(0, 0, renderExtent.Width, renderExtent.Height, 0, 1); vk.CmdSetViewport(cmd, 0, 1, &viewport); vk.CmdSetScissor(cmd, 0, 1, &sc);
        var zero = stackalloc float[4] { 0, 0, 0, 0 }; vk.CmdSetDepthBias(cmd, 0, 0, 0); vk.CmdSetBlendConstants(cmd, zero);
        if (st != 0) {
            vk.CmdSetStencilReference(cmd, StencilFaceFlags.FaceFrontAndBack, (uint)stencilValue & 0xFF); vk.CmdSetStencilCompareMask(cmd, StencilFaceFlags.FaceFrontAndBack, 0xFF);
            vk.CmdSetStencilWriteMask(cmd, StencilFaceFlags.FaceFrontAndBack, (uint)stencilMask);
        }
        vk.CmdPushConstants(cmd, maskedClear.Layout, ShaderStageFlags.FragmentBit, 0, 16, &color);
        vk.CmdDraw(cmd, 3, 1, 0, 0);
        boundPipeline = default; ForgetCommandState();
        if (g.Marking) Mark(passLabel + " draws");
    }
    void DisposeMaskedClear() {
        foreach (var p in maskedClears.Values) vk.DestroyPipeline(g.Device, p, null);
        if (maskedClear != null) DestroyProgramObjects(g, maskedClear);
    }
    // gl.clearBufferfv/iv/uiv/fi: one attachment, or depth and stencil together. type: 0 float, 1 int, 2 uint words.
    void ClearBuffer(int kind, int index, int type, ReadOnlySpan<int> v) {
        if (drawFb == 0 && kind != 0x1800) canvasDepthPristine = false;
        static float F(int bits) => BitConverter.Int32BitsToSingle(bits);
        EnsureRendering();
        ClearAttachment att;
        if (kind == 0x1800) {
            if (((renderDrawMask >> index) & 1) == 0 || colorMask == 0) return;
            if (colorMask != 15 && type == 0 && MaskedColors(index)) { MaskedClear(colorMask, index, (F(v[0]), F(v[1]), F(v[2]), F(v[3])), 0, 0); return; }
            if (colorMask != 15) Unsupported.Add("clear of an integer image with partial colorMask");
            var c = new ClearColorValue(); for (int k = 0; k < 4; k++) (&c.Int32_0)[k] = v[k];
            att = new ClearAttachment(ImageAspectFlags.ColorBit, (uint)index, new ClearValue(c));
        } else {
            var aspect = (ImageAspectFlags)0;
            if (kind != 0x1802 && depthMask && renderDepthFmt != Format.Undefined) aspect |= ImageAspectFlags.DepthBit;
            if (kind != 0x1801 && StencilWritten()) aspect |= ImageAspectFlags.StencilBit;
            int some = kind != 0x1801 ? PartOfStencil() : 0, value = kind == 0x1802 ? v[0] : v.Length > 1 ? v[1] : 0;
            if (some != 0) { if (aspect != 0) { var depth = new ClearAttachment(aspect, 0, new ClearValue(depthStencil: new ClearDepthStencilValue(F(v[0]), 0))); ClearWhole(1, &depth, aspect); } MaskedClear(0, -1, default, some, value); return; }
            if (aspect == 0) return;
            att = new ClearAttachment(aspect, 0, new ClearValue(depthStencil: new ClearDepthStencilValue(kind == 0x1802 ? 0 : BitConverter.Int32BitsToSingle(v[0]), (uint)(kind == 0x1802 ? v[0] : v[1]))));
        }
        var rect = new ClearRect(ScissorRect(), 0, 1);
        if (rect.Rect.Extent.Width == 0 || rect.Rect.Extent.Height == 0) return;
        if (g.WholePasses && StartsCleared(&att, 1, rect.Rect)) return; // three.js clears each attachment of a render target with a call of its own
        passEmpty = false;
        vk.CmdClearAttachments(g.Cmd, 1, &att, 1, &rect);
        if (g.WholePasses) EndRendering(); // as in Clear
    }
    // ENGINE_compute. Every dispatch waits for what was recorded before it and is waited for by what follows (the backend's full
    // barriers), so a page needs no memoryBarrier of its own.
    public int Dispatches;
    void Dispatch(uint x, uint y, uint z) {
        var p = program;
        if (p == null || !p.Ok || !p.IsCompute) throw new Exception("dispatchCompute without a linked compute program");
        if (x == 0 || y == 0 || z == 0) return;
        EndRendering();
        foreach (var b in p.Storage) if (b.Written) KeepForMotion(buffers.GetValueOrDefault(storagePoints[b.Point].id));
        if (needBarrier) FullBarrier();
        if (g.Marking) Mark($"dispatch p{p.Id} {x}x{y}x{z}");
        g.Uniforms.Reserve(UniformNeed(p));
        if (p.Epoch != g.Generation) { p.VsDirty = true; p.Epoch = g.Generation; }
        if (p.Parts?.Compute is { } made) made.Run();
        if (p.ComputePipe.Handle == 0 || !p.ComputeUsed) {
            p.ComputeUsed = true;
            // The app's own list of pipelines, as in GetPipeline.
            string name = p.PackageName != null ? PipelineList.ComputeName(p.PackageName) : null;
            if (name != null) PipelineNames?.Add(name);
            if (p.ComputePipe.Handle == 0 && name != null && Prepared != null) p.ComputePipe = Prepared.Take(name, 0);
            if (p.ComputePipe.Handle == 0) p.ComputePipe = MakeComputePipeline(g, p, true);
            PipelinesCreated++;
        }
        vk.CmdBindPipeline(g.Cmd, PipelineBindPoint.Compute, p.ComputePipe);
        if (!BindResources(p, PipelineBindPoint.Compute)) return;
        vk.CmdDispatch(g.Cmd, x, y, z);
        needBarrier = true; Dispatches++;
        if (g.WholePasses) FullBarrier(); // BeforeWrite only knows uploads
    }
    /// <summary>Any thread. counted: the render thread's own time.</summary>
    internal static Pipeline MakeComputePipeline(Gpu g, GlProgram p, bool counted) {
        var ci = new ComputePipelineCreateInfo { SType = StructureType.ComputePipelineCreateInfo, Layout = p.Layout,
            Stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = p.Vs, PName = (byte*)Main } };
        return g.CreateComputePipeline(&ci, counted);
    }
    ulong UniformNeed(GlProgram p) {
        ulong align = Math.Max(16, g.Props.Limits.MinUniformBufferOffsetAlignment);
        ulong need = 16UL * 16 + (ulong)(p.VsData?.Length ?? 0) + (ulong)(p.FsData?.Length ?? 0) + 4 * align;
        if (p.MotionOf != null) need += (ulong)(p.VsData?.Length ?? 0) + align;
        foreach (var b in p.Blocks) if (buffers.GetValueOrDefault(uniformPoints[b.Point].id)?.Shadow is { } bytes) need += (ulong)bytes.Length + align;
        return need;
    }
    static Format AttrFormat(int type, int size, bool norm, bool integer) {
        int s = size - 1;
        Format Pick(Format a, Format b, Format c, Format d) => s switch { 0 => a, 1 => b, 2 => c, _ => d };
        return type switch {
            0x1406 => Pick(Format.R32Sfloat, Format.R32G32Sfloat, Format.R32G32B32Sfloat, Format.R32G32B32A32Sfloat),
            0x140B => Pick(Format.R16Sfloat, Format.R16G16Sfloat, Format.R16G16B16Sfloat, Format.R16G16B16A16Sfloat),
            0x1401 => integer ? Pick(Format.R8Uint, Format.R8G8Uint, Format.R8G8B8Uint, Format.R8G8B8A8Uint) : norm ? Pick(Format.R8Unorm, Format.R8G8Unorm, Format.R8G8B8Unorm, Format.R8G8B8A8Unorm) : Pick(Format.R8Uscaled, Format.R8G8Uscaled, Format.R8G8B8Uscaled, Format.R8G8B8A8Uscaled),
            0x1400 => integer ? Pick(Format.R8Sint, Format.R8G8Sint, Format.R8G8B8Sint, Format.R8G8B8A8Sint) : norm ? Pick(Format.R8SNorm, Format.R8G8SNorm, Format.R8G8B8SNorm, Format.R8G8B8A8SNorm) : Pick(Format.R8Sscaled, Format.R8G8Sscaled, Format.R8G8B8Sscaled, Format.R8G8B8A8Sscaled),
            0x1403 => integer ? Pick(Format.R16Uint, Format.R16G16Uint, Format.R16G16B16Uint, Format.R16G16B16A16Uint) : norm ? Pick(Format.R16Unorm, Format.R16G16Unorm, Format.R16G16B16Unorm, Format.R16G16B16A16Unorm) : Pick(Format.R16Uscaled, Format.R16G16Uscaled, Format.R16G16B16Uscaled, Format.R16G16B16A16Uscaled),
            0x1402 => integer ? Pick(Format.R16Sint, Format.R16G16Sint, Format.R16G16B16Sint, Format.R16G16B16A16Sint) : norm ? Pick(Format.R16SNorm, Format.R16G16SNorm, Format.R16G16B16SNorm, Format.R16G16B16A16SNorm) : Pick(Format.R16Sscaled, Format.R16G16Sscaled, Format.R16G16B16Sscaled, Format.R16G16B16A16Sscaled),
            0x1405 => Pick(Format.R32Uint, Format.R32G32Uint, Format.R32G32B32Uint, Format.R32G32B32A32Uint),
            0x1404 => Pick(Format.R32Sint, Format.R32G32Sint, Format.R32G32B32Sint, Format.R32G32B32A32Sint),
            _ => throw new Exception("vertex attribute type 0x" + type.ToString("X")),
        };
    }
    static int TypeSize(int type) => type switch { 0x1400 or 0x1401 => 1, 0x1402 or 0x1403 or 0x140B => 2, _ => 4 };
    int VertexLayout(GlProgram p) {
        if (vao.CacheProgram == p.Serial && vao.CacheVersion == vao.Version) return vao.CacheLayout;
        var sbKey = new StringBuilder();
        var bs = new List<VertexInputBindingDescription>(); var at = new List<VertexInputAttributeDescription>(); var ds = new List<VertexInputBindingDivisorDescription>();
        foreach (var inp in p.Inputs)
            for (int k = 0; k < inp.Locations; k++) {
                int loc = inp.Location + k; var a = vao.A[loc & 15]; // from 16 on: the last frame's
                if (a.Enabled) {
                    var fmt = AttrFormat(a.Type, a.Size, a.Norm, a.Integer);
                    int stride = a.Stride != 0 ? a.Stride : a.Size * TypeSize(a.Type);
                    bs.Add(new VertexInputBindingDescription((uint)loc, (uint)stride, a.Divisor > 0 ? VertexInputRate.Instance : VertexInputRate.Vertex));
                    at.Add(new VertexInputAttributeDescription((uint)loc, (uint)loc, fmt, 0));
                    if (a.Divisor > 1) { if (g.Divisors) ds.Add(new((uint)loc, (uint)a.Divisor)); else Unsupported.Add("vertexAttribDivisor > 1 on this device"); }
                    sbKey.Append(loc).Append(':').Append((int)fmt).Append(':').Append(stride).Append(':').Append(a.Divisor).Append(';');
                } else {
                    bs.Add(new VertexInputBindingDescription((uint)loc, 0, VertexInputRate.Vertex));
                    at.Add(new VertexInputAttributeDescription((uint)loc, (uint)loc, Format.R32G32B32A32Sfloat, 0));
                    sbKey.Append(loc).Append(":g;");
                }
            }
        var key = sbKey.ToString();
        if (!layoutIds.TryGetValue(key, out int id)) { id = layouts.Count; layouts.Add((bs.ToArray(), at.ToArray(), ds.ToArray())); layoutNames.Add(key); layoutIds[key] = id; }
        vao.CacheProgram = p.Serial; vao.CacheVersion = vao.Version; vao.CacheLayout = id;
        return id;
    }
    readonly List<string> layoutNames = new();
    /// <summary>The vertex layout from the name <see cref="VertexLayout"/> gives it.</summary>
    internal static (VertexInputBindingDescription[], VertexInputAttributeDescription[], VertexInputBindingDivisorDescription[]) ParseLayout(string name, bool divisors) {
        var bs = new List<VertexInputBindingDescription>(); var at = new List<VertexInputAttributeDescription>(); var ds = new List<VertexInputBindingDivisorDescription>();
        foreach (string item in name.Split(';', StringSplitOptions.RemoveEmptyEntries)) {
            var v = item.Split(':'); uint loc = uint.Parse(v[0]); bool off = v[1] == "g";
            bs.Add(new VertexInputBindingDescription(loc, off ? 0 : uint.Parse(v[2]), !off && int.Parse(v[3]) > 0 ? VertexInputRate.Instance : VertexInputRate.Vertex));
            if (divisors && !off && uint.Parse(v[3]) > 1) ds.Add(new(loc, uint.Parse(v[3])));
            at.Add(new VertexInputAttributeDescription(loc, loc, off ? Format.R32G32B32A32Sfloat : (Format)int.Parse(v[1]), 0));
        }
        return (bs.ToArray(), at.ToArray(), ds.ToArray());
    }
    static BlendFactor Factor(int f) => f switch {
        0 => BlendFactor.Zero, 1 => BlendFactor.One, 0x300 => BlendFactor.SrcColor, 0x301 => BlendFactor.OneMinusSrcColor, 0x302 => BlendFactor.SrcAlpha,
        0x303 => BlendFactor.OneMinusSrcAlpha, 0x304 => BlendFactor.DstAlpha, 0x305 => BlendFactor.OneMinusDstAlpha, 0x306 => BlendFactor.DstColor,
        0x307 => BlendFactor.OneMinusDstColor, 0x308 => BlendFactor.SrcAlphaSaturate, 0x8001 => BlendFactor.ConstantColor, 0x8002 => BlendFactor.OneMinusConstantColor,
        0x8003 => BlendFactor.ConstantAlpha, 0x8004 => BlendFactor.OneMinusConstantAlpha, _ => throw new Exception("blend factor 0x" + f.ToString("X"))
    };
    static BlendOp Eq(int e) => e switch { 0x8006 => BlendOp.Add, 0x800A => BlendOp.Subtract, 0x800B => BlendOp.ReverseSubtract, 0x8007 => BlendOp.Min, 0x8008 => BlendOp.Max, _ => throw new Exception("blend eq") };
    static PrimitiveTopology Topology(int m) => m switch {
        0 => PrimitiveTopology.PointList, 1 => PrimitiveTopology.LineList, 3 => PrimitiveTopology.LineStrip, 4 => PrimitiveTopology.TriangleList,
        5 => PrimitiveTopology.TriangleStrip, 6 => PrimitiveTopology.TriangleFan, _ => throw new Exception("draw mode " + m)
    };
    // Function and operations of both faces, 12 bits each, and a bit that says so.
    int StencilBits() {
        static int O(int op) => op switch { 0x1E00 => 0, 0 => 1, 0x1E01 => 2, 0x1E02 => 3, 0x1E03 => 4, 0x150A => 5, 0x8507 => 6, 0x8508 => 7, _ => 0 };
        static int Face(StencilFace f) => (f.Func & 7) | O(f.Fail) << 3 | O(f.DepthFail) << 6 | O(f.Pass) << 9;
        return 1 << 24 | Face(stencil[0]) | Face(stencil[1]) << 12;
    }
    static StencilOpState StencilState(int bits) => new() { CompareOp = (CompareOp)(bits & 7), FailOp = (StencilOp)(bits >> 3 & 7), DepthFailOp = (StencilOp)(bits >> 6 & 7), PassOp = (StencilOp)(bits >> 9 & 7) };
    Pipeline GetPipeline(GlProgram p, int layout, int mode) {
        static int FI(int f) => f switch { 0 => 0, 1 => 1, >= 0x300 and <= 0x308 => 2 + f - 0x300, >= 0x8001 and <= 0x8004 => 11 + f - 0x8001, _ => 15 };
        static int EI(int e) => e switch { 0x8006 => 0, 0x800A => 1, 0x800B => 2, 0x8007 => 3, _ => 4 };
        int blendBits = blend ? 1 | FI(srcRgb) << 1 | FI(dstRgb) << 5 | FI(srcA) << 9 | FI(dstA) << 13 | EI(eqRgb) << 17 | EI(eqA) << 20 : 0;
        int st = StencilOn ? StencilBits() : 0;
        if (mode == 2) mode = 3; // a line loop is a strip that ends where it began (Draw)
        int dr = (depthTest ? 1 : 0) | (depthMask ? 2 : 0) | (depthFunc & 7) << 2 | (cull ? (cullMode == 0x404 ? 1 : cullMode == 0x405 ? 2 : 3) : 0) << 5
                 | (FrontFaceCw ? 0 : 1) << 7 | colorMask << 8 | (polyOffset ? 1 : 0) << 12 | (alphaToCoverage && renderSamples > 1 ? 1 : 0) << 13;
        var key = new PipeKey(p.Serial, layout, blendBits, st, dr, renderColorFmts, (int)renderDepthFmt, mode, renderSamples, p.MotionOf != null ? (int)(renderExtent.Width << 16 | renderExtent.Height) : renderFlip && p.FsFlip.Handle != 0 ? (int)renderExtent.Height : 0, ViewMaskFor(renderFb), ShadingFor(renderFb));
        if (pipelines.TryGetValue(key, out var pipe)) return pipe;
        var state = new PipeState(blend, srcRgb, dstRgb, srcA, dstA, eqRgb, eqA, depthTest, depthMask, depthFunc, cull, cullMode, FrontFaceCw, colorMask, polyOffset, alphaToCoverage, renderColorFmts, renderDrawMask, (int)renderDepthFmt, mode, renderSamples, st);
        // The app's own list of pipelines, being made since its start (PipelineList).
        string name = key.ViewMask == 0 && key.Shading == 0 && p.PackageName != null && !renderMotion ? PipelineList.Name(p.PackageName, layoutNames[layout], state, key.FlipHeight != 0) : null;
        if (name != null) PipelineNames?.Add(name);
        if (name != null && Prepared != null) pipe = Prepared.Take(name, key.FlipHeight);
        bool flipped = pipe.Handle != 0 && key.FlipHeight != 0;
        if (pipe.Handle == 0 && key.ViewMask == 0 && key.Shading == 0 && !renderMotion && p.Parts is { Libraries: true }) { pipe = LinkParts(p, key, layouts[layout], state); flipped = key.FlipHeight != 0; }
        if (pipe.Handle == 0) pipe = MakePipeline(g, p, layouts[layout], state, p.MotionOf == null ? key.FlipHeight : 0, renderExtent, out flipped, renderMotion, true, viewMask: key.ViewMask, shadingKind: key.Shading);
        if (flipped) FlippedPipelines++;
        pipelines[key] = pipe; PipelinesCreated++;
        return pipe;
    }
    /// <summary>The pipelines made before they are needed; the names of those needed, in order, for a list of them.</summary>
    public PipelineList Prepared; public List<string> PipelineNames;
    /// <summary>Any thread. flip: the height of the engine output for the stage that draws straight into it, else 0; counted: the render thread's own time.</summary>
    internal static Pipeline MakePipeline(Gpu g, GlProgram p, (VertexInputBindingDescription[] b, VertexInputAttributeDescription[] a, VertexInputBindingDivisorDescription[] d) inputs, PipeState s, int flip, Extent2D size0, out bool flipped, bool motion = false, bool counted = false, int only = -1, ProgramParts parts = null, uint viewMask = 0, byte shadingKind = 0) {
        flipped = false; var depth = (Format)s.DepthFmt; var (bs, at, ds0) = inputs;
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = p.Vs, PName = (byte*)Main };
        stages[1] = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = p.Fs, PName = (byte*)Main };
        float flipHeight = flip;
        var flipEntry = new SpecializationMapEntry(7, 0, 4);
        var flipSpec = new SpecializationInfo(1, &flipEntry, 4, &flipHeight);
        // A motion program computes where the pixel is from the size of the target.
        var sizeEntries = stackalloc SpecializationMapEntry[2] { new(8, 0, 4), new(9, 4, 4) }; var size = stackalloc float[2] { size0.Width, size0.Height };
        var sizeSpec = new SpecializationInfo(2, sizeEntries, 8, size);
        if (p.MotionOf != null) stages[1].PSpecializationInfo = &sizeSpec;
        else if (flip != 0) { stages[1].Module = p.FsFlip; stages[1].PSpecializationInfo = &flipSpec; flipped = true; }
        fixed (VertexInputBindingDescription* pb = bs) fixed (VertexInputAttributeDescription* pa = at) fixed (VertexInputBindingDivisorDescription* pd = ds0) {
            var divisors = new PipelineVertexInputDivisorStateCreateInfo { SType = (StructureType)1000190001, VertexBindingDivisorCount = (uint)ds0.Length, PVertexBindingDivisors = pd };
            var vi = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo, PNext = ds0.Length > 0 ? &divisors : null, VertexBindingDescriptionCount = (uint)bs.Length, PVertexBindingDescriptions = pb, VertexAttributeDescriptionCount = (uint)at.Length, PVertexAttributeDescriptions = pa };
            var ia = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = Topology(s.Mode), PrimitiveRestartEnable = s.Mode is 3 or 5 or 6 }; // as WebGL2 always does for strips and fans
            var clip = new PipelineViewportDepthClipControlCreateInfoEXT { SType = StructureType.PipelineViewportDepthClipControlCreateInfoExt, NegativeOneToOne = true };
            var vp = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1, PNext = g.ClipControl ? &clip : null };
            var rs = new PipelineRasterizationStateCreateInfo {
                SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill, LineWidth = 1, DepthBiasEnable = s.PolyOffset,
                CullMode = !s.Cull ? CullModeFlags.None : s.CullMode == 0x404 ? CullModeFlags.FrontBit : s.CullMode == 0x405 ? CullModeFlags.BackBit : CullModeFlags.FrontAndBack,
                // GL window y == framebuffer y (no flip), so GL's CCW is Vulkan's clockwise; the flipped engine output inverts it.
                FrontFace = s.FrontFaceCw ? FrontFace.Clockwise : FrontFace.CounterClockwise
            };
            // GL: alpha to coverage only acts on a multisampled framebuffer (with one sample it has no effect).
            var msaa = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = (SampleCountFlags)s.Samples, AlphaToCoverageEnable = s.AlphaToCoverage && s.Samples > 1 };
            var ds = new PipelineDepthStencilStateCreateInfo { SType = StructureType.PipelineDepthStencilStateCreateInfo, DepthTestEnable = s.DepthTest, DepthWriteEnable = s.DepthTest && s.DepthMask, DepthCompareOp = (CompareOp)(s.DepthFunc - 0x200),
                StencilTestEnable = s.Stencil != 0, Front = StencilState(s.Stencil), Back = StencilState(s.Stencil >> 12) }; // reference and masks: at the draw
            // GL has one blend state and one colour mask for all draw buffers.
            var blendState = new PipelineColorBlendAttachmentState {
                BlendEnable = s.Blend, SrcColorBlendFactor = s.Blend ? Factor(s.SrcRgb) : BlendFactor.One, DstColorBlendFactor = s.Blend ? Factor(s.DstRgb) : BlendFactor.Zero, ColorBlendOp = Eq(s.EqRgb),
                SrcAlphaBlendFactor = s.Blend ? Factor(s.SrcA) : BlendFactor.One, DstAlphaBlendFactor = s.Blend ? Factor(s.DstA) : BlendFactor.Zero, AlphaBlendOp = Eq(s.EqA),
                ColorWriteMask = (ColorComponentFlags)s.ColorMask
            };
            uint colors = 32u - (uint)System.Numerics.BitOperations.LeadingZeroCount((uint)s.DrawMask);
            var cba = stackalloc PipelineColorBlendAttachmentState[MaxColorAttachments]; var cf = stackalloc Format[MaxColorAttachments];
            for (int k = 0; k < colors; k++) { cba[k] = blendState; cf[k] = (Format)(byte)(s.ColorFmts >> 8 * k); if (IntegerKind(cf[k]) != 0) cba[k].BlendEnable = false; }
            if (only >= 0) for (int k = 0; k < colors; k++) if (k != only) cba[k].ColorWriteMask = 0;
            if (motion) cba[MotionShaders.Slot] = new() { ColorWriteMask = p.MotionOf != null ? ColorComponentFlags.RBit | ColorComponentFlags.GBit : 0 };
            var cb = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = colors, PAttachments = cba };
            var dyn = stackalloc DynamicState[] { DynamicState.Viewport, DynamicState.Scissor, DynamicState.DepthBias, DynamicState.BlendConstants, DynamicState.StencilCompareMask, DynamicState.StencilWriteMask, DynamicState.StencilReference };
            var dy = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = s.Stencil != 0 ? 7u : 4u, PDynamicStates = dyn };
            var rinfo = new PipelineRenderingCreateInfo {
                SType = StructureType.PipelineRenderingCreateInfo, ViewMask = viewMask, ColorAttachmentCount = colors, PColorAttachmentFormats = cf,
                DepthAttachmentFormat = depth, StencilAttachmentFormat = HasStencil(depth) ? depth : Format.Undefined
            };
            var ci = new GraphicsPipelineCreateInfo {
                SType = StructureType.GraphicsPipelineCreateInfo, PNext = &rinfo, StageCount = 2, PStages = stages, PVertexInputState = &vi, PInputAssemblyState = &ia,
                PViewportState = &vp, PRasterizationState = &rs, PMultisampleState = &msaa, PDepthStencilState = &ds, PColorBlendState = &cb, PDynamicState = &dy, Layout = p.Layout
            };
            var rate = new PipelineFragmentShadingRateStateCreateInfoKHR();
            if (shadingKind == 1) {
                ci.Flags |= PipelineCreateFlags.CreateRenderingFragmentShadingRateAttachmentBitKhr;
                rate.SType = StructureType.PipelineFragmentShadingRateStateCreateInfoKhr;
                rate.FragmentSize = new(1, 1);
                rate.CombinerOps.Element0 = FragmentShadingRateCombinerOpKHR.KeepKhr;
                rate.CombinerOps.Element1 = FragmentShadingRateCombinerOpKHR.ReplaceKhr;
                rinfo.PNext = &rate;
            }
            if (shadingKind == 2) ci.Flags |= PipelineCreateFlags.CreateRenderingFragmentDensityMapAttachmentBitExt;
            if (parts != null) return Linked(g, parts, &ci, flip);
            return g.CreatePipeline(&ci, counted);
        }
    }

    // ---------------- pipelines in parts (ProgramParts) ----------------
    // The state that the shaders' parts must not depend on is set at the draw: what the pipeline was made for, by its handle.
    readonly Dictionary<ulong, PipeState> drawnState = new();
    readonly System.Collections.Concurrent.ConcurrentQueue<(GlProgram Program, PipeKey Key, Pipeline Was, Pipeline Now)> optimized = new();
    static readonly DynamicState[] PartStates = [ DynamicState.Viewport, DynamicState.Scissor, DynamicState.DepthBias, DynamicState.BlendConstants, DynamicState.StencilCompareMask, DynamicState.StencilWriteMask, DynamicState.StencilReference,
        DynamicState.CullMode, DynamicState.FrontFace, DynamicState.DepthBiasEnable, DynamicState.DepthTestEnable, DynamicState.DepthWriteEnable, DynamicState.DepthCompareOp, DynamicState.StencilTestEnable, DynamicState.StencilOp ];
    void SetDrawnState(CommandBuffer cmd, in PipeState s) {
        vk.CmdSetCullMode(cmd, Culled(s)); vk.CmdSetFrontFace(cmd, s.FrontFaceCw ? FrontFace.Clockwise : FrontFace.CounterClockwise); vk.CmdSetDepthBiasEnable(cmd, s.PolyOffset);
        vk.CmdSetDepthTestEnable(cmd, s.DepthTest); vk.CmdSetDepthWriteEnable(cmd, s.DepthTest && s.DepthMask); vk.CmdSetDepthCompareOp(cmd, (CompareOp)(s.DepthFunc - 0x200));
        vk.CmdSetStencilTestEnable(cmd, s.Stencil != 0);
        var a = StencilState(s.Stencil); var b = StencilState(s.Stencil >> 12);
        vk.CmdSetStencilOp(cmd, StencilFaceFlags.FaceFrontBit, a.FailOp, a.PassOp, a.DepthFailOp, a.CompareOp); vk.CmdSetStencilOp(cmd, StencilFaceFlags.FaceBackBit, b.FailOp, b.PassOp, b.DepthFailOp, b.CompareOp);
    }
    static CullModeFlags Culled(in PipeState s) => !s.Cull ? CullModeFlags.None : s.CullMode == 0x404 ? CullModeFlags.FrontBit : s.CullMode == 0x405 ? CullModeFlags.BackBit : CullModeFlags.FrontAndBack;
    const PipelineCreateFlags PartFlags = PipelineCreateFlags.CreateLibraryBitKhr | PipelineCreateFlags.CreateRetainLinkTimeOptimizationInfoBitExt;
    /// <summary>Any thread: the vertex or the fragment stage, compiled for every state it can be drawn with.</summary>
    internal static Pipeline MakePart(Gpu g, GlProgram p, bool vertex, int flip) {
        float flipHeight = flip; var flipEntry = new SpecializationMapEntry(7, 0, 4); var flipSpec = new SpecializationInfo(1, &flipEntry, 4, &flipHeight);
        var stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = vertex ? ShaderStageFlags.VertexBit : ShaderStageFlags.FragmentBit, Module = vertex ? p.Vs : flip != 0 ? p.FsFlip : p.Fs, PName = (byte*)Main, PSpecializationInfo = flip != 0 ? &flipSpec : null };
        var clip = new PipelineViewportDepthClipControlCreateInfoEXT { SType = StructureType.PipelineViewportDepthClipControlCreateInfoExt, NegativeOneToOne = true };
        var vp = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1, PNext = g.ClipControl ? &clip : null };
        var rs = new PipelineRasterizationStateCreateInfo { SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill, LineWidth = 1 };
        var ds = new PipelineDepthStencilStateCreateInfo { SType = StructureType.PipelineDepthStencilStateCreateInfo };
        var rendering = new PipelineRenderingCreateInfo { SType = StructureType.PipelineRenderingCreateInfo };
        var library = new GraphicsPipelineLibraryCreateInfoEXT { SType = StructureType.GraphicsPipelineLibraryCreateInfoExt, PNext = &rendering, Flags = vertex ? GraphicsPipelineLibraryFlagsEXT.PreRasterizationShadersBitExt : GraphicsPipelineLibraryFlagsEXT.FragmentShaderBitExt };
        fixed (DynamicState* states = PartStates) {
            var dy = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = (uint)PartStates.Length, PDynamicStates = states };
            var ci = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, PNext = &library, Flags = PartFlags, StageCount = 1, PStages = &stage, PDynamicState = &dy, Layout = p.Layout };
            if (vertex) { ci.PViewportState = &vp; ci.PRasterizationState = &rs; } else ci.PDepthStencilState = &ds;
            Interlocked.Increment(ref g.PartsMade);
            return g.CreatePipeline(&ci, false);
        }
    }
    // Render thread. The vertex input and the output of the whole description, and the two shader parts.
    static Pipeline Linked(Gpu g, ProgramParts parts, GraphicsPipelineCreateInfo* whole, int flip) {
        var (vertex, fragment) = parts.Take(flip);
        fixed (DynamicState* states = PartStates) {
            var dy = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = (uint)PartStates.Length, PDynamicStates = states };
            var library = new GraphicsPipelineLibraryCreateInfoEXT { SType = StructureType.GraphicsPipelineLibraryCreateInfoExt, Flags = GraphicsPipelineLibraryFlagsEXT.VertexInputInterfaceBitExt };
            var ci = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, PNext = &library, Flags = PartFlags, PVertexInputState = whole->PVertexInputState, PInputAssemblyState = whole->PInputAssemblyState, PDynamicState = &dy };
            var input = g.CreatePipeline(&ci); parts.Keep(input);
            library.Flags = GraphicsPipelineLibraryFlagsEXT.FragmentOutputInterfaceBitExt; library.PNext = whole->PNext;
            ci = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, PNext = &library, Flags = PartFlags, PMultisampleState = whole->PMultisampleState, PColorBlendState = whole->PColorBlendState, PDynamicState = &dy };
            var output = g.CreatePipeline(&ci); parts.Keep(output);
            var made = LinkAll(g, whole->Layout, input, vertex, fragment, output, false);
            linkedFrom = (whole->Layout, input, vertex, fragment, output);
            return made;
        }
    }
    [ThreadStatic] static (PipelineLayout Layout, Pipeline Input, Pipeline Vertex, Pipeline Fragment, Pipeline Output) linkedFrom;
    static Pipeline LinkAll(Gpu g, PipelineLayout layout, Pipeline input, Pipeline vertex, Pipeline fragment, Pipeline output, bool optimize) {
        var four = stackalloc Pipeline[] { input, vertex, fragment, output };
        var from = new PipelineLibraryCreateInfoKHR { SType = StructureType.PipelineLibraryCreateInfoKhr, LibraryCount = 4, PLibraries = four };
        var ci = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, PNext = &from, Layout = layout, Flags = optimize ? PipelineCreateFlags.CreateLinkTimeOptimizationBitExt : 0 };
        return g.CreatePipeline(&ci, !optimize);
    }
    Pipeline LinkParts(GlProgram p, PipeKey key, (VertexInputBindingDescription[] b, VertexInputAttributeDescription[] a, VertexInputBindingDivisorDescription[] d) inputs, PipeState state) {
        var pipe = MakePipeline(g, p, inputs, state, key.FlipHeight, default, out _, parts: p.Parts);
        var (layout, input, vertex, fragment, output) = linkedFrom;
        drawnState[pipe.Handle] = state; g.PartsLinked++;
        var gpu = g; var ready = optimized;
        p.Parts.Optimize(() => LinkAll(gpu, layout, input, vertex, fragment, output, true), now => ready.Enqueue((p, key, pipe, now)));
        return pipe;
    }
    /// <summary>Render thread, at the start of a frame: the optimized pipelines take the place of those put together at the draw.</summary>
    public void TakeOptimized() {
        while (optimized.TryDequeue(out var o)) {
            if (!pipelines.TryGetValue(o.Key, out var was) || was.Handle != o.Was.Handle) continue; // the program is gone: its parts destroy it
            o.Program.Parts.GiveUp(o.Now); pipelines[o.Key] = o.Now; g.PartsOptimized++;
            drawnState.Remove(was.Handle, out var state); drawnState[o.Now.Handle] = state;
            g.Later(() => vk.DestroyPipeline(g.Device, was, null));
        }
    }
    void Draw(int mode, int first, int count, int type, bool indexed, int instances) {
        if (drawFb == 0 && (depthTest && depthMask || stencilTest && canvasStencil)) canvasDepthPristine = false;
        var p = program;
        if (p == null || !p.Ok || p.IsCompute || count <= 0 || instances <= 0) return;
        VkBuffer loop = default; if (mode == 2) { if (count < 2 || indexed && !LoopIndices(first, count, type, out loop)) return; }
        EnsureRendering();
        // WebGL2: every draw buffer that is written needs an output of its type in the fragment shader; the draw is an error otherwise.
        if (colorMask != 0 && ((renderMotion ? renderDrawMask & ~(1 << MotionShaders.Slot) : renderDrawMask) & (~p.FsOutputs | p.FsNotFloat ^ renderIntegers)) != 0) { RejectOutputs(p); return; }
        if (g.DrawTiming) Mark($"draw n{count}x{instances} m{mode}");
        g.Labels?.Point(g.Cmd, $"{p.Material ?? "program " + p.Id} n{count}x{instances}");
        passEmpty = false;
        var page = p; if (MotionProgram(p) is { } doubled) p = AtItsPoints(doubled);
        int layout = VertexLayout(p);
        if (Breakdown != null) Lap(1);
        // One uniform buffer for this draw: reserve everything first (the ring may switch buffers only here).
        if (p.Epoch != g.Generation) { p.VsDirty = p.FsDirty = true; }
        if (g.Uniforms.Reserve(UniformNeed(p) + (mode == 2 && !indexed ? 4 * (ulong)count + 32 : 0))) p.VsDirty = p.FsDirty = true;
        if (p.Epoch != g.Generation) { p.VsDirty = p.FsDirty = true; p.Epoch = g.Generation; }
        if (p != page) PrepareMotion(page, p);
        var pipe = GetPipeline(p, layout, mode);
        var cmd = g.Cmd;
        if (pipe.Handle != boundPipeline.Handle) { vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, pipe); boundPipeline = pipe; if (drawnState.Count > 0 && drawnState.TryGetValue(pipe.Handle, out var drawn)) SetDrawnState(cmd, drawn); }
        if (Breakdown != null) Lap(2);
        // The engine output is top row first: GL's y-up default framebuffer is drawn with a negative-height viewport.
        var viewport = renderFlip ? new Viewport(vx, renderExtent.Height - vy, vw, -vh, 0, 1) : new Viewport(vx, vy, vw, vh, 0, 1);
        var sc = ScissorRect();
        float biasUnits = polyOffset ? polyUnits : 0, biasFactor = polyOffset ? polyFactor : 0;
        bool known = cmdStateKnown;
        if (!known || !SameViewport(viewport, cmdViewport)) { vk.CmdSetViewport(cmd, 0, 1, &viewport); cmdViewport = viewport; }
        if (!known || sc.Offset.X != cmdScissor.Offset.X || sc.Offset.Y != cmdScissor.Offset.Y || sc.Extent.Width != cmdScissor.Extent.Width || sc.Extent.Height != cmdScissor.Extent.Height)
        { vk.CmdSetScissor(cmd, 0, 1, &sc); cmdScissor = sc; }
        if (!known || biasUnits != cmdBiasUnits || biasFactor != cmdBiasFactor) { vk.CmdSetDepthBias(cmd, biasUnits, 0, biasFactor); cmdBiasUnits = biasUnits; cmdBiasFactor = biasFactor; }
        if (!known || blendColor[0] != cmdB0 || blendColor[1] != cmdB1 || blendColor[2] != cmdB2 || blendColor[3] != cmdB3)
        {
            fixed (float* bc = blendColor) vk.CmdSetBlendConstants(cmd, bc);
            (cmdB0, cmdB1, cmdB2, cmdB3) = (blendColor[0], blendColor[1], blendColor[2], blendColor[3]);
        }
        cmdStateKnown = true;
        if (StencilOn) {
            StencilFace f = stencil[0], k = stencil[1];
            ulong now = 1UL << 48 | (ulong)(uint)Math.Clamp(f.Ref, 0, 255) | (ulong)(f.Read & 0xFF) << 8 | (ulong)(f.Write & 0xFF) << 16 | (ulong)(uint)Math.Clamp(k.Ref, 0, 255) << 24 | (ulong)(k.Read & 0xFF) << 32 | (ulong)(k.Write & 0xFF) << 40;
            if (now != cmdStencil) {
                cmdStencil = now;
                vk.CmdSetStencilReference(cmd, StencilFaceFlags.FaceFrontBit, (uint)Math.Clamp(f.Ref, 0, 255)); vk.CmdSetStencilReference(cmd, StencilFaceFlags.FaceBackBit, (uint)Math.Clamp(k.Ref, 0, 255));
                vk.CmdSetStencilCompareMask(cmd, StencilFaceFlags.FaceFrontBit, f.Read & 0xFF); vk.CmdSetStencilCompareMask(cmd, StencilFaceFlags.FaceBackBit, k.Read & 0xFF);
                vk.CmdSetStencilWriteMask(cmd, StencilFaceFlags.FaceFrontBit, f.Write & 0xFF); vk.CmdSetStencilWriteMask(cmd, StencilFaceFlags.FaceBackBit, k.Write & 0xFF);
            }
        }
        if (Breakdown != null) Lap(3);
        // vertex buffers: binding == location
        var bs = layouts[layout].b;
        int nb = bs.Length;
        var bufs = stackalloc VkBuffer[Math.Max(nb, 1)]; var offs = stackalloc ulong[Math.Max(nb, 1)];
        for (int k = 0; k < nb; k++) {
            int loc = (int)bs[k].Binding; var a = vao.A[loc & 15];
            if (loc >= 16 && a.Enabled && motionVb[loc & 15].Item1.Handle != 0) (bufs[k], offs[k]) = motionVb[loc & 15];
            else if (a.Enabled) {
                var b = buffers.GetValueOrDefault(a.Buffer);
                if (b == null || b.Buf.Handle == 0) { Unsupported.Add("draw with missing vertex buffer"); return; }
                b.DrawnPass = Passes; bufs[k] = b.Buf; offs[k] = (ulong)a.Offset;
            } else {
                ulong o = UniformAlloc(16);
                fixed (float* gv = &generic[(loc & 15) * 4]) System.Buffer.MemoryCopy(gv, g.Uniforms.Ptr + o, 16, 16);
                bufs[k] = g.Uniforms.Buffer; offs[k] = o;
            }
        }
        // bind each binding separately (bindings are sparse locations)
        for (int k = 0; k < nb; k++) {
            uint binding = bs[k].Binding;
            if (cmdVb[binding] == bufs[k].Handle && cmdVbOff[binding] == offs[k]) continue;
            vk.CmdBindVertexBuffers(cmd, binding, 1, &bufs[k], &offs[k]);
            cmdVb[binding] = bufs[k].Handle; cmdVbOff[binding] = offs[k];
        }
        if (Breakdown != null) Lap(4);
        if (!BindResources(p, PipelineBindPoint.Graphics)) return;
#if ENGINE_ANDROID_DIAGNOSTICS
        if (Draws is 0 or 1 or 60 or 61)
        {
            string block = p.VsData == null ? "none" : string.Join(",",
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(p.VsData.AsSpan(0, Math.Min(192, p.VsData.Length))).ToArray());
            Console.WriteLine($"ANDROID_DRAW {Draws} n={count}x{instances} mask={colorMask} viewport={viewport.X},{viewport.Y},{viewport.Width},{viewport.Height} scissor={sc.Offset.X},{sc.Offset.Y},{sc.Extent.Width},{sc.Extent.Height} depth={renderDepthFmt} test={depthTest} samples={renderSamples} slot={g.Slot} layout={layoutNames[layout]} vs={p.VsOff} fs={p.FsOff} uniforms={block}");
        }
#endif
        if (Breakdown != null) Lap(5);
        if (indexed) {
            VkBuffer from = loop; ulong at = 0;
            if (mode == 2) count++;
            else {
                var ib = buffers.GetValueOrDefault(vao.Element);
                if (ib == null || ib.Buf.Handle == 0) { Unsupported.Add("drawElements without index buffer"); return; }
                ib.DrawnPass = Passes; from = ib.Buf; at = (ulong)first;
            }
            if (type == 0x1401 && !g.Uint8Indices) { Unsupported.Add("UNSIGNED_BYTE indices on this device"); return; }
            BindIndices(cmd, from, at, type == 0x1405 ? IndexType.Uint32 : type == 0x1401 ? Uint8Index : IndexType.Uint16);
            vk.CmdDrawIndexed(cmd, (uint)count, (uint)instances, 0, 0, 0);
        } else if (mode == 2) {
            ulong at = UniformAlloc(4 * (ulong)count + 4); var to = (int*)(g.Uniforms.Ptr + at);
            for (int k = 0; k < count; k++) to[k] = k;
            to[count] = 0;
            BindIndices(cmd, g.Uniforms.Buffer, at, IndexType.Uint32);
            vk.CmdDrawIndexed(cmd, (uint)count + 1, (uint)instances, 0, first, 0);
        } else vk.CmdDraw(cmd, (uint)count, (uint)instances, (uint)first, 0);
        Draws++;
    }
    const IndexType Uint8Index = (IndexType)1000265000;
    void BindIndices(CommandBuffer cmd, VkBuffer b, ulong at, IndexType type) {
        if (cmdIb == b.Handle && cmdIbOff == at && cmdIbType == type) return;
        vk.CmdBindIndexBuffer(cmd, b, at, type); cmdIb = b.Handle; cmdIbOff = at; cmdIbType = type;
    }
    // The indices of a line loop with the first once more at the end, for this frame.
    bool LoopIndices(int first, int count, int type, out VkBuffer made) {
        made = default;
        var ib = buffers.GetValueOrDefault(vao.Element); ulong one = (ulong)TypeSize(type), n = one * (ulong)count;
        if (ib == null || ib.Buf.Handle == 0 || (ulong)first + n > ib.Size) { Unsupported.Add("drawElements(LINE_LOOP) without indices"); return false; }
        BeforeTransfer();
        var (b, m, _) = g.CreateBuffer((n + one + 3) & ~3ul, BufferUsageFlags.IndexBufferBit | BufferUsageFlags.TransferDstBit, false); g.Later(() => g.DestroyBuffer(b, m));
        var parts = stackalloc BufferCopy[2] { new((ulong)first, 0, n), new((ulong)first, n, one) };
        vk.CmdCopyBuffer(g.Cmd, ib.Buf, b, 2, parts);
        FullBarrier(); made = b; return true;
    }
    // The uniform copies (reserved by the caller) and the push descriptors of a draw or a dispatch. False: named and not run.
    bool BindResources(GlProgram p, PipelineBindPoint bindPoint) {
        if (p.VsData != null && p.VsDirty) { p.VsOff = UniformAlloc((ulong)p.VsData.Length); p.VsData.CopyTo(new Span<byte>(g.Uniforms.Ptr + p.VsOff, p.VsData.Length)); p.VsDirty = false; }
        if (p.FsData != null && p.FsDirty) { p.FsOff = UniformAlloc((ulong)p.FsData.Length); p.FsData.CopyTo(new Span<byte>(g.Uniforms.Ptr + p.FsOff, p.FsData.Length)); p.FsDirty = false; }
        int nw = 2 + p.Samplers.Count + p.Blocks.Count + p.Storage.Count, nimg = 0;
        foreach (var s in p.Samplers) nimg += s.Count;
        var writes = stackalloc WriteDescriptorSet[nw]; var bi = stackalloc DescriptorBufferInfo[2 + p.Blocks.Count + p.Storage.Count]; var ii = stackalloc DescriptorImageInfo[Math.Max(nimg, 1)];
        uint wc = 0;
        if (p.VsData != null) { bi[0] = new DescriptorBufferInfo(g.Uniforms.Buffer, p.VsOff, (ulong)p.VsData.Length); writes[wc++] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &bi[0] }; }
        if (p.FsData != null) { bi[1] = new DescriptorBufferInfo(g.Uniforms.Buffer, p.FsOff, (ulong)p.FsData.Length); writes[wc++] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &bi[1] }; }
        int bc = 2;
        foreach (var k in p.Blocks) {
            var pt = uniformPoints[k.Point]; var b = buffers.GetValueOrDefault(pt.id);
            if (b == null || Math.Min(b.Size, pt.size == ulong.MaxValue ? b.Size : pt.offset + pt.size) < pt.offset + (ulong)k.Size) { RejectBlock(p, k, "uniform"); return false; }
            if (k.Previous) bi[bc] = new DescriptorBufferInfo(k.RingBuffer, k.RingOffset, (ulong)k.Size);
            else
            if (b.Shadow != null) {
                if (b.ShadowDirty || b.ShadowGen != g.Generation) { b.ShadowOff = UniformAlloc((ulong)b.Shadow.Length); b.Shadow.CopyTo(new Span<byte>(g.Uniforms.Ptr + b.ShadowOff, b.Shadow.Length)); b.ShadowDirty = false; b.ShadowGen = g.Generation; }
                bi[bc] = new DescriptorBufferInfo(g.Uniforms.Buffer, b.ShadowOff + pt.offset, (ulong)k.Size);
            } else { b.DrawnPass = Passes; bi[bc] = new DescriptorBufferInfo(b.Buf, pt.offset, (ulong)k.Size); }
            writes[wc++] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = k.Binding, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &bi[bc++] };
        }
        foreach (var k in p.Storage) {
            var pt = storagePoints[k.Point]; var b = buffers.GetValueOrDefault(pt.id);
            if (b == null || b.Buf.Handle == 0) { RejectBlock(p, k, "storage"); return false; }
            b.DrawnPass = Passes; bi[bc] = new DescriptorBufferInfo(b.Buf, pt.offset, pt.size == ulong.MaxValue ? Vk.WholeSize : pt.size);
            writes[wc++] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = k.Binding, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &bi[bc++] };
        }
        int ic = 0;
        foreach (var s in p.Samplers) {
            int start = ic;
            for (int e = 0; e < s.Count; e++) {
                int unit = s.Units[e];
                int slot = s.Dim switch { 1 => 0, 3 => 1, 2 => 2, _ => 3 };
                int tid = unit >= 0 && unit < 32 ? units[unit, slot] : 0;
                var t = tid != 0 ? textures.GetValueOrDefault(tid) : null;
                if (t is { Discarded: true }) NoteDiscarded(t, "a draw binds");
                SamplerState how = (uint)unit < 32 ? unitSamplers[unit] : null;
                if (t == null || t.Img.Handle == 0 || t.Incomplete((how ?? t).MinF)) (t, how) = (Dummy(s.Dim, s.Shadow, s.GlType switch { >= 0x8DCA and <= 0x8DCF => 1, >= 0x8DD2 and <= 0x8DD7 => 2, _ => 0 }), null);
                t.DrawnPass = Passes;
                ii[ic++] = new DescriptorImageInfo(SamplerFor(t, how ?? t), MotionView(s, t), ImageLayout.General);
            }
            writes[wc++] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = s.Binding, DescriptorCount = (uint)s.Count, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &ii[start] };
        }
        if (wc > 0) g.PushDescriptors(p.Layout, p.SetLayout, wc, writes, bindPoint);
        return true;
    }
    void RejectBlock(GlProgram p, BlockBinding k, string kind) {
        string note = $"WEBGL2_BLOCK_WITHOUT_BUFFER: program {p.Id} does not run: {kind} block {k.Name} reads binding point {k.Point}, which has no buffer of its size (WebGL2: INVALID_OPERATION)";
        if (Unsupported.Add(note)) Console.Error.WriteLine(note);
    }
    void RejectOutputs(GlProgram p) {
        int missing = renderDrawMask & ~p.FsOutputs;
        string note = missing != 0
            ? $"WEBGL2_DRAW_BUFFER_WITHOUT_OUTPUT: program {p.Id} is not drawn: its fragment shader writes no output at location {System.Numerics.BitOperations.TrailingZeroCount(missing)}, which gl.drawBuffers enables (WebGL2: INVALID_OPERATION, active draw buffers with missing fragment shader outputs)"
            : $"WEBGL2_DRAW_BUFFER_OUTPUT_TYPE: program {p.Id} is not drawn: its fragment output at location {System.Numerics.BitOperations.TrailingZeroCount(renderDrawMask & (p.FsNotFloat ^ renderIntegers))} is {((p.FsNotFloat & ~renderIntegers & renderDrawMask) != 0 ? "an integer and the attachment is not" : "no integer and the attachment is")} (WebGL2: INVALID_OPERATION)";
        if (Unsupported.Add(note)) Console.Error.WriteLine(note);
    }
    // Bitwise: the same values (a NaN too) are not recorded again.
    static bool SameViewport(in Viewport a, in Viewport b) =>
        BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X) && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y) &&
        BitConverter.SingleToInt32Bits(a.Width) == BitConverter.SingleToInt32Bits(b.Width) && BitConverter.SingleToInt32Bits(a.Height) == BitConverter.SingleToInt32Bits(b.Height) &&
        a.MinDepth == b.MinDepth && a.MaxDepth == b.MaxDepth;
    ulong UniformAlloc(ulong n) {
        return g.Uniforms.TryAlloc(n);
    }
    // Records the copy; the game thread reads ReadbackPtr after this frame's engine fence (no wait here).
    public byte* ReadbackPtr; public int ReadbackBytes;
    int renderSamples = 1;
    public int FlippedPipelines;
    // blitFramebuffer: the multisample resolve three.js does after drawing into a multisampled render target (color average /
    // depth and stencil sample 0, as resolve hardware does), and blits between images of one sample: a plain copy, or for
    // colour one with another size, direction or format. Others stop here by name.
    void BlitFramebuffer(int s0, int s1, int s2, int s3, int d0, int d1, int d2, int d3, int mask, int filter) {
        if (drawFb == 0 && canvasSamples > 1) { Refused("blitFramebuffer into a canvas with antialias"); return; }
        if (readFb == 0 && canvasSamples > 1 && (mask & 0x4000) != 0 && (mask & 0x500) != 0) { // the average of its colour, one sample of its depth
            BlitFramebuffer(s0, s1, s2, s3, d0, d1, d2, d3, 0x4000, filter); mask &= 0x500;
        }
        var src = (mask & 0x4000) != 0 ? ColorSource() : fbos[readFb]; var dst = fbos[drawFb];
        bool color = (mask & 0x4000) != 0, depth = (mask & 0x100) != 0, sten = (mask & 0x400) != 0;
        // GL ignores the colour bit when the read buffer or every draw buffer is NONE, and depth or stencil that either side lacks.
        if (src.ReadIndex < 0 || dst.DrawMask == 0) color = false;
        if (Attached(src.Depth ?? src.Stencil) is not { } from || Attached(dst.Depth ?? dst.Stencil) is not { } into) depth = sten = false;
        else if (!from.Stencil || !into.Stencil) sten = false;
        // GL writes every enabled draw buffer that has an image; three.js resolves MRT one attachment at a time.
        int targets = 0;
        if (color) for (int k = 0; k < MaxColorAttachments; k++) if (((dst.DrawMask >> k) & 1) != 0 && dst.Colors[k] != null) targets |= 1 << k;
        if (System.Numerics.BitOperations.PopCount((uint)targets) > 1) throw new Exception("blitFramebuffer into more than one draw buffer is not in the Engine.WebGL2 surface (attach and resolve one at a time)");
        if (targets == 0) color = false;
        if (!color && !depth && !sten) return;
        bool rest = depth || sten;
        // The pixels written: the rectangle, less what lies outside either image or the scissor rectangle.
        // Their sizes hold while they are discarded too (invalidateFramebuffer), when they have no image to ask.
        var (cs, ct) = (SizeOf(color ? src.Colors[src.ReadIndex] : src.Depth ?? src.Stencil), SizeOf(color ? dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)] : dst.Depth ?? dst.Stencil));
        (uint w, uint h) SizeOf(Attachment a) => Attached(a) is { } t && (t.Img.Handle != 0 || t.Discarded) ? (Math.Max(1, t.W >> a.Level), Math.Max(1, t.H >> a.Level)) : default;
        bool straight = d2 - d0 == s2 - s0 && d3 - d1 == s3 - s1; // the same size and direction
        int x0 = Math.Max(0, Math.Min(d0, d2)), y0 = Math.Max(0, Math.Min(d1, d3)), x1 = (int)Math.Min(ct.w, (uint)Math.Max(0, Math.Max(d0, d2))), y1 = (int)Math.Min(ct.h, (uint)Math.Max(0, Math.Max(d1, d3)));
        if (scissorTest) { x0 = Math.Max(x0, sx); y0 = Math.Max(y0, sy); x1 = Math.Min(x1, sx + sw); y1 = Math.Min(y1, sy + sh); }
        int ox = s0 - d0, oy = s1 - d1; // straight: from a target pixel to its source
        if (straight) { x0 = Math.Max(x0, -ox); y0 = Math.Max(y0, -oy); x1 = Math.Min(x1, (int)cs.w - ox); y1 = Math.Min(y1, (int)cs.h - oy); }
        if (ct.w != 0 && cs.w != 0 && (x1 <= x0 || y1 <= y0)) return;
        var area = new Rect2D(new Offset2D(x0, y0), new Extent2D((uint)Math.Max(0, x1 - x0), (uint)Math.Max(0, y1 - y0)));
        bool whole = ox == 0 && oy == 0 && straight && x0 == 0 && y0 == 0 && area.Extent.Width == ct.w && area.Extent.Height == ct.h;
        if (shared != null) {
            // The target of a resolve is written whole, and its memory can be taken while the pass to resolve is still open.
            void Target(Attachment a) { if (whole) ReviveTarget(a); else if (Attached(a) is { Discarded: true } t) Revive(t, true); }
            if (color) { ReviveSource(src.Colors[src.ReadIndex]); if (targets != 0) Target(dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)]); }
            if (rest) { ReviveSource(src.Depth ?? src.Stencil); Target(dst.Depth ?? dst.Stencil); }
        }
        var sc = color ? Resolve(src.Colors[src.ReadIndex]) : default; var sd = rest ? Resolve(src.Depth ?? src.Stencil) : default;
        var dc = targets != 0 ? Resolve(dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)]) : default; var dd = rest ? Resolve(dst.Depth ?? dst.Stencil) : default;
        int samples = color ? sc.samples : sd.samples;
        uint w = color ? sc.w : sd.w, h = color ? sc.h : sd.h;
        if (color && (dc.view.Handle == 0 || dc.samples != 1 || sc.view.Handle == 0)) throw new Exception($"blitFramebuffer: color {sc.fmt} {w}x{h} -> {dc.fmt} {dc.w}x{dc.h} (GL: INVALID_OPERATION)");
        if (rest && (dd.view.Handle == 0 || dd.fmt != sd.fmt || dd.samples != 1)) throw new Exception($"blitFramebuffer: depth {sd.fmt} -> {dd.fmt} (GL: INVALID_OPERATION)");
        if (samples > 1 && (!straight || ox != 0 || oy != 0 || color && dc.fmt != sc.fmt)) throw new Exception($"blitFramebuffer resolve ({s0},{s1})-({s2},{s3}) {sc.fmt} -> ({d0},{d1})-({d2},{d3}) {dc.fmt}: a multisampled image goes to the same place and format (GL: INVALID_OPERATION)");
        if (samples > 1 && drawFb == 0 && DefaultColor.External) throw new Exception("blitFramebuffer resolve into the drawn-directly canvas is not in the Engine.WebGL2 surface");
        if (samples <= 1) {
            if (rest && !straight) throw new Exception("blitFramebuffer of depth or stencil with another size is not in the Engine.WebGL2 surface");
            CopyPart(src, dst, color, (depth ? ImageAspectFlags.DepthBit : 0) | (sten ? ImageAspectFlags.StencilBit : 0), area, ox, oy, straight, System.Numerics.BitOperations.TrailingZeroCount(targets), new(s0, s1, s2, s3), new(d0, d1, d2, d3), filter); return;
        }
        // A resolve writes all of an image on Metal: for a part, another size or a layer of a 3D image it goes to an image of its own first.
        var colorTo = color ? Attached(dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)]) : null;
        bool part = !whole || ct.w != cs.w || ct.h != cs.h || colorTo?.ViewType == ImageViewType.Type3D || rest && TopFirst(Attached(src.Depth ?? src.Stencil));
        if (g.WholePasses && !part && inRendering && !passResolved && passGiven == 0 && renderFb == readFb && w == renderExtent.Width && h == renderExtent.Height
            && (!color || sc.view.Handle == passColors[src.ReadIndex].Handle && !UsedByPass(dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)])) && (!rest || sd.view.Handle == passDepth.Handle && !UsedByPass(dst.Depth ?? dst.Stencil))) {
            passColorTo = dc.view; passColorToIndex = color ? src.ReadIndex : 0; passDepthTo = dd.view;
            if (color) Use(dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)]);
            if (rest) Use(dst.Depth ?? dst.Stencil);
            passResolved = true; // it ends with the next command that is not invalidateFramebuffer
            Resolves++;
            return;
        }
        if (inRendering) { // the end of the pass can give what is resolved here another image
            EndRendering();
            sc = color ? Resolve(src.Colors[src.ReadIndex]) : default; sd = rest ? Resolve(src.Depth ?? src.Stencil) : default;
        }
        if (part) {
            if (color) dc.view = Part(ref partColor, sc.fmt); if (rest) dd.view = Part(ref partDepth, sd.fmt);
            ImageView Part(ref GlTexture t, Format f) {
                if (t == null || t.Fmt != f || t.W != w || t.H != h) { if (t != null) Destroy(t); t = NewImage(0, f, 0x0DE1, w, h, 1, 1); }
                if (!t.AttViews.TryGetValue(-1, out var v)) t.AttViews[-1] = v = g.CreateView(t.Img, ImageViewType.Type2D, f, t.Depth ? ImageAspectFlags.DepthBit | (t.Stencil ? ImageAspectFlags.StencilBit : 0) : ImageAspectFlags.ColorBit, 0, 1, 0, 1);
                return v;
            }
        }
        if (needBarrier) FullBarrier();
        if (g.Marking) Mark($"resolve {w}x{h} {(color ? sc.fmt.ToString() : "")}{(rest ? " depth " + sd.fmt : "")}");
        // An empty dynamic-rendering instance whose attachments resolve at its end.
        var ca = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = sc.view, ImageLayout = ImageLayout.General, LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store,
            ResolveMode = IntegerKind(sc.fmt) != 0 ? ResolveModeFlags.SampleZeroBit : ResolveModeFlags.AverageBit, ResolveImageView = dc.view, ResolveImageLayout = ImageLayout.General };
        var da = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = sd.view, ImageLayout = ImageLayout.General, LoadOp = AttachmentLoadOp.Load, StoreOp = AttachmentStoreOp.Store,
            ResolveMode = ResolveModeFlags.SampleZeroBit, ResolveImageView = dd.view, ResolveImageLayout = ImageLayout.General };
        var sa = da; if (!sten) sa.ResolveMode = 0; if (!depth) da.ResolveMode = 0;
        var ri = new RenderingInfo {
            SType = StructureType.RenderingInfo, RenderArea = part ? new Rect2D(default, new Extent2D(w, h)) : area, LayerCount = 1,
            ColorAttachmentCount = color ? 1u : 0u, PColorAttachments = &ca,
            PDepthAttachment = rest ? &da : null, PStencilAttachment = rest && sd.stencil ? &sa : null
        };
        vk.CmdBeginRendering(g.Cmd, &ri);
        vk.CmdEndRendering(g.Cmd);
        FullBarrier();
        Resolves++;
        if (!part) return;
        if (color) Copy(partColor, dst.Colors[System.Numerics.BitOperations.TrailingZeroCount(targets)], ImageAspectFlags.ColorBit);
        if (rest) Copy(partDepth, dst.Depth ?? dst.Stencil, (depth ? ImageAspectFlags.DepthBit : 0) | (sten ? ImageAspectFlags.StencilBit : 0));
        FullBarrier();
        void Copy(GlTexture t, Attachment a, ImageAspectFlags aspect) {
            if (t == partDepth && TopFirst(Attached(src.Depth ?? src.Stencil))) { Turned(t, Attached(a), aspect, a, area, (int)h, 0); return; }
            var to = Attached(a); bool volume = to.ViewType == ImageViewType.Type3D;
            var region = new ImageCopy { SrcSubresource = new(aspect, 0, 0, 1), DstSubresource = new(aspect, (uint)a.Level, volume ? 0 : (uint)a.Layer, 1), SrcOffset = new Offset3D(area.Offset.X, area.Offset.Y, 0),
                DstOffset = new Offset3D(area.Offset.X, area.Offset.Y, volume ? a.Layer : 0), Extent = new Extent3D(area.Extent.Width, area.Extent.Height, 1) };
            vk.CmdCopyImage(g.Cmd, t.Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &region);
        }
    }
    GlTexture partColor, partDepth;
    // Images of one sample. area: the target's pixels that are written; ox, oy: from there to the source, when the rectangles are of one size.
    void CopyPart(Fbo src, Fbo dst, bool color, ImageAspectFlags rest, Rect2D area, int ox, int oy, bool straight, int target, (int a, int b, int c, int d) s, (int a, int b, int c, int d) d, int filter) {
        BeforeTransfer(); Mark($"copy {area.Extent.Width}x{area.Extent.Height}");
        if (color) Copy(src.Colors[src.ReadIndex], dst.Colors[target], ImageAspectFlags.ColorBit);
        if (rest != 0) Copy(src.Depth ?? src.Stencil, dst.Depth ?? dst.Stencil, rest);
        FullBarrier();

        void Copy(Attachment a, Attachment b, ImageAspectFlags aspect) {
            var (from, to) = (Attached(a), Attached(b));
            if (from.Samples != 1) throw new Exception("blitFramebuffer: color and depth differ in samples (GL: incomplete framebuffer)");
            if (from == to && a.Level == b.Level && a.Layer == b.Layer) throw new Exception("blitFramebuffer from an image to itself (GL: INVALID_OPERATION)");
            bool from3d = from.ViewType == ImageViewType.Type3D, to3d = to.ViewType == ImageViewType.Type3D; int fz = from3d ? a.Layer : 0, tz = to3d ? b.Layer : 0;
            var sl = new ImageSubresourceLayers(aspect, (uint)a.Level, from3d ? 0 : (uint)a.Layer, 1); var dl = new ImageSubresourceLayers(aspect, (uint)b.Level, to3d ? 0 : (uint)b.Layer, 1);
            if (straight && from.Fmt == to.Fmt && !TopFirst(from) && !TopFirst(to)) {
                var region = new ImageCopy { SrcSubresource = sl, DstSubresource = dl, SrcOffset = new Offset3D(area.Offset.X + ox, area.Offset.Y + oy, fz), DstOffset = new Offset3D(area.Offset.X, area.Offset.Y, tz), Extent = new Extent3D(area.Extent.Width, area.Extent.Height, 1) };
                vk.CmdCopyImage(g.Cmd, from.Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &region);
                return;
            }
            if (aspect != ImageAspectFlags.ColorBit) {
                if (ox != 0 || oy != 0 || TopFirst(to) || from.Levels != 1 || from.Layers != 1) throw new Exception("blitFramebuffer of depth into the drawn-directly canvas, or from it to another place, is not in the Engine.WebGL2 surface");
                Turned(from, to, aspect, b, area, (int)from.H, tz); return;
            }
            if (IntegerKind(from.Fmt) != IntegerKind(to.Fmt)) { Refused($"blitFramebuffer {from.Fmt} -> {to.Fmt}"); return; }
            int fh = (int)Math.Max(1, from.H >> a.Level), fw = (int)Math.Max(1, from.W >> a.Level), th = (int)Math.Max(1, to.H >> b.Level);
            if (straight) { s = (area.Offset.X + ox, area.Offset.Y + oy, area.Offset.X + ox + (int)area.Extent.Width, area.Offset.Y + oy + (int)area.Extent.Height); d = (area.Offset.X, area.Offset.Y, area.Offset.X + (int)area.Extent.Width, area.Offset.Y + (int)area.Extent.Height); }
            else if (Math.Min(s.a, s.c) < 0 || Math.Min(s.b, s.d) < 0 || Math.Max(s.a, s.c) > fw || Math.Max(s.b, s.d) > fh || Math.Min(d.a, d.c) != area.Offset.X || Math.Min(d.b, d.d) != area.Offset.Y || Math.Abs(d.c - d.a) != area.Extent.Width || Math.Abs(d.d - d.b) != area.Extent.Height)
                throw new Exception($"blitFramebuffer ({s.a},{s.b})-({s.c},{s.d}) -> ({d.a},{d.b})-({d.c},{d.d}): another size that is cut off by an image's edge or the scissor rectangle is not in the Engine.WebGL2 surface");
            // The engine output has its top row first.
            var blit = new ImageBlit { SrcSubresource = sl, DstSubresource = dl };
            blit.SrcOffsets[0] = new Offset3D(s.a, from.External ? fh - s.b : s.b, fz); blit.SrcOffsets[1] = new Offset3D(s.c, from.External ? fh - s.d : s.d, fz + 1);
            blit.DstOffsets[0] = new Offset3D(d.a, to.External ? th - d.b : d.b, tz); blit.DstOffsets[1] = new Offset3D(d.c, to.External ? th - d.d : d.d, tz + 1);
            bool linear = filter == 0x2601 && !straight && (Features(from.Fmt) & FormatFeatureFlags.SampledImageFilterLinearBit) != 0;
            vk.CmdBlitImage(g.Cmd, from.Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &blit, linear ? Filter.Linear : Filter.Nearest);
        }
    }
    // Depth or stencil from rows that begin at the top into rows that begin at the bottom.
    void Turned(GlTexture from, GlTexture to, ImageAspectFlags aspect, Attachment b, Rect2D area, int height, int z) {
        if ((Features(from.Fmt) & (FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit)) != (FormatFeatureFlags.BlitSrcBit | FormatFeatureFlags.BlitDstBit)) throw new Exception($"blitFramebuffer of {from.Fmt} from the canvas is not offered by this GPU");
        int x0 = area.Offset.X, y0 = area.Offset.Y, x1 = x0 + (int)area.Extent.Width, y1 = y0 + (int)area.Extent.Height;
        var blit = new ImageBlit { SrcSubresource = new(aspect, 0, 0, 1), DstSubresource = new(aspect, (uint)b.Level, z == 0 ? (uint)b.Layer : 0, 1) };
        blit.SrcOffsets[0] = new Offset3D(x0, height - y0, 0); blit.SrcOffsets[1] = new Offset3D(x1, height - y1, 1);
        blit.DstOffsets[0] = new Offset3D(x0, y0, 0); blit.DstOffsets[1] = new Offset3D(x1, y1, 1);
        vk.CmdBlitImage(g.Cmd, from.Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &blit, Filter.Nearest);
    }
    public int Resolves;
    bool UsedByPass(Attachment a) => Attached(a)?.DrawnPass == Passes;
    const int GlPackBuffer = 0x88EB;
    public WebGl2CommandFrame Work; public System.Collections.Concurrent.ConcurrentDictionary<int, WebGl2Backend.PackedRead> Packed;
    /// <summary>The part of a readback the image has (bytes, rows, bytes of a whole row), null for all of it. The page's bytes for the rest stay.</summary>
    public (int x, int y, int w, int h, int row)? ReadbackPart;
    void ReadPixels(int x, int y, int w, int h, int type, int pack, int serial, int row) {
        var fb = ColorSource();
        var a = (fb.ReadIndex < 0 ? null : fb.Colors[fb.ReadIndex]) ?? throw new Exception("readPixels without color attachment (gl.readBuffer NONE or an index with nothing attached)");
        var t = Attached(a) ?? throw new Exception("readPixels from a deleted image");
        if (t.Discarded) { NoteDiscarded(t, "readPixels reads"); Revive(t, true); }
        if (t.Samples > 1) throw new Exception("readPixels from a multisampled framebuffer (GL: INVALID_OPERATION)");
        int size = (type, t.Fmt) switch {
            (0x1401, Format.R8G8B8A8Unorm or Format.R8G8B8A8Srgb) => 4, (0x1406, Format.R32G32B32A32Sfloat) => 16, (0x140B, Format.R16G16B16A16Sfloat) => 8,
            _ => throw new Exception($"readPixels from {t.Fmt} as type 0x{type:X}: RGBA8 as UNSIGNED_BYTE, RGBA16F as HALF_FLOAT or RGBA32F as FLOAT in the Engine.WebGL2 surface") };
        BeforeTransfer(); Mark("readPixels");
        ulong n = (ulong)row * (ulong)(h - 1) + (ulong)w * (ulong)size;
        int iw = (int)Math.Max(1, t.W >> a.Level), ih = (int)Math.Max(1, t.H >> a.Level);
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = (int)Math.Min(iw, (long)x + w), y1 = (int)Math.Min(ih, (long)y + h);
        bool nothing = x1 <= x0 || y1 <= y0, all = x0 == x && y0 == y && x1 - x0 == w && y1 - y0 == h && row == w * size;
        // GL order: first row returned is the bottom row == image row 0 here (no flip anywhere).
        void Copy(VkBuffer into, ulong at) {
            if (nothing) return;
            bool is3d = t.ViewType == ImageViewType.Type3D; int z = is3d ? a.Layer : 0;
            var layers = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)a.Level, is3d ? 0 : (uint)a.Layer, 1);
            at += (ulong)(y0 - y) * (ulong)row + (ulong)(x0 - x) * (ulong)size;
            if (t.External) {
                // The engine output is top row first: return GL rows (bottom first) by copying each row to its GL position.
                var rows = new BufferImageCopy[y1 - y0];
                for (int k = 0; k < rows.Length; k++)
                    rows[k] = new BufferImageCopy { BufferOffset = at + (ulong)k * (ulong)row, ImageSubresource = layers, ImageOffset = new Offset3D(x0, ih - 1 - (y0 + k), 0), ImageExtent = new Extent3D((uint)(x1 - x0), 1, 1) };
                fixed (BufferImageCopy* r = rows) vk.CmdCopyImageToBuffer(g.Cmd, t.Img, ImageLayout.General, into, (uint)rows.Length, r);
            } else {
                var region = new BufferImageCopy { BufferOffset = at, BufferRowLength = (uint)(row / size), ImageSubresource = layers, ImageOffset = new Offset3D(x0, y0, z), ImageExtent = new Extent3D((uint)(x1 - x0), (uint)(y1 - y0), 1) };
                vk.CmdCopyImageToBuffer(g.Cmd, t.Img, ImageLayout.General, into, 1, &region);
            }
        }
        if (pack < 0) {
            SizeReadback(n); Copy(readback, 0); PublishReadback(n);
            if (!all) ReadbackPart = nothing ? (0, 0, 0, 0, 0) : ((x0 - x) * size, y0 - y, (x1 - x0) * size, y1 - y0, w * size);
            return;
        }
        var b = buffers.GetValueOrDefault(packBuffer); if (b == null) { Refused("readPixels into a deleted buffer"); return; }
        Materialize(b);
        if ((ulong)pack + n > b.Size) { Refused($"readPixels: {n} bytes at {pack} do not fit the PIXEL_PACK_BUFFER of {b.Size}"); return; }
        Copy(b.Buf, (ulong)pack);
        FreeHost(b); // a new one each time: the page may still be reading the last
        (b.Host, b.HostMem, var ptr) = g.CreateBuffer(n, BufferUsageFlags.TransferDstBit, true); (b.HostPtr, b.HostSize, b.HostSerial) = ((nint)ptr, n, serial);
        if (all) Copy(b.Host, 0);
        else { FullBarrier(); var region = new BufferCopy((ulong)pack, 0, n); vk.CmdCopyBuffer(g.Cmd, b.Buf, b.Host, 1, &region); } // with what the buffer had where the image has nothing
        HostBarrier();
        Packed[serial] = new(Work, b.HostPtr, n);
        needBarrier = true; if (g.WholePasses) FullBarrier(); // as copyBufferSubData
    }
    void FreeHost(GlBuffer b) {
        if (b.Host.Handle == 0) return;
        Packed.TryRemove(b.HostSerial, out _);
        var (hb, hm) = (b.Host, b.HostMem); b.Host = default; g.Later(() => g.DestroyBuffer(hb, hm));
    }
    void HostBarrier() {
        var hb = new MemoryBarrier { SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 1, &hb, 0, null, 0, null);
    }
    // Sized to the request (reused while it keeps its size), so a larger canvas's buffer does not stay behind.
    void SizeReadback(ulong n) {
        if (readbackSize == n) return;
        if (readback.Handle != 0) { var (ob, om) = (readback, readbackMem); readback = default; readbackMem = default; readbackPtr = null; readbackSize = 0; g.Later(() => g.DestroyBuffer(ob, om)); }
        (readback, readbackMem, var ptr) = g.CreateBuffer(n, BufferUsageFlags.TransferDstBit, true); readbackPtr = (byte*)ptr; readbackSize = n;
    }
    void PublishReadback(ulong n) {
        HostBarrier();
        ReadbackPtr = readbackPtr; ReadbackBytes = (int)n; ReadbackPart = null;
    }
    void ReadBufferData(GlBuffer b, int src, int size) {
        Materialize(b);
        if (src < 0 || (ulong)src + (ulong)size > b.Size) { Refused("getBufferSubData past the end of the buffer"); SizeReadback((ulong)size); PublishReadback((ulong)size); ReadbackPart = (0, 0, 0, 0, 0); return; }
        BeforeTransfer(); Mark("readBuffer");
        SizeReadback((ulong)size);
        var region = new BufferCopy((ulong)src, 0, (ulong)size);
        vk.CmdCopyBuffer(g.Cmd, b.Buf, readback, 1, &region);
        if (g.WholePasses) FullBarrier();
        PublishReadback((ulong)size);
    }
}
