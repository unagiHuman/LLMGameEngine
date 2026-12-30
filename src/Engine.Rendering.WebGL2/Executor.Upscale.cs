using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Silk.NET.Vulkan;
using VkBuffer = Silk.NET.Vulkan.Buffer;

namespace Engine.Rendering.WebGL2;

// ENGINE_upscale: AMD FidelityFX Super Resolution 2.2.1 (third_party/amd-fidelityfx-fsr2-2.2.1, MIT). The shaders are AMD's; this
// file does what ffx_fsr2.cpp does for one frame, on the images of the page's textures.
// Everything is in the images' own coordinates: row 0 is GL's bottom row, so y goes up in all of it.

/// <summary>The SPIR-V of the six passes, made on the game thread.</summary>
sealed class UpscaleCode {
    public const float NoMotion = Executor.NoMotion / 2;
    public static readonly string[] Passes = ["compute_luminance_pyramid", "reconstruct_previous_depth", "depth_clip", "lock", "accumulate", "rcas"];
    public readonly uint[][] Words = new uint[Passes.Length][];
    /// <summary>Per pass: the names after FSR2_BIND_ with their binding.</summary>
    public readonly (string Name, uint Binding)[][] Bindings = new (string, uint)[Passes.Length][];

    public UpscaleCode(ShaderCompiler compiler) {
        for (int k = 0; k < Passes.Length; k++) {
            var text = Text($"ffx_fsr2_{Passes[k]}_pass.glsl");
            var names = new List<(string, uint)>();
            foreach (Match m in Regex.Matches(text, @"#define FSR2_BIND_((?:SRV|UAV|CB)_\w+)\s+(\d+)")) {
                uint at = uint.Parse(m.Groups[2].ValueSpan);
                if (!names.Exists(x => x.Item2 == at)) names.Add((m.Groups[1].Value, at)); // the first of an #if / #else pair: low resolution motion
            }
            Bindings[k] = names.ToArray();
            Words[k] = compiler.Compile(Source(text), false, out _, out _, compute: true);
        }
    }
    static string Text(string name) {
        using var s = typeof(UpscaleCode).Assembly.GetManifestResourceStream("fsr2/" + name);
        if (s == null) return null;
        using var r = new StreamReader(s, Encoding.UTF8); return r.ReadToEnd().Replace("\r\n", "\n");
    }
    static string Inline(string text, int depth = 0) {
        if (depth > 16) throw new ShaderError("FSR2 include depth");
        // The CPU and HLSL parts are not carried: those lines are in branches that are off.
        return Regex.Replace(text, @"^[ \t]*#include ""([^""]+)"".*$", m => Text(m.Groups[1].Value) is { } inner ? Inline(inner, depth + 1) : "", RegexOptions.Multiline);
    }
    static string Source(string pass) {
        const string defines = "#define FFX_GPU 1\n#define FFX_GLSL 1\n#define FFX_HALF 0\n#define FFX_FSR2_OPTION_UPSAMPLE_SAMPLERS_USE_DATA_HALF 0\n" +
            "#define FFX_FSR2_OPTION_ACCUMULATE_SAMPLERS_USE_DATA_HALF 0\n#define FFX_FSR2_OPTION_REPROJECT_SAMPLERS_USE_DATA_HALF 1\n" +
            "#define FFX_FSR2_OPTION_POSTPROCESSLOCKSTATUS_SAMPLERS_USE_DATA_HALF 0\n#define FFX_FSR2_OPTION_UPSAMPLE_USE_LANCZOS_TYPE 2\n" +
            "#define FFX_FSR2_OPTION_REPROJECT_USE_LANCZOS_TYPE 1\n#define FFX_FSR2_OPTION_HDR_COLOR_INPUT 1\n#define FFX_FSR2_OPTION_LOW_RESOLUTION_MOTION_VECTORS 1\n" +
            "#define FFX_FSR2_OPTION_JITTERED_MOTION_VECTORS 1\n#define FFX_FSR2_OPTION_INVERTED_DEPTH 0\n#define FFX_FSR2_OPTION_APPLY_SHARPENING 1\n";
        var s = Inline(pass);
        s = Once(s, "#version 450\n", "#version 450\n" + defines);
        s = s.Replace("#extension GL_GOOGLE_include_directive : require\n", "");
        // One descriptor set, pushed: the samplers after the pass's own bindings.
        s = Once(s, "set = 0, binding = 0)", "set = 0, binding = 30)"); s = Once(s, "set = 0, binding = 1)", "set = 0, binding = 31)");
        s = Regex.Replace(s, @"set\s*=\s*1\s*,", "set = 0,");
        // The formats of the images behind them, where AMD's differ or leave it to the application.
        s = Once(s, "FSR2_BIND_UAV_PREPARED_INPUT_COLOR, rgba16)", "FSR2_BIND_UAV_PREPARED_INPUT_COLOR, rgba16f)");
        s = Once(s, "FSR2_BIND_UAV_DILATED_DEPTH, r16f)", "FSR2_BIND_UAV_DILATED_DEPTH, r32f)");
        s = Once(s, "FSR2_BIND_UAV_UPSCALED_OUTPUT /* app controlled format */)", "FSR2_BIND_UAV_UPSCALED_OUTPUT, rgba16f)");
        // Where nothing opaque was drawn ENGINE_motion has no motion: that is as far away as can be and only turns with the camera.
        s = Once(s, "\t\tFfxFloat32    fViewSpaceToMetersFactor;\n", "\t\tFfxFloat32    fViewSpaceToMetersFactor;\n\t\tmat4 mFar;\n");
        s = Once(s, "\tFfxFloat32x2 fUvMotionVector = fSrcMotionVector * MotionVectorScale();\n",
            "\tif (fSrcMotionVector.x > " + NoMotion.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ") { vec2 fUv = (vec2(iPxDilatedMotionVectorPos) + 0.5) / vec2(RenderSize()); " +
            "vec4 fFar = cbFSR2.mFar * vec4(fUv * 2.0 - 1.0, 1.0, 1.0); return fFar.xy / fFar.w * 0.5 + 0.5 - fUv; }\n\tFfxFloat32x2 fUvMotionVector = fSrcMotionVector * MotionVectorScale();\n");
        return s;
    }
    static string Once(string s, string from, string to) {
        int at = s.IndexOf(from, StringComparison.Ordinal);
        if (at < 0) throw new ShaderError("FSR2 source is not the one expected: " + from.Trim());
        return s[..at] + to + s[(at + from.Length)..];
    }
}

/// <summary>What the page gives for one frame (js/motion.js upscalerOf): the words after the four texture ids.</summary>
[StructLayout(LayoutKind.Sequential)]
unsafe struct UpscaleFrame { public float JitterX, JitterY, Near, Far, FovY, DeltaMs, Sharpness; public int Reset; public fixed float FarMatrix[16]; public const int Words = 24; }

unsafe sealed partial class Executor {
    internal UpscaleCode UpscaleCode; readonly Dictionary<int, Upscaler> upscalers = new();
    sealed class UpImage { public Image Img; public DeviceMemory Mem; public ImageView View; public ImageView[] Levels; public uint W, H, Mips; }
    sealed class Upscaler {
        public uint Rw, Rh, Dw, Dh; public readonly Dictionary<string, UpImage> Images = new(); public bool Fresh = true, Odd; public float Jx, Jy, Phase; public int Frame;
    }
    DescriptorSetLayout[] upSets; PipelineLayout[] upLayouts; Pipeline[] upPipes; ShaderModule[] upModules; Sampler upPoint, upLinear;

    [StructLayout(LayoutKind.Sequential)]
    struct UpConstants {
        public int RenderW, RenderH, MaxW, MaxH, DisplayW, DisplayH, ColorW, ColorH, LumaW, LumaH, LumaLevel, Frame;
        public float Dz0, Dz1, Dz2, Dz3, Jx, Jy, Mx, My, Sx, Sy, Cx, Cy, PreExposure, LastPreExposure, TanHalf, Phase, Delta, DynamicRes, Metres, Pad; public fixed float Far[16];
    }

    UpImage UpNew(Upscaler u, string name, Format f, uint w, uint h, uint mips = 1) {
        var (img, mem) = g.CreateImage(ImageType.Type2D, f, w, h, 1, 1, mips, ImageUsageFlags.SampledBit | ImageUsageFlags.StorageBit | ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit, 0);
        var i = new UpImage { Img = img, Mem = mem, W = w, H = h, Mips = mips, View = g.CreateView(img, ImageViewType.Type2D, f, ImageAspectFlags.ColorBit, 0, mips, 0, 1) };
        i.Levels = mips == 1 ? [i.View] : Enumerable.Range(0, (int)mips).Select(k => g.CreateView(img, ImageViewType.Type2D, f, ImageAspectFlags.ColorBit, (uint)k, 1, 0, 1)).ToArray();
        var ib = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.General, Image = img,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, mips, 0, 1), SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, DstAccessMask = AccessFlags.TransferWriteBit };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &ib);
        return u.Images[name] = i;
    }
    void UpClear(UpImage i, float r = 0, float y = 0) {
        var c = new ClearColorValue(r, y, 0, 0); var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, i.Mips, 0, 1);
        vk.CmdClearColorImage(g.Cmd, i.Img, ImageLayout.General, &c, 1, &range);
    }
    void UpTable(UpImage i, short[] data) {
        ulong off = Stage(MemoryMarshal.AsBytes(data.AsSpan()).Length is var n ? (ulong)n : 0, out var p); MemoryMarshal.AsBytes(data.AsSpan()).CopyTo(new Span<byte>(p, n));
        var region = new BufferImageCopy { BufferOffset = off, ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new Extent3D(i.W, i.H, 1) };
#if ENGINE_ANDROID_DIAGNOSTICS
        g.Staging.UploadPending();
#endif
        vk.CmdCopyBufferToImage(g.Cmd, g.Staging.Buffer, i.Img, ImageLayout.General, 1, &region);
    }
    Upscaler UpCreate(uint rw, uint rh, uint dw, uint dh) {
        var u = new Upscaler { Rw = rw, Rh = rh, Dw = dw, Dh = dh };
        foreach (var n in new[] { "color1", "color2", "output" }) UpNew(u, n, Format.R16G16B16A16Sfloat, dw, dh);
        foreach (var n in new[] { "lock1", "lock2" }) UpNew(u, n, Format.R16G16Sfloat, dw, dh);
        foreach (var n in new[] { "luma1", "luma2" }) UpNew(u, n, Format.R8G8B8A8Unorm, dw, dh);
        UpNew(u, "newLocks", Format.R8Unorm, dw, dh);
        foreach (var n in new[] { "motion1", "motion2" }) UpNew(u, n, Format.R16G16Sfloat, rw, rh);
        UpNew(u, "prepared", Format.R16G16B16A16Sfloat, rw, rh); UpNew(u, "dilatedDepth", Format.R32Sfloat, rw, rh); UpNew(u, "lockLuma", Format.R16Sfloat, rw, rh);
        UpNew(u, "masks", Format.R8G8Unorm, rw, rh); UpNew(u, "mips", Format.R16Sfloat, rw / 2, rh / 2, (uint)BitOperations_Log2((int)Math.Max(rw / 2, rh / 2)) + 1);
        UpNew(u, "exposure", Format.R32G32Sfloat, 1, 1); UpNew(u, "none", Format.R8Unorm, 1, 1);
        foreach (var i in u.Images.Values) UpClear(i);
        foreach (var n in new[] { "nearest", "counter" }) { // the last frame's nearest depth starts far away (the bits of 1.0f)
            var i = UpNew(u, n, Format.R32Uint, n == "counter" ? 1 : rw, n == "counter" ? 1 : rh);
            var c = new ClearColorValue { Uint32_0 = n == "counter" ? 0 : 0x3F800000u }; var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            vk.CmdClearColorImage(g.Cmd, i.Img, ImageLayout.General, &c, 1, &range);
        }
        static double Lanczos2(double v) => Math.Abs(v) < 1e-6 ? 1 : Math.Sin(Math.PI * v) / (Math.PI * v) * (Math.Sin(0.5 * Math.PI * v) / (0.5 * Math.PI * v));
        UpTable(UpNew(u, "lanczos", Format.R16SNorm, 128, 1), Enumerable.Range(0, 128).Select(k => (short)Math.Round(Lanczos2(2.0 * k / 127) * 32767)).ToArray());
        UpTable(UpNew(u, "bias", Format.R16SNorm, 16, 16), MaximumBias.Select(v => (short)Math.Round(v / 2 * 32767)).ToArray());
        return u;
    }
    void UpDestroy(Upscaler u) {
        var all = u.Images.Values.ToArray();
        g.Later(() => { foreach (var i in all) { if (i.Mips > 1) foreach (var v in i.Levels) vk.DestroyImageView(g.Device, v, null); vk.DestroyImageView(g.Device, i.View, null); vk.DestroyImage(g.Device, i.Img, null); g.FreeMemory(i.Mem); } });
    }
    void UpPipelines() {
        int n = UpscaleCode.Passes.Length; upSets = new DescriptorSetLayout[n]; upLayouts = new PipelineLayout[n]; upPipes = new Pipeline[n]; upModules = new ShaderModule[n];
        Sampler Make(Filter f) {
            var ci = new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo, MagFilter = f, MinFilter = f, MipmapMode = SamplerMipmapMode.Nearest, MaxLod = 1000,
                AddressModeU = SamplerAddressMode.ClampToEdge, AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge };
            Sampler s; Gpu.Check(vk.CreateSampler(g.Device, &ci, null, &s)); return s;
        }
        upPoint = Make(Filter.Nearest); upLinear = Make(Filter.Linear);
        var b = stackalloc DescriptorSetLayoutBinding[32];
        for (int k = 0; k < n; k++) {
            var list = UpscaleCode.Bindings[k];
            for (int j = 0; j < list.Length; j++) b[j] = new(list[j].Binding, UpType(list[j].Name), 1, ShaderStageFlags.ComputeBit);
            b[list.Length] = new(30, DescriptorType.Sampler, 1, ShaderStageFlags.ComputeBit); b[list.Length + 1] = new(31, DescriptorType.Sampler, 1, ShaderStageFlags.ComputeBit);
            var sl = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, Flags = Gpu.DescriptorFlags, BindingCount = (uint)list.Length + 2, PBindings = b };
            DescriptorSetLayout set; Gpu.Check(vk.CreateDescriptorSetLayout(g.Device, &sl, null, &set)); upSets[k] = set;
            var pl = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &set };
            PipelineLayout layout; Gpu.Check(vk.CreatePipelineLayout(g.Device, &pl, null, &layout)); upLayouts[k] = layout;
            fixed (uint* words = UpscaleCode.Words[k]) {
                var mi = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)UpscaleCode.Words[k].Length * 4, PCode = words };
                ShaderModule module; Gpu.Check(vk.CreateShaderModule(g.Device, &mi, null, &module)); upModules[k] = module;
            }
            var ci = new ComputePipelineCreateInfo { SType = StructureType.ComputePipelineCreateInfo, Layout = layout,
                Stage = new PipelineShaderStageCreateInfo { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.ComputeBit, Module = upModules[k], PName = (byte*)Main } };
            upPipes[k] = g.CreateComputePipeline(&ci); PipelinesCreated++;
        }
    }
    static DescriptorType UpType(string name) => name.StartsWith("SRV_") ? DescriptorType.SampledImage : name.StartsWith("UAV_") ? DescriptorType.StorageImage : DescriptorType.UniformBuffer;
    void DisposeUpscale() {
        foreach (var u in upscalers.Values) UpDestroy(u);
        if (upPipes == null) return;
        for (int k = 0; k < upPipes.Length; k++) { vk.DestroyPipeline(g.Device, upPipes[k], null); vk.DestroyShaderModule(g.Device, upModules[k], null); vk.DestroyPipelineLayout(g.Device, upLayouts[k], null); vk.DestroyDescriptorSetLayout(g.Device, upSets[k], null); }
        vk.DestroySampler(g.Device, upPoint, null); vk.DestroySampler(g.Device, upLinear, null);
    }

    void Upscale(int colorId, int depthId, int motionId, int outId, in UpscaleFrame f) {
        if (colorId == 0) { if (upscalers.Remove(outId, out var gone)) UpDestroy(gone); return; }
        GlTexture color = textures[colorId], depth = textures[depthId], motion = textures[motionId], to = textures[outId];
        if (depth.W != color.W || depth.H != color.H || motion.W != color.W || motion.H != color.H || color.W > to.W || color.H > to.H || to.Fmt != Format.R16G16B16A16Sfloat)
            throw new Exception($"ENGINE_UPSCALE_TARGETS: colour {color.W}x{color.H}, depth {depth.W}x{depth.H} and motion {motion.W}x{motion.H} must have one size no larger than the RGBA16F output {to.W}x{to.H} {to.Fmt}");
        EndRendering(); Revive(to, true); BeforeTransfer();
        if (color.W < 128 || color.H < 128) { // a window made tiny: FSR's pyramid needs more, so only enlarged
            var whole = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1); var blit = new ImageBlit { SrcSubresource = whole, DstSubresource = whole };
            blit.SrcOffsets[1] = new Offset3D((int)color.W, (int)color.H, 1); blit.DstOffsets[1] = new Offset3D((int)to.W, (int)to.H, 1);
            vk.CmdBlitImage(g.Cmd, color.Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &blit, Filter.Linear);
            FullBarrier(); to.Written = -1; if (upscalers.Remove(outId, out var old)) UpDestroy(old); return;
        }
        if (upPipes == null) UpPipelines();
        if (upscalers.TryGetValue(outId, out var u) && (u.Rw != color.W || u.Rh != color.H || u.Dw != to.W || u.Dh != to.H)) { UpDestroy(u); u = null; }
        if (u == null) upscalers[outId] = u = UpCreate(color.W, color.H, to.W, to.H);
        string now = u.Odd ? "1" : "2", last = u.Odd ? "2" : "1"; // written now, read as the last frame's
        bool reset = u.Fresh || f.Reset != 0; float phases = (int)(8 * MathF.Pow((float)u.Dw / u.Rw, 2));
        if (reset) {
            foreach (var n in new[] { "lock1", "lock2", "color1", "color2", "mips" }) UpClear(u.Images[n]);
            UpClear(u.Images["exposure"], -1, 1e8f); u.Frame = 0; u.Phase = phases;
        } else { u.Frame++; u.Phase += Math.Sign(phases - u.Phase); }
        if (u.Fresh) { u.Jx = f.JitterX; u.Jy = f.JitterY; }
        FullBarrier();

        const int lumaLevel = 4; float q = f.Far / (f.Near - f.Far), cot = 1 / MathF.Tan(f.FovY / 2), aspect = (float)u.Rw / u.Rh;
        var c = new UpConstants {
            RenderW = (int)u.Rw, RenderH = (int)u.Rh, MaxW = (int)u.Rw, MaxH = (int)u.Rh, DisplayW = (int)u.Dw, DisplayH = (int)u.Dh, ColorW = (int)u.Rw, ColorH = (int)u.Rh,
            LumaW = (int)(u.Rw / (2 << lumaLevel)), LumaH = (int)(u.Rh / (2 << lumaLevel)), LumaLevel = lumaLevel, Frame = u.Frame,
            Dz0 = -q, Dz1 = q * f.Near, Dz2 = aspect / cot, Dz3 = 1 / cot, Jx = f.JitterX, Jy = f.JitterY, Mx = 1, My = -1, // ENGINE_motion has y down
            Sx = (float)u.Rw / u.Dw, Sy = (float)u.Rh / u.Dh, Cx = (u.Jx - f.JitterX) / u.Rw, Cy = (u.Jy - f.JitterY) / u.Rh,
            PreExposure = 1, LastPreExposure = 1, TanHalf = MathF.Tan(f.FovY / 2) * aspect, Phase = u.Phase, Delta = Math.Clamp(f.DeltaMs / 1000, 0, 1), Metres = 1
        };
        for (int k = 0; k < 16; k++) c.Far[k] = f.FarMatrix[k];
        uint gx = (u.Rw + 63) / 64, gy = (u.Rh + 63) / 64;
        var spd = stackalloc uint[8] { Math.Min(12u, (uint)BitOperations_Log2((int)Math.Max(u.Rw, u.Rh))), gx * gy, 0, 0, u.Rw, u.Rh, 0, 0 };
        float sharp = MathF.Pow(2, -(2 - 2 * Math.Clamp(f.Sharpness, 0, 1))); uint half = Half(sharp);
        var rcas = stackalloc uint[4] { BitConverter.SingleToUInt32Bits(sharp), half | half << 16, 0, 0 };
        ulong align = Math.Max(16, g.Props.Limits.MinUniformBufferOffsetAlignment); g.Uniforms.Reserve((ulong)sizeof(UpConstants) + 3 * align + 64);
        ulong Put(void* from, int size) { ulong at = UniformAlloc((ulong)size); System.Buffer.MemoryCopy(from, g.Uniforms.Ptr + at, size, size); return at; }
        ulong atFrame = Put(&c, sizeof(UpConstants)), atSpd = Put(spd, 32), atRcas = Put(rcas, 16);

        ImageView View(string name) => name switch {
            "SRV_INPUT_COLOR" => color.View, "SRV_INPUT_DEPTH" => depth.View, "SRV_INPUT_MOTION_VECTORS" => motion.View,
            "SRV_INPUT_EXPOSURE" or "SRV_AUTO_EXPOSURE" or "UAV_AUTO_EXPOSURE" => u.Images["exposure"].View,
            "SRV_REACTIVE_MASK" or "SRV_TRANSPARENCY_AND_COMPOSITION_MASK" => u.Images["none"].View,
            "SRV_RECONSTRUCTED_PREV_NEAREST_DEPTH" or "UAV_RECONSTRUCTED_PREV_NEAREST_DEPTH" => u.Images["nearest"].View,
            "SRV_DILATED_MOTION_VECTORS" or "UAV_DILATED_MOTION_VECTORS" => u.Images["motion" + now].View, "SRV_PREVIOUS_DILATED_MOTION_VECTORS" => u.Images["motion" + last].View,
            "SRV_DILATED_DEPTH" or "UAV_DILATED_DEPTH" => u.Images["dilatedDepth"].View, "SRV_DILATED_REACTIVE_MASKS" or "UAV_DILATED_REACTIVE_MASKS" => u.Images["masks"].View,
            "SRV_PREPARED_INPUT_COLOR" or "UAV_PREPARED_INPUT_COLOR" => u.Images["prepared"].View, "SRV_LOCK_INPUT_LUMA" or "UAV_LOCK_INPUT_LUMA" => u.Images["lockLuma"].View,
            "SRV_NEW_LOCKS" or "UAV_NEW_LOCKS" => u.Images["newLocks"].View, "SRV_LOCK_STATUS" => u.Images["lock" + last].View, "UAV_LOCK_STATUS" => u.Images["lock" + now].View,
            "SRV_INTERNAL_UPSCALED" => u.Images["color" + last].View, "UAV_INTERNAL_UPSCALED" or "SRV_RCAS_INPUT" => u.Images["color" + now].View,
            "SRV_LUMA_HISTORY" => u.Images["luma" + last].View, "UAV_LUMA_HISTORY" => u.Images["luma" + now].View,
            "SRV_LANCZOS_LUT" => u.Images["lanczos"].View, "SRV_UPSCALE_MAXIMUM_BIAS_LUT" => u.Images["bias"].View, "SRV_SCENE_LUMINANCE_MIPS" => u.Images["mips"].View,
            "UAV_EXPOSURE_MIP_LUMA_CHANGE" => u.Images["mips"].Levels[lumaLevel], "UAV_EXPOSURE_MIP_5" => u.Images["mips"].Levels[5],
            "UAV_SPD_GLOBAL_ATOMIC" => u.Images["counter"].View, "UAV_UPSCALED_OUTPUT" => u.Images["output"].View,
            _ when name.StartsWith("UAV_") => u.Images["none"].View, _ => u.Images["none"].View // names AMD keeps in the list and no longer reads
        };
        var writes = stackalloc WriteDescriptorSet[32]; var images = stackalloc DescriptorImageInfo[32]; var blocks = stackalloc DescriptorBufferInfo[32];
        for (int k = 0; k < upPipes.Length; k++) {
            var (x, y) = k switch { 0 => (gx, gy), 4 => ((u.Dw + 7) / 8, (u.Dh + 7) / 8), 5 => ((u.Dw + 15) / 16, (u.Dh + 15) / 16), _ => ((u.Rw + 7) / 8, (u.Rh + 7) / 8) };
            var list = UpscaleCode.Bindings[k]; uint n = 0;
            foreach (var (name, binding) in list) {
                var type = UpType(name);
                writes[n] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = binding, DescriptorCount = 1, DescriptorType = type, PImageInfo = &images[n], PBufferInfo = &blocks[n] };
                if (type == DescriptorType.UniformBuffer) blocks[n] = name == "CB_SPD" ? new(g.Uniforms.Buffer, atSpd, 32) : name == "CB_RCAS" ? new(g.Uniforms.Buffer, atRcas, 16) : new(g.Uniforms.Buffer, atFrame, (ulong)sizeof(UpConstants));
                else images[n] = new(default, View(name), ImageLayout.General);
                n++;
            }
            foreach (var (s, binding) in new[] { (upPoint, 30u), (upLinear, 31u) }) {
                images[n] = new(s, default, ImageLayout.Undefined);
                writes[n] = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = binding, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &images[n] }; n++;
            }
            Mark("fsr2 " + UpscaleCode.Passes[k]);
            vk.CmdBindPipeline(g.Cmd, PipelineBindPoint.Compute, upPipes[k]);
            g.PushDescriptors(upLayouts[k], upSets[k], n, writes, PipelineBindPoint.Compute);
            vk.CmdDispatch(g.Cmd, x, y, 1); Dispatches++;
            FullBarrier();
        }
        var layers = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var copy = new ImageCopy { SrcSubresource = layers, DstSubresource = layers, Extent = new Extent3D(u.Dw, u.Dh, 1) };
        Mark("fsr2 copy");
        vk.CmdCopyImage(g.Cmd, u.Images["output"].Img, ImageLayout.General, to.Img, ImageLayout.General, 1, &copy);
        FullBarrier(); to.Written = -1; Mark("after fsr2");
        u.Fresh = false; u.Odd = !u.Odd; u.Jx = f.JitterX; u.Jy = f.JitterY;
    }

    // ffx_fsr2_maximum_bias.h
    static readonly float[] MaximumBias = [
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.876f, 1.809f, 1.772f, 1.753f, 1.748f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.869f, 1.801f, 1.764f, 1.745f, 1.739f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.976f, 1.841f, 1.774f, 1.737f, 1.716f, 1.71f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.914f, 1.784f, 1.716f, 1.673f, 1.649f, 1.641f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.793f, 1.676f, 1.604f, 1.562f, 1.54f, 1.533f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.802f, 1.619f, 1.536f, 1.492f, 1.467f, 1.454f, 1.449f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.812f, 1.575f, 1.496f, 1.456f, 1.432f, 1.416f, 1.408f, 1.405f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.555f, 1.479f, 1.438f, 1.413f, 1.398f, 1.387f, 1.381f, 1.379f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.812f, 1.555f, 1.474f, 1.43f, 1.404f, 1.387f, 1.376f, 1.368f, 1.363f, 1.362f,
        2.0f, 2.0f, 2.0f, 2.0f, 2.0f, 1.802f, 1.575f, 1.479f, 1.43f, 1.401f, 1.382f, 1.369f, 1.36f, 1.354f, 1.351f, 1.35f,
        2.0f, 2.0f, 1.976f, 1.914f, 1.793f, 1.619f, 1.496f, 1.438f, 1.404f, 1.382f, 1.367f, 1.357f, 1.349f, 1.344f, 1.341f, 1.34f,
        1.876f, 1.869f, 1.841f, 1.784f, 1.676f, 1.536f, 1.456f, 1.413f, 1.387f, 1.369f, 1.357f, 1.347f, 1.341f, 1.336f, 1.333f, 1.332f,
        1.809f, 1.801f, 1.774f, 1.716f, 1.604f, 1.492f, 1.432f, 1.398f, 1.376f, 1.36f, 1.349f, 1.341f, 1.335f, 1.33f, 1.328f, 1.327f,
        1.772f, 1.764f, 1.737f, 1.673f, 1.562f, 1.467f, 1.416f, 1.387f, 1.368f, 1.354f, 1.344f, 1.336f, 1.33f, 1.326f, 1.323f, 1.323f,
        1.753f, 1.745f, 1.716f, 1.649f, 1.54f, 1.454f, 1.408f, 1.381f, 1.363f, 1.351f, 1.341f, 1.333f, 1.328f, 1.323f, 1.321f, 1.32f,
        1.748f, 1.739f, 1.71f, 1.641f, 1.533f, 1.449f, 1.405f, 1.379f, 1.362f, 1.35f, 1.34f, 1.332f, 1.327f, 1.323f, 1.32f, 1.319f
    ];
}
