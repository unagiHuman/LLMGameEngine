using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly int[] RawTexelChannels = [1, 2, 4];
    private const int RawTexelWidth = 4, RawTexelHeight = 3;

    private static ShaderExpr<ShaderFloat2> RawTexelCoordinate(RenderShaderBuilder shader, bool invalid)
    {
        var graph = shader.Graph;
        graph.RegisterNative(new("rawTexelCorner", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("bad", ShaderValueType.Float)],
            "(bad>0.5?(uv.x<0.5?(uv.y<0.5?float2(0.5,0.0):float2(-1.0,0.0)):(uv.y<0.5?float2(4.0,0.0):float2(0.0,3.0))):(uv.x<0.5?float2(0.0):float2(3.0,2.0)))",
            [ShaderStage.Compute], ["float32"]));
        return graph.Call<ShaderFloat2>("rawTexelCorner", new("<RawBufferTexelProbe>"),
            ShaderValue.From(graph.Input<ShaderFloat2>("uv")), ShaderValue.From(shader.Uniform("badCoordinate", invalid ? 1f : 0f).Expression));
    }

    private static RenderColor RawBufferTexelCompose(RenderAuthoringComposer composer, bool invalid)
    {
        var source = composer.Forward("scene", "world", "view");
        var producer = new RenderShaderBuilder(RenderShaderKind.Compute); var pg = producer.Graph;
        pg.RegisterNative(new("rawTexelData", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], "float4(floor(uv.x*4.0)+1.0,floor(uv.y*3.0)+5.0,0.25,-0.5)",
            [ShaderStage.Compute], ["float32"]));
        var definition = producer.Build("rawTexelProducer", pg.Call<ShaderFloat4>("rawTexelData", new("<RawBufferTexelProbe>"),
            ShaderValue.From(pg.Input<ShaderFloat2>("uv"))));
        var buffers = new List<RenderStorageBuffer>();
        foreach (int channels in RawTexelChannels)
        {
            var buffer = composer.Resources.StorageBuffer("raw-texels-" + channels, new(RawTexelWidth, RawTexelHeight), format: (RenderBufferFormat)channels);
            composer.Compute("raw-texel-producer-" + channels, buffer, definition); buffers.Add(buffer);
            var reader = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = reader.Graph;
            var coordinate = RawTexelCoordinate(reader, invalid);
            var value = graph.LoadBufferTexel(reader.Buffer("texels", buffer, TextureFilter.Linear, TextureAddress.Repeat), coordinate);
            var output = composer.Resources.StorageBuffer("raw-read-" + channels, RenderBufferExtent.Render);
            composer.Compute("raw-texel-reader-" + channels, output, reader.Build("rawTexelReader", value));
        }
        var color = new RenderShaderBuilder(); var cg = color.Graph; var texel = RawTexelCoordinate(color, invalid);
        var values = buffers.Select((buffer, index) => cg.LoadBufferTexel(color.Buffer("texels" + index, buffer,
            TextureFilter.Linear, TextureAddress.Repeat), texel)).ToArray();
        cg.RegisterNative(new("rawTexelDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("r", ShaderValueType.Float4), new("rg", ShaderValueType.Float4), new("rgba", ShaderValueType.Float4)],
            "float4(r.x*0.0625,(rg.x+rg.y)*0.03125,rgba.z+rgba.w*0.25,1.0)", [ShaderStage.Compute], ["float32"]));
        return composer.Color("raw-texel-display", source.Color, color.Build("rawTexelColor",
            cg.Call<ShaderFloat4>("rawTexelDisplay", new("<RawBufferTexelProbe>"), values.Select(value => ShaderValue.From(value)).ToArray())));
    }

    private static void NumericBufferTexelGpuChecks(ShaderDevelopmentCooker cooker, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderSceneFrame scene, PipelineReport report, string output)
    {
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects);
        var input = scene.ToForwardFrameInput();
        try
        {
            var accepted = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => RawBufferTexelCompose(c, false), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(accepted, report);
            Check("raw-texel-packed-public-gpu-apply", accepted.Applied, string.Join(";", accepted.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var tensors = new Dictionary<string, float[]>();
            foreach (int channels in RawTexelChannels)
            {
                string producerId = "user-buffer-raw-texels-" + channels, readerId = "user-buffer-raw-read-" + channels;
                var producer = session.ReadPipelineTensor(producerId); var reader = session.ReadPipelineTensor(readerId);
                tensors.Add(producerId, producer); tensors.Add(readerId, reader);
                bool exactProducer = producer.Length == RawTexelWidth * RawTexelHeight * channels;
                for (int y = 0; y < RawTexelHeight; y++) for (int x = 0; x < RawTexelWidth; x++) for (int c = 0; c < channels; c++)
                {
                    int i = (y * RawTexelWidth + x) * channels + c;
                    float expected = c == 0 ? x + 1f : c == 1 ? y + 5f : c == 2 ? .25f : -.5f;
                    exactProducer &= i < producer.Length && BitConverter.SingleToInt32Bits(producer[i]) == BitConverter.SingleToInt32Bits(expected);
                }
                Check("raw-texel-packed-producer-bits-" + channels, exactProducer, "Independent integer/dyadic oracle checks every tightly packed R32/RG32/RGBA32 element.");
                bool exactReader = reader.Length == settings.RenderWidth * settings.RenderHeight * 4;
                for (int y = 0; y < settings.RenderHeight; y++) for (int x = 0; x < settings.RenderWidth; x++) for (int c = 0; c < 4; c++)
                {
                    bool last = (x + .5f) / settings.RenderWidth >= .5f;
                    float expected = c >= channels ? 0f : c == 0 ? last ? 4f : 1f : c == 1 ? last ? 7f : 5f : c == 2 ? .25f : -.5f;
                    int i = (y * settings.RenderWidth + x) * 4 + c;
                    exactReader &= i < reader.Length && BitConverter.SingleToInt32Bits(reader[i]) == BitConverter.SingleToInt32Bits(expected);
                }
                Check("raw-texel-strict-corner-bits-" + channels, exactReader,
                    "Every pixel reads exact (0,0) or (width-1,height-1); missing channels are zero and Linear/Repeat binding metadata does not interpolate or wrap raw texels.");
            }
            var display = session.ReadPipelineTensor("user-color-raw-texel-display"); tensors.Add("user-color-raw-texel-display", display);
            bool exactDisplay = display.Length == settings.RenderWidth * settings.RenderHeight * 4;
            for (int y = 0; y < settings.RenderHeight; y++) for (int x = 0; x < settings.RenderWidth; x++) for (int c = 0; c < 4; c++)
            {
                bool last = (x + .5f) / settings.RenderWidth >= .5f;
                float expected = c == 0 ? (last ? 4f : 1f) * .0625f : c == 1 ? (last ? 11f : 6f) * .03125f : c == 2 ? .125f : 1f;
                int i = (y * settings.RenderWidth + x) * 4 + c;
                exactDisplay &= i < display.Length && BitConverter.SingleToInt32Bits(display[i]) == BitConverter.SingleToInt32Bits(expected);
            }
            Check("raw-texel-color-consumer-bits", exactDisplay, "The actual HDR Color expression consumes all three packed formats through the public raw-load operation.");
            var captured = session.Capture(input); byte[] payload = job.SaveCurrent(session);
            File.WriteAllBytes(Path.Combine(output, "raw-buffer-texel.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload); int cooks = cooker.CookCount;
            using (var restored = owned.CreateRenderer())
            {
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check("raw-texel-owned-cold-all-bits", cold.ColorRgba.SequenceEqual(captured.ColorRgba)
                        && tensors.All(t => MemoryMarshal.AsBytes(t.Value.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(restored.ReadPipelineTensor(t.Key).AsSpan())))
                        && cooker.CookCount == cooks && payload.Length <= DevelopmentPipelinePackage.MaximumBytes,
                        "Saved IR20, packed descriptors and cooked Shader products regenerate every tensor bit and displayed byte in a fresh GPU owner without Cook.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, scene, "world", settings, effects,
                c => RawBufferTexelCompose(c, true), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(rejected, report);
            File.WriteAllLines(Path.Combine(output, "raw-buffer-texel-invalid-diagnostics.ndjson"), rejected.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("raw-texel-invalid-quadrants-old-hold", !rejected.Applied && rejected.Diagnostics.Any(d => d.Code == "COLOR_PASS_NONFINITE_RESULT")
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(payload)
                && session.Capture(input).ColorRgba.SequenceEqual(captured.ColorRgba)
                && tensors.All(t => MemoryMarshal.AsBytes(t.Value.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(session.ReadPipelineTensor(t.Key).AsSpan()))),
                "One GPU candidate distributes fractional, negative, x=width and y=height coordinates across four UV quadrants; strict raw-load failure preserves the accepted Revision, owned package, tensors and pixels.");
            var ordinary = session.Draw(input);
            Check("raw-texel-ordinary-no-image-transfer", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Accepted ordinary raw-load Draw transfers no image or tensor bytes.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }
}
