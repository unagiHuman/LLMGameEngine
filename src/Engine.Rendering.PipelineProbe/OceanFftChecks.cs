using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static OceanFftDefinition FftDefinition(int resolution = 16, int seed = 7) => OceanFftAuthoring.Build(new()
    {
        Resolution = resolution, Size = new(5f, 4f), MaximumAmplitude = .65f,
        WindDirection = new(1f, .3f), WindSpeed = 12f, ShortWaveDamping = .025f, Seed = seed
    });

    internal static void OceanFftCpuChecks()
    {
        var fft = FftDefinition(); var duplicate = FftDefinition(); var other = FftDefinition(seed: 8);
        Check("water-fft-cpu-seeded-spectrum", fft.InitialSpectrum.ContentSha256 == duplicate.InitialSpectrum.ContentSha256
            && fft.InitialSpectrum.ContentSha256 != other.InitialSpectrum.ContentSha256 && fft.InitialSpectrum.ColorSpace == TextureColorSpace.Data,
            "A seeded Phillips spectrum is owned as signed16 numerical RGBA8 data once; per-frame animation neither regenerates nor uploads it.");
        Check("water-fft-cpu-layout-budget", fft.Grid.VertexCount == 17 * 17 && fft.Grid.BufferExtent == new RenderBufferExtent(34, 17)
            && fft.ComputePassCount == 10 && fft.LogicalBufferBytes == 9 * 16 * 16 * 16 + 17 * 17 * 32
            && FftDefinition(8).ComputePassCount == 8 && fft.HeightBound <= fft.Settings.MaximumAmplitude,
            "N16 is ten ordinary retained Compute/Buffer producers, including vertex packing; no extra pair resources or implicit profile expansion.");
        var generated = ComputeShaderAuthoring.Generate(fft.Shader.Program);
        Check("water-fft-cpu-evolution-typed", generated.Success && fft.Shader.Program.Resources.Length == 1
            && fft.Shader.Program.NativeFunctions.Any(f => f.Name == "oceanFftEvolve")
            && fft.Shader.Program.Parameters.Count(p => p.Kind == "uniform") == 1,
            "Typed numerical spectral evolution owns an explicit immutable data texture and one Time Uniform.");
        var values = fft.WithTime(.75f);
        Check("water-fft-cpu-time-ir", ReferenceEquals(values.Program, fft.Shader.Program) && values.Uniforms[fft.Time.Name][0] == .75f
            && fft.Shader.Uniforms[fft.Time.Name][0] == 0f, "Only the seed evolution Uniform changes; FFT stages remain identical Cook products.");
        bool envelope = true, finite = true; float motion = 0, periodicError = 0, normalDerivative = 0;
        foreach (float time in new[] { -86400f, 0f, .37f, .75f, 86400f })
        {
            for (int z = 0; z <= fft.Settings.Resolution; z++) for (int x = 0; x <= fft.Settings.Resolution; x++)
            {
                var v = fft.EvaluateVertex(x, z, time); var p = v.Position;
                envelope &= p.X >= fft.Bounds.Minimum.X && p.Y >= fft.Bounds.Minimum.Y && p.Z >= fft.Bounds.Minimum.Z
                    && p.X <= fft.Bounds.Maximum.X && p.Y <= fft.Bounds.Maximum.Y && p.Z <= fft.Bounds.Maximum.Z;
                finite &= float.IsFinite(v.Normal.X) && float.IsFinite(v.Normal.Y) && float.IsFinite(v.Normal.Z) && v.Normal.Y > 0
                    && MathF.Abs(v.Normal.Length() - 1f) < 1e-6f;
            }
            for (int z = 0; z <= fft.Settings.Resolution; z++)
            {
                var left = fft.EvaluateVertex(0, z, time); var right = fft.EvaluateVertex(fft.Settings.Resolution, z, time);
                periodicError = MathF.Max(periodicError, MathF.Abs(left.Position.Y - right.Position.Y));
                periodicError = MathF.Max(periodicError, Vector3.Distance(left.Normal, right.Normal));
            }
        }
        for (int z = 1; z < fft.Settings.Resolution; z += 3) for (int x = 1; x < fft.Settings.Resolution; x += 3)
        {
            var uv = new Vector2((float)x / fft.Settings.Resolution, (float)z / fft.Settings.Resolution);
            var a = fft.Evaluate(uv, 0f); var b = fft.Evaluate(uv, .75f); motion = MathF.Max(motion, Vector3.Distance(a.Position, b.Position));
            const float epsilon = .0005f;
            var dx = fft.Evaluate(uv + new Vector2(epsilon, 0), .37f).Position - fft.Evaluate(uv - new Vector2(epsilon, 0), .37f).Position;
            var dz = fft.Evaluate(uv + new Vector2(0, epsilon), .37f).Position - fft.Evaluate(uv - new Vector2(0, epsilon), .37f).Position;
            normalDerivative = MathF.Max(normalDerivative, Vector3.Distance(Vector3.Normalize(Vector3.Cross(dz, dx)), fft.Evaluate(uv, .37f).Normal));
        }
        Check("water-fft-cpu-dft-bounds", envelope && finite && motion > .01f,
            "Independent double DFT remains in the all-time decoded-spectrum amplitude envelope and produces changing heights with finite upward unit normals.");
        Check("water-fft-cpu-periodic-seam", periodicError < 1e-6f,
            "Both duplicate patch-edge knots have the same height and spectral derivative normal; maximum=" + periodicError.ToString("R", CultureInfo.InvariantCulture));
        Check("water-fft-cpu-spectral-normal-derivative", normalDerivative < .0003f,
            "Spectral slopes agree with independent symmetric position differences; maximum=" + normalDerivative.ToString("R", CultureInfo.InvariantCulture));
        var flat = OceanFftAuthoring.Build(new() { MaximumAmplitude = 0f });
        Check("water-fft-cpu-zero-spectrum", flat.HeightBound == 0f && flat.EvaluateVertex(3, 5, .75f).Normal == Vector3.UnitY
            && flat.EvaluateVertex(3, 5, .75f).Position.Y == flat.Settings.Origin.Y,
            "An explicitly zero amplitude keeps a finite flat stream with no random residual elevation.");
        Reject("water-fft-cpu-resolution", () => OceanFftAuthoring.Build(new() { Resolution = 12 }));
        Reject("water-fft-cpu-zero-wind", () => OceanFftAuthoring.Build(new() { WindDirection = Vector2.Zero }));
        Reject("water-fft-cpu-amplitude", () => OceanFftAuthoring.Build(new() { MaximumAmplitude = -1f }));
        Reject("water-fft-cpu-time", () => fft.WithTime(float.PositiveInfinity));
    }

    private static RenderSceneFrame FftScene(string hash, OceanFftDefinition fft, RenderShaderDefinition material)
    {
        var camera = ForwardCamera.Create(new(3.5f, 2.8f, 4f), Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.1f, (float)OceanWidth / OceanHeight, .1f, 30f); projection.M22 = -projection.M22;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, Vector3.Zero, Vector3.UnitY) * projection };
        var scene = new RenderSceneBuilder().AddMesh(fft.CreateGeometry("water")).AddOpaqueMaterial("water-material", new(.025f, .09f, .14f, 1), 0f, .09f);
        scene.BindMaterialProgram("water-material", material.MaterialBinding("waterSurface"));
        return scene.AddInstance("ocean", "water", "water-material", Matrix4x4.Identity, 1, false).AddCamera("view", camera)
            .BuildFrame(Input(hash).Binding, "view", shadowEnabled: false, instanced: false);
    }

    private static float[] FftReference(OceanFftDefinition fft, float time)
    {
        var result = new float[fft.Grid.VertexCount * 8]; int index = 0;
        for (int z = 0; z < fft.Grid.Height; z++) for (int x = 0; x < fft.Grid.Width; x++)
        {
            var v = fft.EvaluateVertex(x, z, time);
            result[index++] = v.Position.X; result[index++] = v.Position.Y; result[index++] = v.Position.Z; result[index++] = v.Normal.X;
            result[index++] = v.Normal.Y; result[index++] = v.Normal.Z; result[index++] = v.Uv.X; result[index++] = v.Uv.Y;
        }
        return result;
    }

    internal static void OceanFftGpuChecks(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var job = new RenderAuthoringJob(cooker);
        var fft = FftDefinition(); var material = OceanReflectiveMaterial(); var scene = FftScene(report.BuildHash, fft, material); var input = scene.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects); OceanFftComposition? composition = null;
        try
        {
            var result = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
            { composition = fft.Compose(c, "fft", "water"); c.Material("waterSurface", material); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(result, report); Check("water-fft-gpu-public-apply", result.Applied, string.Join(";", result.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var vertexResource = composition!.Vertices.ResourceId; var spatialResource = composition.SpatialBuffer.ResourceId;
            float[] Oracle(string id, float time)
            {
                var values = session.ReadPipelineTensor(vertexResource); var expected = FftReference(fft, time); double max = 0;
                for (int i = 0; i < Math.Min(values.Length, expected.Length); i++) max = Math.Max(max, Math.Abs((double)values[i] - expected[i]));
                Check(id, values.Length == expected.Length && values.All(float.IsFinite) && max < .00015d,
                    "Every actual GPU radix-2 vertex component agrees with independent double DFT; max=" + max.ToString("R", CultureInfo.InvariantCulture));
                return values;
            }
            var before = Oracle("water-fft-gpu-cold-dft", 0f); var first = session.Capture(input);
            SaveCompositionCapture("ocean-fft-time-0", first, report, output);
            int cooks = cooker.CookCount; long objects = session.Resources().Created;
            job.SetParameters(session, session.Revision, composition.TimePassId, fft.WithTime(.75f)); var ordinary = session.Draw(input);
            Check("water-fft-gpu-time-no-cook-transfer", cooks == cooker.CookCount && objects == session.Resources().Created && ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "Changing one seed Time Uniform executes retained row/column FFT stages with no new Cook/native object or ordinary image/tensor readback.");
            var after = Oracle("water-fft-gpu-animated-dft", .75f); var spatial = session.ReadPipelineTensor(spatialResource);
            float imaginary = 0; for (int i = 1; i < spatial.Length; i += 4) imaginary = MathF.Max(imaginary, MathF.Abs(spatial[i]));
            Check("water-fft-gpu-hermitian-real", imaginary < 1e-6f && spatial.All(float.IsFinite),
                "Hermitian evolution yields a real periodic height signal after the actual inverse FFT; imaginary max=" + imaginary.ToString("R", CultureInfo.InvariantCulture));
            var animated = session.Capture(input); SaveCompositionCapture("ocean-fft-time-075", animated, report, output);
            Check("water-fft-gpu-animation", !MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.AsSpan()))
                && !first.ColorRgba.SequenceEqual(animated.ColorRgba), "Both retained GPU geometry and reflective raster change with spectral time evolution.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "ocean-fft.dpv"), saved);
            using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
            {
                try
                {
                    var frame = cold.CaptureComposition(scene, "world"); var vertices = cold.ReadPipelineTensor(vertexResource);
                    Check("water-fft-gpu-owned-cold", frame.ColorRgba.SequenceEqual(animated.ColorRgba)
                        && MemoryMarshal.AsBytes(vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.AsSpan())) && cooker.CookCount == cooks,
                        "Owned seed texture, ten Cook products and accepted current Time regenerate exact vertices and pixels on a new GPU owner without compiler fallback; bytes=" + saved.Length);
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("water-fft-gpu-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "The actual FFT and compiler-free cold owners reclaim all tracked pipelines, seed textures and retained stage buffers.");
    }
}
