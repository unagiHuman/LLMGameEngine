using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxSlash;

internal static class Program
{
    private static readonly List<object> checks = [];
    private static readonly List<ForwardNativeResources> teardowns = [];
    private static void Check(string name, bool success, string detail)
    {
        checks.Add(new { name, success, detail });
        if (!success) throw new InvalidOperationException(name + ": " + detail);
    }
    private static bool Refuses(Action action)
    {
        try { action(); return false; } catch (RenderContractException) { return true; }
    }
    private static bool Same(float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static RenderTargetProfile Profile() => new("windows-vfx-slash", 1, "windows", ["forward-v1"], requiredFeatures: ["forward-additive-hdr-v1"]);
    private static RenderDeviceCapabilities Facts() => new("declared slash fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, features: ["forward-additive-hdr-v1"]);
    private static void Collect(RenderAuthoringApplyResult result)
    {
        if (result.Application?.PreviousTeardown is { } old) teardowns.Add(old);
        if (result.Application?.CandidateTeardown is { } rejected) teardowns.Add(rejected);
    }
    public static int Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        if (Directory.Exists(output)) throw new InvalidOperationException("Fresh run directory required.");
        Directory.CreateDirectory(output);
        string status = "failed"; string? failure = null;
        try { Run(root, output); status = "passed"; }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(error); }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { status, failure,
            scope = "Sample-only slash; accepted Core/Rendering/Vulkan DLLs reused. Windows CoreCLR HDR Forward GPU1.",
            checks, teardowns }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine(status + " " + Path.Combine(output, "report.json"));
        return status == "passed" ? 0 : 1;
    }
    private static void Run(string root, string output)
    {
        var ribbon = new SlashRibbonDefinition(); var mesh = ribbon.CreateMesh("slash-ribbon"); mesh.Validate();
        bool connected = mesh.Vertices.Length == 512 && Marshal.SizeOf<ForwardVertex>() == 32;
        for (int lane = 0; lane < 3; lane++) for (int segment = 0; segment < 64; segment++) {
            uint first = (uint)(lane * 130 + segment * 2);
            uint[] expected = [first, first + 2, first + 1, first + 1, first + 2, first + 3];
            connected &= mesh.Indices.AsSpan((lane * 64 + segment) * 6, 6).SequenceEqual(expected);
        }
        Check("connected-three-slash-strips", connected, "Three 64-segment strips share neighboring vertex pairs in one fixed 32-byte indexed mesh.");
        var lab = new SlashLabScene(new string('a', 64));
        Check("finite-input-contract", new[] { float.NaN, float.PositiveInfinity, -.001f, 86401f }.All(t =>
            Refuses(() => new SlashRibbonDefinition(t)) && Refuses(() => ribbon.WithTime(t)) && Refuses(() => lab.FrameAt(t, 0, 192, 128))
            && Refuses(() => lab.FrameAt(0, t, 192, 128))) && Refuses(() => SlashRibbonDefinition.EvaluatePose(0, -1))
            && Refuses(() => SlashRibbonDefinition.EvaluatePath(0, 3)), "Unsupported clocks, lanes and Camera clocks are refused.");
        for (int lane = 0; lane < 3; lane++) for (int sample = 0; sample <= 80; sample++) {
            float time = SlashRibbonDefinition.Start(lane) + SlashRibbonDefinition.Duration(lane) * sample / 80;
            var pose = SlashRibbonDefinition.EvaluatePose(time, lane);
            if (!float.IsFinite(pose.Tip.LengthSquared()) || Math.Abs(pose.Normal.LengthSquared() - 1) > .0001)
                throw new InvalidOperationException("Invalid sword pose.");
        }
        Check("finite-sword-poses", true, "All three sweeps expose finite synchronized sword endpoints and a unit plane normal.");
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), null, ShaderCookReflectionEncoding.CompactJson);
        var job = new RenderAuthoringJob(cooker);
        var built = job.Build(lab.Compose, Profile(), Facts());
        Check("public-sample-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = built.RequirePlan(); string json = ColorPipelineJson.Write(plan);
        string planPath = Path.Combine(output, "slash-plan.json"); File.WriteAllText(planPath, json);
        Check("owned-plan-roundtrip-and-budget", ColorPipelineJson.Write(ColorPipelineJson.Load(planPath)) == json
            && plan.InspectHistory().Length == 0 && plan.Inspect().Length <= 24 && plan.UsesComputeGeometry
            && plan.ShaderPackage(lab.Ribbon.PassId).Program.NativeFunctions.Length <= 32,
            "The existing owned plan roundtrips exactly and keeps 24-pass/32-Native budgets with zero History.");
        cooker.BeginJob();
        string shaders = Path.Combine(root, "artifacts/ocean-quality-q1/fixed-shaders/a");
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(192, 128, 192, 128);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var session = job.CreateSession(paths, settings, effects);
        try {
            var applied = job.TryApply(session, session.Revision, lab.Frame(0, 192, 128), "world", settings, effects, lab.Compose, Profile()); Collect(applied);
            Check("gpu-candidate-applied", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Message)));
            string resource = lab.Vertices!.ResourceId; bool finite = true, bounded = true, allDead = true, ordinary = true;
            int cooks = cooker.CookCount, nonzero = 0; double pathError = 0;
            foreach (float time in new[] { 0f, .65f, .91f, 1.4f, 2.42f, 2.71f, 3.2f, 4.24f, 4.65f, 4.87f, 6f }) {
                var input = lab.FrameAt(time, 1.2f, 192, 128).ToForwardFrameInput();
                job.SetParameters(session, session.Revision, lab.Ribbon.PassId, lab.Input(time));
                var drawn = session.Draw(input); var observation = session.LastReadbackObservation();
                ordinary &= drawn.ColorRgba.Length == 0 && observation is { HostMappedBytes: 0, Copies.Length: 0 } && cooker.CookCount == cooks;
                var actual = session.ReadPipelineTensor(resource); finite &= actual.All(float.IsFinite);
                for (int lane = 0; lane < 3; lane++) for (int node = 0; node <= 64; node++) for (int edge = 0; edge < 2; edge++) {
                    int offset = (lane * 130 + node * 2 + edge) * 8;
                    pathError = Math.Max(pathError, Vector3.Distance(new(actual[offset], actual[offset + 1], actual[offset + 2]), OracleRibbon(time, lane, node, edge)));
                }
                for (int v = 0; v < 512; v++) {
                    int offset = v * 8;
                    var p = new Vector3(actual[offset], actual[offset + 1], actual[offset + 2]);
                    var n = new Vector3(actual[offset + 3], actual[offset + 4], actual[offset + 5]);
                    finite &= Math.Abs(n.LengthSquared() - 1) < .001;
                    bounded &= p.X >= ribbon.Bounds.Minimum.X && p.X <= ribbon.Bounds.Maximum.X
                        && p.Y >= ribbon.Bounds.Minimum.Y && p.Y <= ribbon.Bounds.Maximum.Y
                        && p.Z >= ribbon.Bounds.Minimum.Z && p.Z <= ribbon.Bounds.Maximum.Z;
                }
                int active = Enumerable.Range(0, mesh.Indices.Length / 3).Count(t => Area(mesh, actual, t) > 1e-10);
                if (time is 0 or 1.4f or 3.2f or 4.87f or 6) allDead &= active == 0;
                if (time is .65f or 2.42f or 4.24f) nonzero += active;
            }
            Check("finite-gpu-records-and-bounds", finite && bounded, "Position/Normal/UV records remain finite with unit normals throughout all three sweeps and pauses.");
            Check("independent-gpu-sweep-and-taper", pathError < .0005, "Independent double event/easing/plane/past-clock/taper formula agrees with all three connected GPU strips; max metres=" + pathError);
            Check("finite-events-and-real-strip-area", allDead && nonzero >= 200, "The three active sweeps have connected triangle area; every indexed triangle disappears before/between/after events.");
            Check("ordinary-render-no-image-or-vertex-readback", ordinary, "Normal Draw performs no image/vertex readback and no recook. Explicit inspection is separate; the existing 16-byte geometry guard is retained.");
            const float held = .71f;
            var heldInput = lab.FrameAt(held, 1.2f, 192, 128).ToForwardFrameInput();
            job.SetParameters(session, session.Revision, lab.Ribbon.PassId, lab.Input(held)); session.Draw(heldInput);
            var vertices = session.ReadPipelineTensor(resource); var image = session.Capture(heldInput); session.Draw(heldInput);
            Check("same-clock-exact", Same(vertices, session.ReadPipelineTensor(resource)), "Repeated clock reconstructs exactly the same GPU mesh.");
            var moved = lab.FrameAt(held, 5.2f, 192, 128).ToForwardFrameInput(); session.Draw(moved);
            Check("camera-changes-spark-facing", !Same(vertices, session.ReadPipelineTensor(resource)), "Moving the Camera changes the generated spark basis.");
            session.Draw(heldInput); byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "slash.dpv"), saved);
            Check("owned-save-with-material-defaults", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && DevelopmentPipelinePackage.Load(saved).MaterialPrograms!.Defaults["slash-effect"].Uniforms[SlashRibbonDefinition.TimeUniform][0] == held,
                "Accepted material/geometry clocks and shaders are saved within the existing 512KiB limit; bytes=" + saved.Length);
            var package = DevelopmentPipelinePackage.Load(saved); using var cold = package.CreateRenderer();
            try {
                var noBindings = heldInput with { Scene = heldInput.Scene with { Materials = heldInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); var restored = cold.CapturePipeline(noBindings);
                Check("bindingless-cold-exact", Same(vertices, cold.ReadPipelineTensor(resource)) && image.ColorRgba.SequenceEqual(restored.ColorRgba),
                    "Owned shader/defaults recreate exact vertices and display with the same caller Scene, without incoming material bindings or GPU checkpoints.");
            } finally { cold.Dispose(); teardowns.Add(cold.Resources()); }
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, lab.FrameAt(held, 1.2f, 192, 128), "world", settings, effects, c => {
                var b = new RenderShaderBuilder(RenderShaderKind.Compute);
                var stream = c.Resources.StorageBuffer("slash-invalid", new(256, 4), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
                c.Compute("slash-invalid", stream, b.Build("slashInvalid", b.Graph.Constant(Vector4.Zero)));
                c.Resources.GeometryVertices("slash-ribbon", stream, lab.Ribbon.Bounds);
                c.Material("slashSurface", lab.Material); c.Material("slashLit", SlashAppearance.Opaque());
                return c.Forward("scene", "world", "view").Color;
            }, Profile()); Collect(rejected); session.Draw(heldInput);
            Check("invalid-candidate-retains-old-owner", !rejected.Applied && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(saved) && Same(vertices, session.ReadPipelineTensor(resource)),
                "A zero-normal geometry candidate is refused while accepted revision, owned save and vertices remain intact.");
        } finally { session.Dispose(); teardowns.Add(session.Resources()); }
        Check("native-resources-reclaimed", teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
            "Accepted, rejected and cold owners reclaim all tracked resources.");
    }
    private static double Area(ForwardMesh mesh, float[] records, int triangle)
    {
        Vector3 P(uint v) { int i = (int)v * 8; return new(records[i], records[i + 1], records[i + 2]); }
        var a = P(mesh.Indices[triangle * 3]); return Vector3.Cross(P(mesh.Indices[triangle * 3 + 1]) - a, P(mesh.Indices[triangle * 3 + 2]) - a).LengthSquared();
    }
    // Double precision oracle has its own constants and does not call the sample's evaluators.
    private static Vector3 OracleRibbon(double time, int lane, int node, int edge)
    {
        double[] starts = [.55, 2.3, 4.1], durations = [.22, .24, .28];
        double start = starts[lane], end = start + durations[lane];
        double head = Math.Clamp(time, start, end), tail = Math.Min(head, Math.Max(start, time - .22));
        if (time < start || time >= end + .22 || head <= tail) return Vector3.Zero;
        double fraction = node / 64.0, birth = head + (tail - head) * fraction;
        double progress = Math.Clamp((birth - start) / durations[lane], 0, 1), motion = progress * progress * (3 - 2 * progress);
        double angle = lane == 0 ? 2.65 - 2.41 * motion : lane == 1 ? .25 + 2.65 * motion : -1.43 + 2.63 * motion;
        double[] u = lane == 0 ? [1, 0, 0] : lane == 1 ? [.707106781, -.707106781, 0] : [.707106781, .707106781, 0];
        double[] v = lane == 0 ? [0, .957826285, .287347886] : lane == 1 ? [.664463024, .664463024, .342020143] : [-.664463024, .664463024, .342020143];
        double width = (lane < 2 ? .19 : .25) * Math.Pow(Math.Max(0, Math.Sin(Math.PI * fraction)), .6)
            * Math.Pow(Math.Clamp(1 - (time - birth) / .22, 0, 1), .22);
        double radius = (lane < 2 ? 1.28 : 1.42) - (1 - edge) * width * 2;
        return new((float)((u[0] * Math.Cos(angle) + v[0] * Math.Sin(angle)) * radius),
            (float)(1.15 + (u[1] * Math.Cos(angle) + v[1] * Math.Sin(angle)) * radius),
            (float)((u[2] * Math.Cos(angle) + v[2] * Math.Sin(angle)) * radius));
    }
}
