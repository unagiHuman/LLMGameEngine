using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderDeviceCapabilities VfxHeatFacts() => new("declared heat fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false);
    private static void VfxHeatCpu(RenderAuthoringJob job, string output)
    {
        var options = new HeatDistortionOptions(); options.Validate();
        Reject("heat-options-nonfinite", () => (options with { Radii = new(float.NaN, 1, 1) }).Validate());
        Reject("heat-options-zero-radius", () => (options with { Radii = new(0, 1, 1) }).Validate());
        Reject("heat-options-offset-budget", () => (options with { MaximumOffsetPixels = 8.01f }).Validate());
        Reject("heat-options-center-bound", () => (options with { Center = new(1000001, 0, 0) }).Validate());
        Reject("heat-options-distance-budget", () => (options with { MaximumDistance = 1000001 }).Validate());
        var fixture = new VfxHeatFixture(); var build = job.Build(fixture.Compose, RenderTargetProfile.WindowsLight, VfxHeatFacts());
        Check("heat-public-recipe-cook", build.Succeeded, string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = build.RequirePlan();
        Check("heat-one-pass-zero-history", plan.Inspect().Count(p => p.Id == "user-focused-heat") == 1
            && plan.InspectHistory().Length == 0 && fixture.Heat!.Options.MaximumOffsetPixels == 8,
            "The artistically bounded heat recipe is one ordinary HDR Color pass with no History; the extra numerical depth witness belongs only to this fixture.");
        Reject("heat-values-time-nonfinite", () => fixture.Heat!.WithValues(float.NaN, 1));
        Reject("heat-values-strength-range", () => fixture.Heat!.WithValues(0, 1.1f));
        var foreign = job.Build(c => { var view = c.Forward("scene", "world", "view"); return HeatDistortionAuthoring.Build(c, "foreign-heat", view.Color, new ColorPipelineBuilder().SceneDepth).Color; },
            RenderTargetProfile.WindowsLight, VfxHeatFacts());
        Check("heat-foreign-depth-owner", !foreign.Succeeded && foreign.Diagnostics.Any(d => d.Code == "COLOR_PLAN_OWNER"),
            "The Depth and HDR handles must belong to the same declared composition.");
        var encoded = job.Build(c => { var view = c.Forward("scene", "world", "view"); return HeatDistortionAuthoring.Build(c, "encoded-heat", c.Resources.ToneMap("early-tone", view.Color), view.Depth).Color; },
            RenderTargetProfile.WindowsLight, VfxHeatFacts());
        Check("heat-encoded-source-rejected", !encoded.Succeeded && encoded.Diagnostics.Any(d => d.Code == "COLOR_PLAN_SPACE"),
            "Distortion acts on linear HDR before Tone/encoding.");
        File.WriteAllText(Path.Combine(output, "heat-plan.json"), ColorPipelineJson.Write(plan));
    }

    private sealed class VfxHeatFixture
    {
        internal HeatDistortionComposition? Heat;
        internal RenderColor? Signal;
        internal RenderStorageBuffer? Depth;
        internal readonly HeatDistortionOptions Options = new() { Center = Vector3.Zero, Radii = new(1.4f, 1.1f, .7f), MaximumOffsetPixels = 8, MaximumDistance = 20 };
        internal RenderColor Compose(RenderAuthoringComposer c)
        {
            var view = c.Forward("scene", "world", "view");
            var witness = new RenderShaderBuilder(RenderShaderKind.Compute); var wg = witness.Graph;
            var depth = wg.SampleDepth(witness.Depth("heatSceneDepth", view.Depth), wg.Input<ShaderFloat2>("uv"));
            Depth = c.Resources.StorageBuffer("heat-depth-witness", RenderBufferExtent.Render, lifetime: RenderResourceLifetime.Retained);
            c.Compute("heat-depth-witness", Depth, witness.Build("heatDepthWitnessMain", wg.Compose(wg.Broadcast(depth), wg.Constant(1f))));
            var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
            var z = g.SampleDepth(b.Depth("heatSignalDepth", view.Depth), uv);
            var world = RenderViewShader.Reconstruct(g, uv, z).WorldPosition;
            g.EnsureNative(new("heatKnownPattern", ShaderValueType.Float4, ShaderSemantic.LinearColor,
                [new("uv", ShaderValueType.Float2), new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
                "float4(world.z>1.0?float3(0.0,0.0,8.0):float3(1.5+sin(uv.x*83.0+uv.y*13.0),0.9+0.7*cos(uv.y*71.0),0.3+0.2*sin(uv.x*19.0)),0.25+0.5*uv.x)",
                [ShaderStage.Compute], ["float32"]));
            Signal = c.Color("heat-known-source", view.Color, b.Build("heatKnownSourceMain", g.Call<ShaderFloat4>("heatKnownPattern", null, ShaderValue.From(uv), ShaderValue.From(world))));
            Heat = HeatDistortionAuthoring.Build(c, "focused-heat", Signal, view.Depth, Options); return Heat.Color;
        }
        internal static ForwardCamera Camera(int width, int height, bool ortho)
        {
            var eye = new Vector3(0, 0, 4); var target = Vector3.Zero;
            var p = ortho ? Matrix4x4.CreateOrthographic(4.8f, 3.2f, .1f, 10) : Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, (float)width / height, .1f, 10);
            p.M22 = -p.M22;
            return ForwardCamera.Create(eye, target, new(2, 4, 3), Vector3.Zero) with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * p, Orthographic = ortho };
        }
        internal static RenderSceneFrame Frame(string identity, ForwardCamera camera) => new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("heat-background", -2)).AddMesh(ForwardGeometry.Quad("heat-foreground", 2))
            .AddOpaqueMaterial("heat-solid", Vector4.One)
            .AddInstance("heat-background", "heat-background", "heat-solid", Matrix4x4.CreateScale(12, 12, 1), 1, false)
            .AddInstance("heat-foreground", "heat-foreground", "heat-solid", Matrix4x4.CreateScale(6, 6, 1) * Matrix4x4.CreateTranslation(-3.045f, 0, 0), 2, false)
            .AddCamera("view", camera).BuildFrame(Input(identity).Binding, "view", shadowEnabled: false);
    }

    private static void VfxHeatGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(97, 65, 97, 65);
        foreach (bool ortho in new[] { true, false })
        {
            string name = ortho ? "heat-ortho" : "heat-perspective"; var fixture = new VfxHeatFixture(); var camera = VfxHeatFixture.Camera(97, 65, ortho);
            var frame = VfxHeatFixture.Frame(report.BuildHash, camera); var input = frame.ToForwardFrameInput(); using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo;
                var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, fixture.Compose, RenderTargetProfile.WindowsLight); AtmosphereTeardowns(applied, report);
                Check(name + "-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                session.Draw(input); var signal = session.ReadPipelineTensor(fixture.Signal!.ResourceId); var zero = session.ReadPipelineTensor(fixture.Heat!.Color.ResourceId);
                Check(name + "-zero-exact", SameBits(signal, zero), "Zero strength preserves every current HDR RGBA bit.");
                var witness = session.ReadPipelineTensor(fixture.Depth!.ResourceId); var depth = witness.Where((_, i) => i % 4 == 0).ToArray();
                var expectedDepth = VfxHeatDepth(camera, 97, 65); var expectedSignal = VfxHeatSignal(expectedDepth, 97, 65, ortho);
                Check(name + "-known-planes", expectedDepth.Zip(depth, (a, b) => Math.Abs(a - b)).Max() < .000003,
                    "Independent inverse projection/intersection identifies the closer left plane and the background plane, including non-square image edges.");
                Check(name + "-known-hdr-source", expectedSignal.Zip(signal, (a, b) => Math.Abs(a - b)).Max() < .00015,
                    "Known synthetic HDR radiance and varying alpha agree independently before heat is applied.");
                int protectedBoundary = 0, originalForeground = 0, changed = 0;
                foreach (float time in new[] { .125f, .625f })
                {
                    job.SetParameters(session, session.Revision, fixture.Heat.PassId, fixture.Heat.WithValues(time, 1)); session.Draw(input);
                    var actual = session.ReadPipelineTensor(fixture.Heat.Color.ResourceId);
                    var expected = VfxHeatOracle(camera, signal, depth, 97, 65, fixture.Options, time, out var boundary, out var foreground, out var modified);
                    protectedBoundary += boundary; originalForeground += foreground; changed += modified;
                    double maximumError=0;int worst=0;
                    for(int j=0;j<actual.Length;j++){double error=Math.Abs(expected[j]-actual[j]);if(error>maximumError){maximumError=error;worst=j;}}
                    if(maximumError>=.003)
                    {
                        foreach(var pair in new[]{("actual",actual),("expected",expected),("source",signal),("depth",depth)})
                            File.WriteAllBytes(Path.Combine(output,name+"-"+time+"-"+pair.Item1+".f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(pair.Item2.AsSpan()).ToArray());
                    }
                    Check(name + "-independent-warp-" + time, actual.All(float.IsFinite)
                        && maximumError < .003,
                        FormattableString.Invariant($"Independent near-plane ray/ellipsoid/opaque clipping/waves/4 donor centres/Clamp bilinear composition; abs tolerance .003, no production ray helper called. MaximumError={maximumError}; pixel=({worst/4%97},{worst/4/97}); channel={worst%4}; actual={actual[worst]}; expected={expected[worst]}."));
                    Check(name + "-alpha-exact-" + time, Enumerable.Range(0, 97 * 65).All(i => BitConverter.SingleToInt32Bits(actual[i * 4 + 3]) == BitConverter.SingleToInt32Bits(signal[i * 4 + 3])),
                        "Warp changes only RGB; current pixel alpha is retained bit for bit.");
                    Check(name + "-foreground-exact-" + time, Enumerable.Range(0, 97 * 65).Where(i => depth[i] < (ortho ? .3f : .96f))
                        .All(i => Enumerable.Range(0, 4).All(c => BitConverter.SingleToInt32Bits(actual[i * 4 + c]) == BitConverter.SingleToInt32Bits(signal[i * 4 + c]))),
                        "Opaque pixels in front of the plume retain exact incoming color.");
                }
                Check(name + "-fixture-exercises-four-donor-boundary", protectedBoundary >= 2 && originalForeground > 100 && changed > 100,
                    "Known near-foreground bilinear donor cases=" + protectedBoundary + ", original foreground=" + originalForeground + ", warped interior=" + changed + "; zero cases cannot pass protection vacuously.");
                var normal = session.Draw(input);
                Check(name + "-normal-transfer-zero", normal.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Ordinary draws request no host pixel or particle transfer.");
                var accepted = session.ReadPipelineTensor(fixture.Heat.Color.ResourceId); byte[] saved = job.SaveCurrent(session); long revision = session.Revision;
                var failed = job.TryApply(session, revision, frame, "world", settings, effects,
                    c => { var view = c.Forward("scene", "world", "view"); return HeatDistortionAuthoring.Build(c, "invalid-heat", view.Color, view.Depth, new() { MaximumOffsetPixels = float.NaN }).Color; }, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(failed, report);
                Check(name + "-failed-candidate-retains-owner", !failed.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved), "Invalid options retain accepted revision and owned product.");
                session.Draw(input); Check(name + "-failed-candidate-retains-pixels", SameBits(accepted, session.ReadPipelineTensor(fixture.Heat.Color.ResourceId)), "The old exact artistically distorted image remains drawable after refusal.");
                SaveCompositionCapture(name, session.Capture(input), report, output);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        Check("heat-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0), "Accepted and rejected preparation owners reclaim all tracked native resources.");
    }

    private static Vector3 VfxHeatUnproject(Matrix4x4 inverse, Vector2 uv, float depth)
    { var p = Vector4.Transform(new Vector4(uv.X * 2 - 1, uv.Y * 2 - 1, depth, 1), inverse); return new(p.X / p.W, p.Y / p.W, p.Z / p.W); }
    private static float[] VfxHeatDepth(ForwardCamera camera, int width, int height)
    {
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_HEAT_CAMERA"); var values = new float[width * height];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            var uv = new Vector2((x + .5f) / width, (y + .5f) / height); var near = VfxHeatUnproject(inverse, uv, 0); var far = VfxHeatUnproject(inverse, uv, .5f);
            var direction = Vector3.Normalize(far - near); var foreground = near + direction * ((2 - near.Z) / direction.Z);
            float z = foreground.X <= -.045f && MathF.Abs(foreground.Y) <= 3 ? 2 : -2;
            var world = near + direction * ((z - near.Z) / direction.Z); var clip = Vector4.Transform(new Vector4(world, 1), camera.ViewProjection); values[y * width + x] = clip.Z / clip.W;
        }
        return values;
    }
    private static float[] VfxHeatSignal(float[] depth, int width, int height, bool ortho)
    {
        var result = new float[width * height * 4];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4; float u = (x + .5f) / width, v = (y + .5f) / height;
            var rgb = depth[y * width + x] < (ortho ? .3f : .96f) ? new Vector3(0, 0, 8) : new Vector3(1.5f + MathF.Sin(u * 83 + v * 13), .9f + .7f * MathF.Cos(v * 71), .3f + .2f * MathF.Sin(u * 19));
            result[i] = rgb.X; result[i + 1] = rgb.Y; result[i + 2] = rgb.Z; result[i + 3] = .25f + .5f * u;
        }
        return result;
    }
    private static float[] VfxHeatOracle(ForwardCamera camera, float[] source, float[] depth, int width, int height, HeatDistortionOptions options, float time,
        out int boundary, out int foreground, out int modified)
    {
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_HEAT_CAMERA"); var result = new float[source.Length]; boundary = foreground = modified = 0;
        (Vector3 Origin, Vector3 Direction, Vector2 Span, float Mask) Ray(Vector2 uv)
        {
            int x = Math.Min(width - 1, (int)(Math.Clamp(uv.X, 0, 1) * width)), y = Math.Min(height - 1, (int)(Math.Clamp(uv.Y, 0, 1) * height));
            var origin = VfxHeatUnproject(inverse, uv, 0);
            // Recover forward from the independent inverse projection. ForwardCamera.ViewDirection
            // stores target-to-eye, so using it directly would point an orthographic ray backward.
            var direction = camera.Orthographic ? Vector3.Normalize(VfxHeatUnproject(inverse, uv, .5f) - origin) : Vector3.Normalize(origin - camera.Eye);
            double distance = depth[y * width + x] == 1 ? options.MaximumDistance : Math.Min(options.MaximumDistance, Vector3.Dot(VfxHeatUnproject(inverse, uv, depth[y * width + x]) - origin, direction));
            var p = (origin - options.Center) / options.Radii; var d = direction / options.Radii;
            double a = Vector3.Dot(d, d), b = Vector3.Dot(p, d), c = Vector3.Dot(p, p) - 1, discriminant = b * b - a * c;
            var span = discriminant > 0 && a > 1e-8 ? new Vector2((float)Math.Max(0, (-b - Math.Sqrt(discriminant)) / a), (float)Math.Max(0, Math.Min(distance, (-b + Math.Sqrt(discriminant)) / a))) : Vector2.Zero;
            return (origin, direction, span, Math.Clamp((span.Y - span.X) / (2 * options.Radii.X), 0, 1));
        }
        double Sample(double px, double py, int channel)
        {
            int x = (int)Math.Floor(px), y = (int)Math.Floor(py); double tx = px - x, ty = py - y;
            double At(int a, int b) => source[(Math.Clamp(b, 0, height - 1) * width + Math.Clamp(a, 0, width - 1)) * 4 + channel];
            return ((1 - tx) * At(x, y) + tx * At(x + 1, y)) * (1 - ty) + ((1 - tx) * At(x, y + 1) + tx * At(x + 1, y + 1)) * ty;
        }
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4; var uv = new Vector2((x + .5f) / width, (y + .5f) / height); var original = Ray(uv);
            var p = original.Origin + original.Direction * ((original.Span.X + original.Span.Y) * .5f);
            float wx = .55f * MathF.Sin(p.Y * 17 + p.X * 13 - time * 5.7f) + .3f * MathF.Sin(p.Y * 29 - p.Z * 11 - time * 8.3f) + .15f * MathF.Sin(p.X * 41 + p.Z * 23 + time * 2.1f);
            float wy = .35f * MathF.Sin(p.Y * 23 + p.X * 19 - time * 7.1f); float scale = original.Mask * options.MaximumOffsetPixels;
            var q = Vector2.Clamp(uv + new Vector2(wx / width, wy / height) * scale, Vector2.Zero, Vector2.One); var nearest = Ray(q);
            float mask = original.Mask; double px = q.X * width - .5, py = q.Y * height - .5; int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py);
            for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
                mask = Math.Min(mask, Ray(new Vector2((Math.Clamp(ix + dx, 0, width - 1) + .5f) / width, (Math.Clamp(iy + dy, 0, height - 1) + .5f) / height)).Mask);
            if (original.Mask > .02f && nearest.Mask > .02f && mask == 0) boundary++;
            if (original.Mask == 0 && depth[y * width + x] < (camera.Orthographic ? .3f : .96f)) foreground++;
            double change = 0;
            for (int channel = 0; channel < 3; channel++)
            {
                double value = scale == 0 ? source[i + channel] : source[i + channel] + (Sample(px, py, channel) - source[i + channel]) * mask;
                result[i + channel] = (float)value; change = Math.Max(change, Math.Abs(value - source[i + channel]));
            }
            if (change > .001) modified++; result[i + 3] = source[i + 3];
        }
        return result;
    }
}
