using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxImpact;

internal static partial class Program
{
    private static readonly List<object> checks = [];
    private static readonly List<ForwardNativeResources> teardowns = [];
    private static void Check(string name, bool success, string detail)
    {
        checks.Add(new { name, success, detail });
        if (!success) throw new InvalidOperationException(name + ": " + detail);
    }
    private static bool Refuses(Action action) { try { action(); return false; } catch (RenderContractException) { return true; } }
    private static bool Same(float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static void Collect(RenderAuthoringApplyResult r)
    {
        if (r.Application?.PreviousTeardown is { } old) teardowns.Add(old);
        if (r.Application?.CandidateTeardown is { } rejected) teardowns.Add(rejected);
    }
    public static int Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        if (Directory.Exists(output)) throw new InvalidOperationException("Fresh output required.");
        Directory.CreateDirectory(output); string selectedSample = args.Length > 2 ? args[2] : "all";
        if (selectedSample is not ("all" or "impact" or "explosion")) throw new ArgumentException("Unknown sample.");
        string status = "failed"; string? failure = null;
        try {
            if (selectedSample != "explosion") RunImpact(root, Path.Combine(output, "impact"));
            if (selectedSample != "impact") RunExplosion(root, Path.Combine(output, "explosion"));
            Check("all-native-owners-reclaimed", teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted, rejected and cold owners reclaim tracked resources.");
            status = "passed";
        } catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { status, failure, selectedSample,
            scope = "Sample-only impact and explosion; accepted Core/Rendering/Vulkan reused. Windows CoreCLR HDR Forward GPU1.", checks, teardowns }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(status + " " + Path.Combine(output, "report.json")); return status == "passed" ? 0 : 1;
    }
    private static void RunImpact(string root, string output)
    {
        Directory.CreateDirectory(output); var lab = new ImpactLabScene(new string('a', 64)); var geometry = lab.Geometry;
        var mesh = geometry.CreateMesh("impact-mesh"); mesh.Validate();
        Check("impact-fixed-topology", mesh.Vertices.Length == 512 && mesh.Indices.Length == 984 && Marshal.SizeOf<ForwardVertex>() == 32,
            "64 spark quads, two connected 48-segment rings, two flashes and two tracers in one 32-byte indexed mesh.");
        Check("impact-finite-clock-contract", new[] { float.NaN, float.PositiveInfinity, -.001f, 86401f }.All(t =>
            Refuses(() => new ImpactGeometry(t)) && Refuses(() => lab.Input(t)) && Refuses(() => lab.FrameAt(t, 0, 192, 128))
            && Refuses(() => lab.FrameAt(0, t, 192, 128))) && Refuses(() => ImpactGeometry.Start(2)) && Refuses(() => ImpactGeometry.SparkLife(32)),
            "Unsupported clocks, event and spark indices are refused.");
        var profile = new RenderTargetProfile("windows-vfx-impact", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
        var facts = new RenderDeviceCapabilities("declared impact fixture", "1.3", true, true, true, true, true,
            8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, features: ["forward-additive-hdr-v1"]);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), null, ShaderCookReflectionEncoding.CompactJson);
        var job = new RenderAuthoringJob(cooker); var built = job.Build(lab.Compose, profile, facts);
        Check("impact-public-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = built.RequirePlan(); string json = ColorPipelineJson.Write(plan), path = Path.Combine(output, "plan.json"); File.WriteAllText(path, json);
        Check("impact-owned-plan-and-budgets", ColorPipelineJson.Write(ColorPipelineJson.Load(path)) == json && plan.Inspect().Length <= 24
            && plan.InspectHistory().Length == 0 && plan.ShaderPackage(geometry.PassId).Program.NativeFunctions.Length <= 32,
            "Owned plan roundtrips, existing Pass/Native limits retained; no History.");
        cooker.BeginJob(); var paths = Paths(root); var settings = new RenderPipelineSettings(192, 128, 192, 128);
        var effects = Effects(root); using var session = job.CreateSession(paths, settings, effects);
        try {
            var applied = job.TryApply(session, session.Revision, lab.Frame(0, 192, 128), "world", settings, effects, lab.Compose, profile); Collect(applied);
            Check("impact-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Message)));
            string resource = lab.Vertices!.ResourceId; int cooks = cooker.CookCount; bool finite = true, bounds = true, dead = true, ordinary = true; double error = 0; int active = 0;
            foreach (float time in new[] { 0f, .48f, .69f, .83f, 1.05f, 1.34f, 2f, 2.84f, 3.08f, 3.3f, 3.7f, 4f, 6f }) {
                var input = lab.FrameAt(time, 1.2f, 192, 128).ToForwardFrameInput(); job.SetParameters(session, session.Revision, geometry.PassId, lab.Input(time));
                var drawn = session.Draw(input); ordinary &= drawn.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && cooker.CookCount == cooks;
                var actual = session.ReadPipelineTensor(resource); finite &= actual.All(float.IsFinite);
                for (int v = 0; v < 512; v++) {
                    int i = v * 8; var p = new Vector3(actual[i], actual[i + 1], actual[i + 2]); var n = new Vector3(actual[i + 3], actual[i + 4], actual[i + 5]);
                    finite &= Math.Abs(n.LengthSquared() - 1) < .001;
                    bounds &= p.X >= geometry.Bounds.Minimum.X && p.X <= geometry.Bounds.Maximum.X && p.Y >= geometry.Bounds.Minimum.Y
                        && p.Y <= geometry.Bounds.Maximum.Y && p.Z >= geometry.Bounds.Minimum.Z && p.Z <= geometry.Bounds.Maximum.Z;
                }
                for (int e = 0; e < 2; e++) for (int s = 0; s < 32; s++) {
                    Vector3 center = Vector3.Zero; for (int corner = 0; corner < 4; corner++) { int i = (e * 128 + s * 4 + corner) * 8; center += new Vector3(actual[i], actual[i + 1], actual[i + 2]) * .25f; }
                    error = Math.Max(error, Vector3.Distance(center, OracleSpark(time, e, s)));
                }
                int triangles = Enumerable.Range(0, mesh.Indices.Length / 3).Count(t => Area(mesh, actual, t) > 1e-12);
                if (time is 0 or 1.34f or 2 or 3.7f or 4 or 6) dead &= triangles == 0;
                if (time is .69f or 3.08f) active += triangles;
            }
            Check("impact-finite-bounded-gpu", finite && bounds, "All generated Position/Normal/UV records remain finite and bounded, including dormant records.");
            Check("impact-independent-ballistic-centers", error < .0001, "Independent double ballistic equation agrees with all active/dead spark centers; max metres=" + error);
            Check("impact-events-expire", dead && active > 200, "Tracer, ring, flash and directional sparks have real area when active and zero indexed area before/after events.");
            Check("impact-normal-draw-no-readback", ordinary, "Normal Draw has no image/vertex readback and no recook; explicit tensor inspection is separate from the existing geometry guard.");
            const float held = .72f; var heldInput = lab.FrameAt(held, 1.2f, 192, 128).ToForwardFrameInput();
            job.SetParameters(session, session.Revision, geometry.PassId, lab.Input(held)); session.Draw(heldInput); var vertices = session.ReadPipelineTensor(resource); var image = session.Capture(heldInput);
            session.Draw(heldInput); Check("impact-same-clock-exact", Same(vertices, session.ReadPipelineTensor(resource)), "Repeated event clock reconstructs identical GPU records.");
            session.Draw(lab.FrameAt(held, 5.2f, 192, 128).ToForwardFrameInput()); Check("impact-camera-spark-basis", !Same(vertices, session.ReadPipelineTensor(resource)), "Camera change updates the projected velocity basis.");
            session.Draw(heldInput); byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "impact.dpv"), saved);
            Check("impact-owned-material-defaults", saved.Length <= DevelopmentPipelinePackage.MaximumBytes && DevelopmentPipelinePackage.Load(saved).MaterialPrograms!.Defaults["impact-effect"].Uniforms[ImpactGeometry.TimeUniform][0] == held,
                "Accepted material/geometry clock is saved within existing 512KiB; bytes=" + saved.Length);
            using var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
            try {
                var noBindings = heldInput with { Scene = heldInput.Scene with { Materials = heldInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); var restored = cold.CapturePipeline(noBindings);
                Check("impact-bindingless-cold-exact", Same(vertices, cold.ReadPipelineTensor(resource)) && image.ColorRgba.SequenceEqual(restored.ColorRgba), "Owned defaults recreate exact vertices/pixels with the same caller Scene and no material bindings.");
            } finally { cold.Dispose(); teardowns.Add(cold.Resources()); }
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, lab.FrameAt(held, 1.2f, 192, 128), "world", settings, effects, c => {
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var stream = c.Resources.StorageBuffer("impact-invalid", new(256, 4), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
                c.Compute("impact-invalid", stream, b.Build("impactInvalid", b.Graph.Constant(Vector4.Zero))); c.Resources.GeometryVertices("impact-mesh", stream, geometry.Bounds);
                c.Material("impactSurface", lab.Material); c.Material("impactLit", ImpactAppearance.Opaque()); return c.Forward("scene", "world", "view").Color;
            }, profile); Collect(rejected); session.Draw(heldInput);
            Check("impact-rejected-candidate-preserves-owner", !rejected.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved) && Same(vertices, session.ReadPipelineTensor(resource)), "Zero-normal candidate is refused; accepted revision/save/vertices survive.");
        } finally { session.Dispose(); teardowns.Add(session.Resources()); }
    }
    private static ForwardShaderPaths Paths(string root) { string s = Path.Combine(root, "artifacts/ocean-quality-q1/fixed-shaders/a"); return new(Path.Combine(s, "forward.vert.spv"), Path.Combine(s, "hdr.frag.spv"), Path.Combine(s, "shadow.vert.spv"), Path.Combine(s, "ui.vert.spv"), Path.Combine(s, "ui.frag.spv"), Path.Combine(s, "forward.frag.spv.reflection.json")); }
    private static RenderPipelineShaderPaths Effects(string root) => new(Path.Combine(root, "artifacts/ocean-quality-q1/fixed-shaders/a/effects.comp.spv"));
    private static double Area(ForwardMesh mesh, float[] r, int t) { Vector3 P(uint v) { int i = (int)v * 8; return new(r[i], r[i + 1], r[i + 2]); } var a = P(mesh.Indices[t * 3]); return Vector3.Cross(P(mesh.Indices[t * 3 + 1]) - a, P(mesh.Indices[t * 3 + 2]) - a).LengthSquared(); }
    private static Vector3 OracleSpark(double t, int e, int s)
    {
        double age = t - (e == 0 ? .65 : 3) - s * .0007, life = .28 + .38 * (.5 + .5 * Math.Sin(s * 4.31 + .7));
        double a = s * 2.39996323 + .4 * Math.Sin(s * 3.11), speed = .70 + 1.5 * Math.Pow(.5 + .5 * Math.Sin(s * 5.17 + .9), 2);
        double x = (e == 0 ? -.30 : .30) + Math.Cos(a) * speed * age, y = (e == 0 ? 1.22 : .92) + (Math.Sin(a) * speed + .45) * age - 1.8 * age * age;
        double z = .10 + (.32 + .65 * (.5 + .5 * Math.Sin(s * 1.73))) * age;
        return age >= 0 && age < life && y >= .08 ? new((float)x, (float)y, (float)z) : Vector3.Zero;
    }
}
