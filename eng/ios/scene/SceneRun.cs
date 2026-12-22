using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.Scene;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace IosScene;

/// <summary>The parts of the scene check that run the same way on an iPhone and on a Mac.</summary>
internal static class SceneRun
{
    /// <summary>The scene of Samples.SceneWindow after 400 physics ticks, seen by a camera of the given aspect.</summary>
    internal sealed class Scene : IDisposable
    {
        private readonly PrimitiveScene game = SceneGame.Create();
        private readonly RenderSceneBuilder builder;
        private readonly PrimitiveRenderBinding physics;
        private readonly float aspect;
        private readonly bool physicsRuns;
        private int frame;

        /// <param name="aspect">Width over height of the image.</param>
        /// <param name="boxes">Extra still boxes, at most 960, each with its own pair of mesh and material, so that each one is a draw of its own. With
        /// any, the physics stands still: this scene measures drawing.</param>
        internal Scene(float aspect, int boxes = 0)
        {
            this.aspect = aspect; physicsRuns = boxes == 0;
            for (int n = 0; n < 400; n++) game.Session.Step();
            builder = new RenderSceneBuilder().AddCamera("main", Camera(0));
            physics = game.Bind(builder, "primitives");
            physics.Synchronize();
            if (boxes == 0) return;
            // Eight meshes and 120 materials stay inside the default registration limits; every pair is a draw of its own.
            var meshes = Enumerable.Range(0, 8).Select(n => builder.CreateGeometry(PrimitiveFactory.Box("small" + n, Fix64.Parse("0.12"), Fix64.Parse("0." + (110 + 5 * n)), Fix64.Parse("0.12")).Mesh)).ToArray();
            var materials = Enumerable.Range(0, (boxes + 7) / 8).Select(n => builder.CreateMaterial(new ForwardMaterial("m" + n, new(.2f + .006f * n, .5f, .9f - .006f * n, 1), 0, .5f, [255, 255, 255, 255], new string('0', 64), "SceneRun"))).ToArray();
            int side = (int)Math.Ceiling(Math.Sqrt(boxes));
            for (int n = 0; n < boxes; n++)
            {
                float x = n % side / (float)side, z = n / side / (float)side;
                builder.CreateInstance("box" + n, meshes[n % 8], materials[n / 8], Matrix4x4.CreateTranslation(-3.6f + 7.2f * x, 2.2f + .5f * MathF.Sin(9 * x + 7 * z), -2.7f + 5.4f * z), checked((uint)(1000 + n)), true);
            }
        }

        private ForwardCamera Camera(double angle)
        {
            var eye = new Vector3((float)(8.6 * Math.Sin(angle + 0.62)), 3.5f, (float)(8.6 * Math.Cos(angle + 0.62)));
            var target = new Vector3(0, .8f, 0);
            var camera = ForwardCamera.Create(eye, target, new(5, 7, 4), Vector3.Zero) with { Ambient = .35f };
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, aspect, .1f, 100); projection.M22 = -projection.M22;
            return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
        }

        /// <summary>One physics tick and one camera step, then the frame to draw.</summary>
        internal ForwardFrameInput Next()
        {
            if (physicsRuns) { game.Session.Step(); physics.Synchronize(); }
            frame++;
            builder.SetCamera("main", Camera(frame / 240.0));
            string state = "{\"tick\":" + game.Session.Tick + ",\"frame\":" + frame + "}", hash = Hash(System.Text.Encoding.UTF8.GetBytes(state));
            return builder.BuildFrame(new("ios-scene", hash, state, hash, hash, checked((int)game.Session.Tick), 1, 1), "main", shadowEnabled: true).ToForwardFrameInput();
        }

        public void Dispose() => physics.Dispose();
    }

    internal static ForwardShaderPaths Shaders(string folder)
    {
        string At(string name) => Path.Combine(folder, name);
        return new(At("forward.vert.spv"), At("forward.frag.spv"), At("shadow.vert.spv"), At("ui.vert.spv"), At("ui.frag.spv"), At("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(At("material-default/package.json")) };
    }

    /// <summary>Draws one frame without a window, writes offscreen.png and offscreen.json and returns a one-line summary.</summary>
    internal static string Offscreen(string shaders, string output)
    {
        using var scene = new Scene(16f / 9);
        var clock = Stopwatch.StartNew();
        var renderer = ForwardRenderer.CreateDefaultPresentation(Shaders(shaders), 1920, 1080, profileInitialization: true);
        double create = clock.Elapsed.TotalMilliseconds;
        ForwardFrameCapture image; double first; var gpu = new List<double>(); RendererInitializationTiming[] startup;
        try
        {
            startup = renderer.InitializationTimings();
            clock.Restart(); image = renderer.Capture(scene.Next()); first = clock.Elapsed.TotalMilliseconds;
            using var other = new Scene(16f / 9);
            for (int n = 0; n < 60; n++)
            {
                var capture = renderer.Capture(other.Next());
                if (n >= 20 && capture.PassTimings.All(pass => pass.GpuMilliseconds is not null)) gpu.Add(capture.PassTimings.Sum(pass => pass.GpuMilliseconds!.Value));
            }
        }
        finally { renderer.Dispose(); }
        var resources = renderer.Resources();
        if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("RESOURCES_RETAINED");
        Png.Write(Path.Combine(output, "offscreen.png"), image.ColorRgba, image.Width, image.Height);
        string color = Hash(image.ColorRgba), ids = Hash(MemoryMarshal.AsBytes(image.ObjectIds.AsSpan())), depth = Hash(MemoryMarshal.AsBytes(image.Depth.AsSpan()));
        gpu.Sort();
        WriteJson(Path.Combine(output, "offscreen.json"), json =>
        {
            json.WriteNumber("width", image.Width); json.WriteNumber("height", image.Height);
            json.WriteString("colorSha256", color); json.WriteString("objectIdSha256", ids); json.WriteString("depthSha256", depth);
            json.WriteNumber("drawCalls", image.DrawCalls); json.WriteNumber("createMs", create); json.WriteNumber("firstCaptureMs", first);
            if (gpu.Count > 0) { json.WriteNumber("gpuMedianMs", gpu[gpu.Count / 2]); json.WriteNumber("gpuMaxMs", gpu[^1]); }
            json.WriteStartObject("startup"); foreach (var stage in startup.GroupBy(value => value.Stage)) json.WriteNumber(stage.Key, stage.Sum(value => value.Milliseconds)); json.WriteEndObject();
        });
        return $"offscreen {image.Width}x{image.Height} draws {image.DrawCalls} color {color[..12]} ids {ids[..12]} create {create:F0} ms first {first:F0} ms gpu {(gpu.Count > 0 ? gpu[gpu.Count / 2].ToString("F2") : "-")} ms";
    }

    /// <summary>GPU time of the scene with many draws at 1920x1080, without a window.</summary>
    internal static string Many(string shaders, string output, int boxes)
    {
        using var scene = new Scene(16f / 9, boxes);
        var renderer = ForwardRenderer.CreateDefaultPresentation(Shaders(shaders), 1920, 1080);
        var gpu = new List<double>(); var cpu = new List<double>(); ForwardFrameCapture image;
        try
        {
            image = renderer.Capture(scene.Next());
            for (int n = 0; n < 40; n++)
            {
                var timings = renderer.Capture(scene.Next()).PassTimings; if (n < 10) continue;
                cpu.Add(timings.Sum(pass => pass.CpuRecordMilliseconds));
                if (timings.All(pass => pass.GpuMilliseconds is not null)) gpu.Add(timings.Sum(pass => pass.GpuMilliseconds!.Value));
            }
        }
        finally { renderer.Dispose(); }
        Png.Write(Path.Combine(output, $"many-{boxes}.png"), image.ColorRgba, image.Width, image.Height);
        gpu.Sort(); cpu.Sort();
        return $"many {boxes} draws {image.DrawCalls} color {Hash(image.ColorRgba)[..12]} record {cpu[cpu.Count / 2]:F2} ms gpu {(gpu.Count > 0 ? gpu[gpu.Count / 2].ToString("F2") : "-")} ms";
    }

    /// <summary>Writes the device's Vulkan features, extensions, formats and limits, to compare an iPhone with a Mac.</summary>
    internal static unsafe void Facts(string library, string file)
    {
        using var vk = new Vk(new Library(library));
        uint version = 0; vk.EnumerateInstanceVersion(ref version);
        var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Vk.MakeVersion(1, 1, 0) };
        nint name = Marshal.StringToHGlobalAnsi("VK_KHR_portability_enumeration"); byte* names = (byte*)name;
        uint count = 0; vk.EnumerateInstanceExtensionProperties((byte*)null, ref count, null);
        var instanceExtensions = new ExtensionProperties[count];
        fixed (ExtensionProperties* p = instanceExtensions) vk.EnumerateInstanceExtensionProperties((byte*)null, ref count, p);
        var instanceNames = instanceExtensions.Select(value => SilkMarshal.PtrToString((nint)value.ExtensionName)!).Order(StringComparer.Ordinal).ToArray();
        bool portability = instanceNames.Contains("VK_KHR_portability_enumeration");
        var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application,
            Flags = portability ? InstanceCreateFlags.EnumeratePortabilityBitKhr : 0, EnabledExtensionCount = portability ? 1u : 0, PpEnabledExtensionNames = &names };
        Check(vk.CreateInstance(in create, null, out var instance));
        try
        {
            count = 0; Check(vk.EnumeratePhysicalDevices(instance, ref count, null));
            var devices = new PhysicalDevice[count];
            fixed (PhysicalDevice* p = devices) Check(vk.EnumeratePhysicalDevices(instance, ref count, p));
            var device = devices[0];
            vk.GetPhysicalDeviceProperties(device, out var properties); vk.GetPhysicalDeviceFeatures(device, out var features); vk.GetPhysicalDeviceMemoryProperties(device, out var memory);
            count = 0; vk.EnumerateDeviceExtensionProperties(device, (byte*)null, ref count, null);
            var extensions = new ExtensionProperties[count];
            fixed (ExtensionProperties* p = extensions) vk.EnumerateDeviceExtensionProperties(device, (byte*)null, ref count, p);
            string deviceName = SilkMarshal.PtrToString((nint)properties.DeviceName)!; var facts = properties; var heaps = memory;
            WriteJson(file, json =>
            {
                json.WriteString("device", deviceName); json.WriteString("deviceType", facts.DeviceType.ToString());
                json.WriteString("instanceVersion", Version(version)); json.WriteString("deviceVersion", Version(facts.ApiVersion)); json.WriteString("driverVersion", facts.DriverVersion.ToString());
                Strings(json, "instanceExtensions", instanceNames);
                Strings(json, "deviceExtensions", extensions.Select(value => SilkMarshal.PtrToString((nint)value.ExtensionName)!).Order(StringComparer.Ordinal));
                // The two structures hold only 32-bit booleans and numbers; the names come from Vulkan's own order.
                json.WriteStartObject("features");
                foreach (var (key, value) in Features(features)) json.WriteBoolean(key, value);
                json.WriteEndObject();
                var limits = facts.Limits;
                json.WriteStartObject("limits");
                json.WriteNumber("maxImageDimension2D", limits.MaxImageDimension2D); json.WriteNumber("maxImageDimensionCube", limits.MaxImageDimensionCube); json.WriteNumber("maxImageArrayLayers", limits.MaxImageArrayLayers);
                json.WriteNumber("maxUniformBufferRange", limits.MaxUniformBufferRange); json.WriteNumber("maxStorageBufferRange", limits.MaxStorageBufferRange); json.WriteNumber("maxPushConstantsSize", limits.MaxPushConstantsSize);
                json.WriteNumber("maxMemoryAllocationCount", limits.MaxMemoryAllocationCount); json.WriteNumber("maxBoundDescriptorSets", limits.MaxBoundDescriptorSets);
                json.WriteNumber("maxPerStageDescriptorSamplers", limits.MaxPerStageDescriptorSamplers); json.WriteNumber("maxPerStageDescriptorSampledImages", limits.MaxPerStageDescriptorSampledImages);
                json.WriteNumber("maxPerStageDescriptorStorageBuffers", limits.MaxPerStageDescriptorStorageBuffers); json.WriteNumber("maxPerStageDescriptorStorageImages", limits.MaxPerStageDescriptorStorageImages); json.WriteNumber("maxPerStageResources", limits.MaxPerStageResources);
                json.WriteNumber("maxVertexInputAttributes", limits.MaxVertexInputAttributes); json.WriteNumber("maxFragmentOutputAttachments", limits.MaxFragmentOutputAttachments); json.WriteNumber("maxColorAttachments", limits.MaxColorAttachments);
                json.WriteNumber("maxComputeSharedMemorySize", limits.MaxComputeSharedMemorySize); json.WriteNumber("maxComputeWorkGroupInvocations", limits.MaxComputeWorkGroupInvocations);
                json.WriteNumber("maxSamplerAnisotropy", limits.MaxSamplerAnisotropy); json.WriteNumber("minUniformBufferOffsetAlignment", limits.MinUniformBufferOffsetAlignment); json.WriteNumber("minStorageBufferOffsetAlignment", limits.MinStorageBufferOffsetAlignment);
                json.WriteString("framebufferColorSampleCounts", limits.FramebufferColorSampleCounts.ToString()); json.WriteNumber("timestampPeriod", limits.TimestampPeriod); json.WriteBoolean("timestampComputeAndGraphics", limits.TimestampComputeAndGraphics);
                json.WriteEndObject();
                json.WriteStartArray("memoryHeaps"); for (int n = 0; n < heaps.MemoryHeapCount; n++) json.WriteStringValue($"{heaps.MemoryHeaps[n].Size} {heaps.MemoryHeaps[n].Flags}"); json.WriteEndArray();
                json.WriteStartArray("memoryTypes"); for (int n = 0; n < heaps.MemoryTypeCount; n++) json.WriteStringValue($"heap {heaps.MemoryTypes[n].HeapIndex} {heaps.MemoryTypes[n].PropertyFlags}"); json.WriteEndArray();
                json.WriteStartObject("formats");
                foreach (var format in new[] { Format.R8G8B8A8Unorm, Format.R8G8B8A8Srgb, Format.B8G8R8A8Unorm, Format.R16G16B16A16Sfloat, Format.R32G32B32A32Sfloat, Format.R16G16Sfloat, Format.R32Sfloat, Format.R32Uint,
                    Format.B10G11R11UfloatPack32, Format.A2B10G10R10UnormPack32, Format.D32Sfloat, Format.D32SfloatS8Uint, Format.D24UnormS8Uint, Format.D16Unorm, Format.BC1RgbaUnormBlock, Format.BC5UnormBlock, Format.BC6HUfloatBlock, Format.BC7UnormBlock,
                    Format.Astc4x4UnormBlock, Format.Etc2R8G8B8A8UnormBlock })
                {
                    vk.GetPhysicalDeviceFormatProperties(device, format, out var support);
                    json.WriteString(format.ToString(), support.OptimalTilingFeatures.ToString());
                }
                json.WriteEndObject();
            });
        }
        finally { vk.DestroyInstance(instance, null); Marshal.FreeHGlobal(name); }
    }

    private static IEnumerable<(string, bool)> Features(PhysicalDeviceFeatures f) =>
    [
        ("robustBufferAccess", f.RobustBufferAccess), ("fullDrawIndexUint32", f.FullDrawIndexUint32), ("imageCubeArray", f.ImageCubeArray), ("independentBlend", f.IndependentBlend), ("geometryShader", f.GeometryShader),
        ("tessellationShader", f.TessellationShader), ("sampleRateShading", f.SampleRateShading), ("multiDrawIndirect", f.MultiDrawIndirect), ("drawIndirectFirstInstance", f.DrawIndirectFirstInstance), ("depthClamp", f.DepthClamp),
        ("depthBiasClamp", f.DepthBiasClamp), ("fillModeNonSolid", f.FillModeNonSolid), ("samplerAnisotropy", f.SamplerAnisotropy), ("textureCompressionETC2", f.TextureCompressionEtc2), ("textureCompressionASTC_LDR", f.TextureCompressionAstcLdr),
        ("textureCompressionBC", f.TextureCompressionBC), ("occlusionQueryPrecise", f.OcclusionQueryPrecise), ("pipelineStatisticsQuery", f.PipelineStatisticsQuery), ("vertexPipelineStoresAndAtomics", f.VertexPipelineStoresAndAtomics),
        ("fragmentStoresAndAtomics", f.FragmentStoresAndAtomics), ("shaderStorageImageExtendedFormats", f.ShaderStorageImageExtendedFormats), ("shaderStorageImageReadWithoutFormat", f.ShaderStorageImageReadWithoutFormat),
        ("shaderStorageImageWriteWithoutFormat", f.ShaderStorageImageWriteWithoutFormat), ("shaderClipDistance", f.ShaderClipDistance), ("shaderFloat64", f.ShaderFloat64), ("shaderInt64", f.ShaderInt64), ("shaderInt16", f.ShaderInt16),
    ];

    private static string Version(uint value) => $"{value >> 22 & 0x7f}.{value >> 12 & 0x3ff}.{value & 0xfff}";
    private static void Check(Result result) { if (result != Result.Success) throw new InvalidOperationException("VULKAN_" + result); }
    private static void Strings(Utf8JsonWriter json, string key, IEnumerable<string> values) { json.WriteStartArray(key); foreach (string value in values) json.WriteStringValue(value); json.WriteEndArray(); }
    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static void WriteJson(string file, Action<Utf8JsonWriter> body)
    {
        using var stream = File.Create(file); using var json = new Utf8JsonWriter(stream, new() { Indented = true });
        json.WriteStartObject(); body(json); json.WriteEndObject();
    }

    private sealed class Library(string path) : INativeContext
    {
        private readonly nint handle = NativeLibrary.Load(path);
        public nint GetProcAddress(string proc, int? slot = null) => NativeLibrary.GetExport(handle, proc);
        public bool TryGetProcAddress(string proc, out nint address, int? slot = null) => NativeLibrary.TryGetExport(handle, proc, out address);
        public void Dispose() => NativeLibrary.Free(handle);
    }
}
