using System.Text;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.WebGL2;

// ENGINE_motion: a render target that also takes how far each pixel moved since the last motion frame. The draws of the page stay
// as they are; this file keeps what they read for one frame and gives it to the doubled vertex shader (MotionShaders).
//   uniform blocks   their bytes at the last draw, by buffer (three.js WebGPURenderer: one buffer per object, one per camera)
//   uniforms         the default block at the same draw of the last frame
//   data textures    three.js WebGLRenderer's bones: as the last frame read them
//   vertex buffers   the same buffer when it was not written since, else a copy made just before the first write
sealed class MotionBlock { public int Frame = -1, BeforeFrame = -1; public byte[] Now, Before; public ulong Ring; public long RingGeneration = -1; }
sealed class MotionDraw { public int Frame = -1; public byte[] Uniforms; public readonly MotionAttrib[] A = new MotionAttrib[16]; }
record struct MotionAttrib(int Buffer, int Serial, long Offset, int Type, int Size, int Stride, bool Enabled);
sealed class MotionDraws { public int Frame = -1, Count; public readonly List<MotionDraw> List = new(); }

unsafe sealed partial class Executor {
    int motionFrame, motionObject; bool renderMotion, motionStill, motionKnown;
    readonly Dictionary<int, MotionBlock> motionBlocks = new(); readonly Dictionary<ulong, MotionDraws> motionDraws = new();
    /// <summary>Diagnostics: draws that wrote motion, of those the ones without a last frame, and vertex buffers copied before a write.</summary>
    public int MotionDrawn, MotionNew, MotionCopies; public long MotionCopyBytes;

    static bool HasMotion(Fbo fb) => fb.Motion != null && fb.DrawMask == 1;
    static Attachment ColorOf(Fbo fb, int k) => k == MotionShaders.Slot && HasMotion(fb) ? fb.Motion : fb.Colors[k];
    // Where nothing is drawn the motion is this: no real one is as large.
    public const float NoMotion = 100;

    /// <summary>Game thread: the program that also writes motion. null and why when its shaders cannot be doubled.</summary>
    public static GlProgram LinkMotion(ShaderCompiler compiler, GlProgram p, string vs, string fs, HashSet<string> notes, List<object> log, string glslDir, out string why) {
        if (vs.StartsWith("#version 300 es") && MotionShaders.HasDirectives(vs)) {
            try { vs = compiler.Preprocess(vs, true); } catch (ShaderError e) { why = e.Message; return null; }
        }
        var v = MotionShaders.Vertex(vs, p.Attribs.ToDictionary(a => a.name, a => a.loc), out why); if (v == null) return null;
        var f = MotionShaders.Fragment(fs, out why); if (f == null) return null;
        var m = Link(compiler, -p.Id, v, f, glslDir, notes, log);
        if (!m.Ok) { why = m.Log; return null; }
        m.MotionOf = p;
        foreach (var s in m.Samplers) {
            s.Previous = s.Name.StartsWith(MotionShaders.Prefix);
            if (p.Samplers.Find(x => x.Name == (s.Previous ? s.Name[MotionShaders.Prefix.Length..] : s.Name)) is { } of) s.Units = of.Units;
        }
        foreach (var b in m.Blocks) {
            b.Previous = b.Name.StartsWith(MotionShaders.Prefix);
            b.Source = p.Blocks.Find(x => x.Name == (b.Previous ? b.Name[MotionShaders.Prefix.Length..] : b.Name));
            if (b.Source == null) { why = "a block the program does not have: " + b.Name; return null; }
        }
        foreach (var u in m.Uniforms) {
            if (u.Sampler != null) continue;
            bool before = u.Name.StartsWith(MotionShaders.Prefix); var name = before ? u.Name[MotionShaders.Prefix.Length..] : u.Name;
            if (p.Uniforms.Find(x => x.Name == name) is not { } of) { why = "a uniform the program does not have: " + u.Name; return null; }
            foreach (var (stage, leaf) in u.Targets) {
                int k = of.Targets.FindIndex(x => x.stage == stage);
                if (k >= 0) m.MotionUniforms.Add((stage, before, leaf.Offset, of.Targets[k].leaf.Offset, leaf.Extent - leaf.Offset));
            }
        }
        return m;
    }

    // The draw writes motion: an opaque one whose program could be doubled.
    GlProgram MotionProgram(GlProgram p) => renderMotion && !blend && depthMask && p.Motion is { MotionReady: true } m ? m : null;

    // The bytes a draw with m needs are counted by the points its blocks read.
    static GlProgram AtItsPoints(GlProgram m) { foreach (var b in m.Blocks) b.Point = b.Source.Point; return m; }

    // Before a draw with the program m: what it read in the last frame. Everything goes into the uniform ring (reserved by the caller).
    MotionDraw PrepareMotion(GlProgram p, GlProgram m) {
        ulong key = (uint)p.Id;
        foreach (var b in m.Blocks) if (b.Previous) key = key * 1000003 + (uint)uniformPoints[b.Source.Point].id;
        if (p.Blocks.Count == 0) key = (key * 1000003 + (uint)motionObject) * 1000003 + (uint)vao.Id;
        if (!motionDraws.TryGetValue(key, out var same)) motionDraws[key] = same = new();
        if (same.Frame != motionFrame) { same.Frame = motionFrame; same.Count = 0; }
        if (same.Count == same.List.Count) same.List.Add(new());
        var d = same.List[same.Count++];
        // Counted as standing still in the world: only what it shares with other objects (the camera) is the last frame's.
        bool known = d.Frame == motionFrame - 1 && !motionStill;
        MotionDrawn++; if (!known) MotionNew++; motionKnown = known;
        foreach (var b in m.Blocks) {
            if (!b.Previous) continue;
            var pt = uniformPoints[b.Point]; var buf = buffers.GetValueOrDefault(pt.id); b.RingBuffer = default;
            if (buf == null) continue;
            if (buf.Shadow == null) { b.RingBuffer = Before(buf, buf.Serial, true); b.RingOffset = pt.offset; continue; }
            if (!motionBlocks.TryGetValue(pt.id, out var h)) motionBlocks[pt.id] = h = new();
            if (h.Frame != motionFrame) { (h.Before, h.Now) = (h.Now, h.Before); h.BeforeFrame = h.Frame; h.Frame = motionFrame; h.Now = Copy(h.Now, buf.Shadow); h.Ring = 0; h.RingGeneration = -1; }
            else if (buf.ShadowDirty) h.Now = Copy(h.Now, buf.Shadow);
            var bytes = !(motionStill && b.Name.EndsWith("object")) && h.BeforeFrame == motionFrame - 1 && h.Before?.Length == buf.Shadow.Length ? h.Before : buf.Shadow;
            // A camera's block is the same for all draws of the frame: one copy.
            if (h.RingGeneration != g.Generation) { h.Ring = UniformAlloc((ulong)bytes.Length); bytes.CopyTo(new Span<byte>(g.Uniforms.Ptr + h.Ring, bytes.Length)); h.RingGeneration = g.Generation; }
            b.RingBuffer = g.Uniforms.Buffer; b.RingOffset = h.Ring + pt.offset;
        }
        if (m.VsData != null || m.FsData != null) {
            // Standing still with loose uniforms (three.js WebGLRenderer): the last frame's camera sees the object where it is now.
            byte[] still = motionStill && d.Frame == motionFrame - 1 && p.ViewAt >= 0 && p.Blocks.Count == 0 && d.Uniforms?.Length == p.VsData.Length ? StandingStill(p, d.Uniforms) : null;
            foreach (var (stage, before, to, from, size) in m.MotionUniforms) {
                var src = stage == 0 ? before && still != null ? still : before && known && d.Uniforms != null ? d.Uniforms : p.VsData : p.FsData;
                src.AsSpan(from, size).CopyTo((stage == 0 ? m.VsData : m.FsData).AsSpan(to));
            }
            if (p.VsData != null) d.Uniforms = Copy(d.Uniforms, p.VsData);
            m.VsDirty = m.FsDirty = true;
        }
        // The buffers of the last frame at the same draw, for the locations from 16 on; then this frame's take their place.
        for (int k = 0; k < 16; k++) {
            var a = vao.A[k];
            if (!a.Enabled) { d.A[k] = default; motionVb[k] = default; continue; }
            var b = buffers.GetValueOrDefault(a.Buffer); var was = d.A[k];
            motionVb[k] = (default, 0);
            if (b == null) continue;
            if (known && was.Enabled && was.Type == a.Type && was.Size == a.Size && was.Stride == a.Stride && buffers.GetValueOrDefault(was.Buffer) is { } old && old.Serial == was.Serial)
                motionVb[k] = (Before(old, was.Serial, false), (ulong)was.Offset);
            d.A[k] = new(a.Buffer, b.Serial, a.Offset, a.Type, a.Size, a.Stride, true);
        }
        for (int k = 0; k < 16; k++) if (vao.A[k].Enabled && buffers.GetValueOrDefault(vao.A[k].Buffer) is { } b) b.MotionFrame = motionFrame;
        d.Frame = motionFrame;
        return d;
    }
    byte[] stillUniforms;
    byte[] StandingStill(GlProgram p, byte[] last) {
        var to = stillUniforms = Copy(stillUniforms, p.VsData);
        System.Numerics.Matrix4x4 At(byte[] b, int at) => System.Runtime.InteropServices.MemoryMarshal.Read<System.Numerics.Matrix4x4>(b.AsSpan(at));
        var was = At(last, p.ViewAt); System.Runtime.InteropServices.MemoryMarshal.Write(to.AsSpan(p.ViewAt), was);
        // Column-major matrices read as rows: the products run the other way round.
        if (p.ModelViewAt >= 0 && System.Numerics.Matrix4x4.Invert(At(p.VsData, p.ViewAt), out var back))
            System.Runtime.InteropServices.MemoryMarshal.Write(to.AsSpan(p.ModelViewAt), At(p.VsData, p.ModelViewAt) * back * was);
        return to;
    }
    readonly (VkBuffer, ulong)[] motionVb = new (VkBuffer, ulong)[16];
    // The buffer as the last frame's draws read it.
    VkBuffer Before(GlBuffer b, int serial, bool mark) {
        var r = b.KeptFrame == motionFrame - 1 && b.Kept.Handle != 0 ? b.Kept : b.Buf;
        if (mark) b.MotionFrame = motionFrame;
        b.DrawnPass = Passes; return r;
    }
    static byte[] Copy(byte[] to, byte[] from) { if (to == null || to.Length != from.Length) to = new byte[from.Length]; from.CopyTo(to, 0); return to; }

    // Before a write: the contents the last motion frame's draws read are kept, once.
    void KeepForMotion(GlBuffer b) {
        if (b == null || b.MotionFrame < 0 || b.MotionFrame < motionFrame - 1 || b.KeptFrame == b.MotionFrame || b.Buf.Handle == 0) return;
        BeforeTransfer();
        if (b.Kept.Handle == 0) (b.Kept, b.KeptMem, _) = g.CreateBuffer((b.Size + 3) & ~3ul, BufferUsageFlags.VertexBufferBit | BufferUsageFlags.UniformBufferBit | BufferUsageFlags.TransferDstBit, false);
        var region = new BufferCopy(0, 0, b.Size);
        vk.CmdCopyBuffer(g.Cmd, b.Buf, b.Kept, 1, &region);
        FullBarrier(); b.KeptFrame = b.MotionFrame; MotionCopies++; MotionCopyBytes += (long)b.Size;
    }
    // The same for a data texture that places vertices.
    void KeepForMotion(GlTexture t) {
        if (t.MotionFrame < 0 || t.MotionFrame < motionFrame - 1 || t.KeptFrame == t.MotionFrame || t.Img.Handle == 0 || t.ViewType != ImageViewType.Type2D) return;
        EndRendering();
        t.Kept ??= NewImage(0, t.Fmt, t.Target, t.W, t.H, 1, 1);
        BeforeTransfer();
        var part = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var region = new ImageCopy { SrcSubresource = part, DstSubresource = part, Extent = new Extent3D(t.W, t.H, 1) };
        vk.CmdCopyImage(g.Cmd, t.Img, ImageLayout.General, t.Kept.Img, ImageLayout.General, 1, &region);
        FullBarrier(); t.KeptFrame = t.MotionFrame; MotionCopies++; MotionCopyBytes += (long)t.W * t.H * 16;
    }
    // A data texture of a motion draw: as this frame reads it, or for the second run as the last one did.
    ImageView MotionView(SamplerBinding s, GlTexture t) {
        if (!s.Previous) return SampledView(t);
        t.MotionFrame = motionFrame;
        return motionKnown && t.Kept != null && t.KeptFrame == motionFrame - 1 ? t.Kept.View : t.View;
    }
    void ForgetMotion(GlBuffer b, bool idle = false) {
        b.Serial++; b.MotionFrame = b.KeptFrame = -1;
        if (b.Kept.Handle == 0) return;
        var (kb, km) = (b.Kept, b.KeptMem); b.Kept = default; b.KeptMem = default;
        if (idle) g.DestroyBuffer(kb, km);
        else g.Later(() => g.DestroyBuffer(kb, km));
    }
    // A new motion frame for the framebuffer: its motion starts empty at its next pass.
    void MotionFrame(int fbo, int texture) {
        var fb = fbos[fbo];
        if (fb.Motion?.Id != texture) { if (inRendering) EndRendering(); fb.Motion = texture == 0 ? null : new Attachment { Id = texture }; }
        else if (inRendering && renderFb == fbo) EndRendering();
        if (texture == 0) return;
        fb.MotionFresh = true; motionFrame++; motionStill = false; motionObject = 0;
        if (motionFrame % 256 == 0) foreach (var (k, v) in motionDraws) if (v.Frame < motionFrame - 2) motionDraws.Remove(k);
    }
}
