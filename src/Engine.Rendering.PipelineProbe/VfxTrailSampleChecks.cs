using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxTrail;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxTrailSampleRun(string[] args)
    {
        var arguments = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !arguments.TryAdd(args[i], args[++i])) return 2;
        }
        if (!arguments.ContainsKey("--output") || !arguments.ContainsKey("--engine-root")
            || gpu && !arguments.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(arguments["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!,
            BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe"))) };
        try
        {
            VfxTrailSampleCpu();
            using var cooker = new ShaderDevelopmentCooker(arguments["--engine-root"], Path.Combine(output, "cook"),
                null, ShaderCookReflectionEncoding.CompactJson);
            var job = new RenderAuthoringJob(cooker);
            var lab = new TrailLabScene(report.BuildHash);
            var built = job.Build(lab.Compose, VfxTrailSampleProfile(), VfxTrailSampleFacts());
            Check("trail-public-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var plan = built.RequirePlan(); string json = ColorPipelineJson.Write(plan);
            File.WriteAllText(Path.Combine(output, "trail-plan.json"), json);
            var restored = ColorPipelineJson.Load(Path.Combine(output, "trail-plan.json"));
            var stream = plan.InspectBuffers().Single(b => b.Resource == lab.Vertices!.ResourceId);
            var producer = plan.Inspect().Single(p => p.Id == lab.Ribbon.PassId);
            Check("trail-existing-owned-plan", ColorPipelineJson.Write(restored) == json && plan.InspectHistory().Length == 0
                && plan.UsesComputeGeometry && !plan.UsesGeometryHistory && plan.InspectGeometryInputs().Length == 1
                && stream.Extent == new RenderBufferExtent(256, 4) && stream.Format == RenderBufferFormat.Rgba32Float
                && stream.Lifetime == RenderResourceLifetime.Retained && producer.Kind == "compute"
                && plan.ShaderPackage(producer.Id).Program.NativeFunctions.Length <= 32,
                "One retained 16KiB 512-vertex producer uses the existing Geometry ABI, fixed indexed mesh and exact owned plan roundtrip; no History or new backend.");
            if (gpu)
            {
                cooker.BeginJob(); VfxTrailSampleGpu(job, cooker, arguments["--shaders"], output, report);
                Check("trail-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
                    "Accepted and bindingless cold owners reclaim every tracked native resource.");
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderTargetProfile VfxTrailSampleProfile() => new("windows-vfx-trail", 1, "windows", ["forward-v1"],
        requiredFeatures: ["forward-additive-hdr-v1"]);
    private static RenderDeviceCapabilities VfxTrailSampleFacts() => new("declared trail sample fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, features: ["forward-additive-hdr-v1"]);

    private static bool VfxTrailSampleRefuses(Action action)
    {
        try { action(); return false; }
        catch (RenderContractException) { return true; }
    }

    private static void VfxTrailSampleCpu()
    {
        var ribbon = new TrailRibbonDefinition(); var mesh = ribbon.CreateMesh("trail-ribbon"); mesh.Validate();
        bool connected = mesh.Vertices.Length == 512 && mesh.Indices.Length == 1116;
        for (int lane = 0; lane < 2; lane++)
            for (int segment = 0; segment < 80; segment++)
            {
                uint a = (uint)(lane * 162 + segment * 2); int offset = (lane * 80 + segment) * 6;
                uint[] expected = [a, a + 2, a + 1, a + 1, a + 2, a + 3];
                connected &= mesh.Indices.AsSpan(offset, 6).SequenceEqual(expected);
                if (segment < 79)
                {
                    var next = mesh.Indices.AsSpan(offset + 6, 6).ToArray();
                    connected &= next.Contains(a + 2) && next.Contains(a + 3);
                }
            }
        Check("trail-connected-indexed-strips", connected && Marshal.SizeOf<ForwardVertex>() == 32
            && mesh.Indices.All(i => i < 428),
            "Two real 80-segment strips share each neighboring edge; two heads and 24 spark quads occupy the remaining indexed vertices, with 84 unindexed padding vertices.");
        var lab = new TrailLabScene(new string('a', 64));
        bool refusal = new[] { float.NaN, float.PositiveInfinity, -.001f, 86400.01f }.All(time =>
            VfxTrailSampleRefuses(() => new TrailRibbonDefinition(time)) && VfxTrailSampleRefuses(() => ribbon.WithTime(time))
            && VfxTrailSampleRefuses(() => TrailRibbonDefinition.EvaluatePath(time, 0))
            && VfxTrailSampleRefuses(() => lab.FrameAt(time, 0, 192, 128))
            && VfxTrailSampleRefuses(() => lab.FrameAt(0, time, 192, 128)));
        Check("trail-finite-clock-contract", refusal && VfxTrailSampleRefuses(() => TrailRibbonDefinition.EvaluatePath(.75f, -1))
            && VfxTrailSampleRefuses(() => TrailRibbonDefinition.EvaluatePath(.75f, 2))
            && VfxTrailSampleRefuses(() => lab.Frame(0, 0, 128)),
            "The finite sample clock, lane, constructor, uniform updates and effect/Camera inputs reject unsupported or nonfinite values.");
        double error = 0; bool bounded = true;
        for (int lane = 0; lane < 2; lane++) for (int i = 0; i <= 2048; i++)
        {
            float time = (float)(6.0 * i / 2048); var actual = TrailRibbonDefinition.EvaluatePath(time, lane);
            error = Math.Max(error, Vector3.Distance(actual, VfxTrailSamplePath(time, lane)));
            bounded &= actual.X >= -1.6 && actual.X <= 1.6 && actual.Y >= -.15 && actual.Y <= 2.2
                && actual.Z >= -1.2 && actual.Z <= 1.2;
        }
        Check("trail-independent-authored-path", error < .00005 && bounded,
            "4,098 independent double analytic path samples verify opposite phases, finite endpoint clamp and declared envelope; maximum metres=" + error);
    }

    // This oracle carries its own double formula and never calls the production path or geometry evaluator.
    private static Vector3 VfxTrailSamplePath(double time, int lane)
    {
        double u = Math.Clamp((time - .45f) / ((double)4.65f - .45f), 0, 1);
        double angle = -.75 * Math.PI + 2 * Math.PI * 1.4 * u + lane * Math.PI;
        return new((float)(1.12 * Math.Cos(angle)), (float)(.62 + 1.03 * u + .12 * Math.Sin(Math.PI * u)), (float)(.65 * Math.Sin(angle)));
    }

    private static void VfxTrailSampleGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(192, 128, 192, 128);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var lab = new TrailLabScene(report.BuildHash); var initial = lab.Frame(0, 192, 128);
        using var session = job.CreateSession(VfxVolumePaths(shaders), settings, effects);
        try
        {
            report.Device = session.DeviceInfo;
            var apply = job.TryApply(session, session.Revision, initial, "world", settings, effects, lab.Compose, VfxTrailSampleProfile());
            AtmosphereTeardowns(apply, report);
            Check("trail-gpu-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            string resource = lab.Vertices!.ResourceId;
            var topology = lab.Ribbon.CreateMesh("trail-ribbon");
            double positionError = 0, normalError = 0, uvError = 0, centerError = 0, widthError = 0;
            bool finite = true, inBounds = true, collapsedBefore = true, collapsedAfter = true, ordinary = true, receipts = true;
            int activeStripTriangles = 0; int cooks = cooker.CookCount;
            foreach (float time in new[] { 0f, .3f, .75f, 2.2f, 4.65f, 5.71f, 6f })
            {
                var frame = lab.FrameAt(time, 2.2f, 192, 128); var input = frame.ToForwardFrameInput();
                var before = session.InspectGeometryValidation().Single();
                job.SetParameters(session, session.Revision, lab.Ribbon.PassId, lab.Input(time));
                var drawn = session.Draw(input); var after = session.InspectGeometryValidation().Single();
                var transfer = session.LastReadbackObservation();
                ordinary &= drawn.ColorRgba.Length == 0 && transfer is { HostMappedBytes: 0, Copies.Length: 0 } && cooker.CookCount == cooks;
                receipts &= after.Frames == before.Frames + 1 && after.HostMappedBytes == before.HostMappedBytes + 16
                    && after.ProducerPassId == lab.Ribbon.PassId && after.ResourceId == resource && after.LogicalBytes == 16416;
                var actual = session.ReadPipelineTensor(resource); var expected = VfxTrailSampleVertices(time, input.Scene.Camera);
                for (int vertex = 0; vertex < 512; vertex++)
                {
                    int offset = vertex * 8; var p = new Vector3(actual[offset], actual[offset + 1], actual[offset + 2]);
                    var n = new Vector3(actual[offset + 3], actual[offset + 4], actual[offset + 5]);
                    positionError = Math.Max(positionError, Vector3.Distance(p, expected[vertex].Position));
                    normalError = Math.Max(normalError, Vector3.Distance(n, expected[vertex].Normal));
                    uvError = Math.Max(uvError, Vector2.Distance(new(actual[offset + 6], actual[offset + 7]), expected[vertex].Uv));
                    finite &= float.IsFinite(n.LengthSquared()) && Math.Abs(n.LengthSquared() - 1) < .0005;
                    inBounds &= p.X >= -1.6f && p.X <= 1.6f && p.Y >= -.15f && p.Y <= 2.2f && p.Z >= -1.2f && p.Z <= 1.2f;
                }
                finite &= actual.All(float.IsFinite);
                if (time < .45f) collapsedBefore &= VfxTrailSampleDegenerate(topology, actual);
                if (time > 5.7f) collapsedAfter &= VfxTrailSampleDegenerate(topology, actual);
                if (time == 2.2f)
                {
                    for (int lane = 0; lane < 2; lane++) for (int node = 0; node <= 80; node++)
                    {
                        int first = (lane * 162 + node * 2) * 8;
                        var left = new Vector3(actual[first], actual[first + 1], actual[first + 2]);
                        var right = new Vector3(actual[first + 8], actual[first + 9], actual[first + 10]);
                        double birth = time - (double)1.05f * node / 80;
                        centerError = Math.Max(centerError, Vector3.Distance((left + right) * .5f, VfxTrailSamplePath(birth, lane)));
                        double halfWidth = .05 * Math.Pow(Math.Clamp(1 - (time - birth) / 1.05f, 0, 1), .65)
                            * Math.Pow(1 - node / 80.0, .25);
                        widthError = Math.Max(widthError, Math.Abs(Vector3.Distance(left, right) * .5 - halfWidth));
                    }
                    for (int triangle = 0; triangle < 320; triangle++)
                        if (VfxTrailSampleTriangleArea(topology, actual, triangle) > 1e-10) activeStripTriangles++;
                }
            }
            Check("trail-gpu-independent-vertices", finite && inBounds && positionError < .0007 && normalError < .0007 && uvError < .00001,
                "Independent double finite-clock path/tangent/side/camera-basis/head/spark oracle verifies all 512 Position/Normal/UV records at seven clocks; metres="
                + positionError + " normal=" + normalError + " uv=" + uvError + " bounds=" + inBounds);
            Check("trail-gpu-connected-width-and-past-clocks", centerError < .0004 && widthError < .0001 && activeStripTriangles >= 300,
                "Each shared edge surrounds its own past-time path point with independent taper width; current head and one-second tail have nonzero connected triangle area; center="
                + centerError + " width=" + widthError + " activeTriangles=" + activeStripTriangles);
            Check("trail-finite-begin-and-end", collapsedBefore && collapsedAfter,
                "Every indexed ribbon/head/spark triangle is finite and zero-area before .45s and beyond the 5.7s tail; no stale mesh remains.");
            Check("trail-normal-transfer-zero-with-guard-receipt", ordinary && receipts,
                "Ordinary rendering transfers no image or vertex records and performs no Cook; the independent generated-geometry guard reads only its existing 16-byte metadata receipt per frame.");

            const float heldTime = 2.2f;
            var heldFrame = lab.FrameAt(heldTime, 2.2f, 192, 128); var heldInput = heldFrame.ToForwardFrameInput();
            job.SetParameters(session, session.Revision, lab.Ribbon.PassId, lab.Input(heldTime)); session.Draw(heldInput);
            var heldVertices = session.ReadPipelineTensor(resource); var heldImage = session.Capture(heldInput);
            SaveCompositionCapture("trail-active", heldImage, report, output);
            session.Draw(heldInput);
            Check("trail-same-clock-exact", SameBits(heldVertices, session.ReadPipelineTensor(resource)) && session.InspectColorHistory().Length == 0,
                "Repeated rendering reconstructs bit-exact finite vertices from current authored inputs; there is no previous-frame or attachment state.");
            var movedCamera = ForwardCamera.Create(new(3, 2.5f, 3), new(0, 1.1f, 0), new(-2, 5, 3), Vector3.Zero);
            var movedFrame = lab.FrameAt(heldTime, 2.2f, 192, 128, movedCamera); var movedInput = movedFrame.ToForwardFrameInput();
            session.Draw(movedInput); var movedVertices = session.ReadPipelineTensor(resource); var movedExpected = VfxTrailSampleVertices(heldTime, movedCamera);
            double movedError = 0; int changed = 0;
            for (int vertex = 0; vertex < 428; vertex++)
            {
                int offset = vertex * 8; var point = new Vector3(movedVertices[offset], movedVertices[offset + 1], movedVertices[offset + 2]);
                movedError = Math.Max(movedError, Vector3.Distance(point, movedExpected[vertex].Position));
                if (Vector3.Distance(point, new(heldVertices[offset], heldVertices[offset + 1], heldVertices[offset + 2])) > .0001) changed++;
            }
            Check("trail-camera-facing-keeps-path", movedError < .0007 && changed >= 200,
                "A distinct finite Camera changes the shared ribbon side and head/spark basis while the independent past-clock path remains unchanged; error=" + movedError + " changed=" + changed);
            session.Draw(heldInput);
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "trail.dpv"), saved);
            var package = DevelopmentPipelinePackage.Load(saved); var ownedPlan = package.ColorPipeline!;
            Check("trail-fully-owned-finite-input", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && ownedPlan.InspectHistory().Length == 0
                && ownedPlan.Inspect().Single(p => p.Id == lab.Ribbon.PassId).Uniforms[TrailRibbonDefinition.TimeUniform][0] == heldTime
                && package.MaterialPrograms!.Defaults.TryGetValue("trail-effect", out var binding)
                && binding.Uniforms[TrailRibbonDefinition.TimeUniform][0] == heldTime && binding.Textures.Count == 0,
                "Draw-time SaveCurrent owns the finite vertex/Material clock, shaders and procedural defaults within unchanged 512KiB; bytes=" + saved.Length + "; no GPU checkpoint or atlas.");
            using var cold = package.CreateRenderer();
            try
            {
                var noBindings = heldInput with { Scene = heldInput.Scene with {
                    Materials = heldInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings);
                var restoredVertices = cold.ReadPipelineTensor(resource); var restoredImage = cold.CapturePipeline(noBindings);
                Check("trail-bindingless-cold-exact", SameBits(heldVertices, restoredVertices)
                    && restoredImage.ColorRgba.SequenceEqual(heldImage.ColorRgba) && cold.InspectColorHistory().Length == 0
                    && cold.InspectMaterialPrograms().Single(m => m.MaterialId == "trail-effect").DrawnForward,
                    "A fresh owner without incoming Material bindings reconstructs exact 512 finite vertices and image from the owned constants, clock and defaults.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, heldFrame, "world", settings, effects, c =>
            {
                var broken = new RenderShaderBuilder(RenderShaderKind.Compute);
                var stream = c.Resources.StorageBuffer("trail-invalid", new(256, 4), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
                c.Compute("trail-invalid", stream, broken.Build("trailInvalidVertices", broken.Graph.Constant(Vector4.Zero)));
                c.Resources.GeometryVertices("trail-ribbon", stream, lab.Ribbon.Bounds);
                c.Material("trailSurface", lab.Material); c.Material("trailLit", TrailAppearance.Opaque()); c.Material("trailCrystalLit", TrailAppearance.Opaque(crystal: true));
                return c.Forward("scene", "world", "view").Color;
            }, VfxTrailSampleProfile());
            AtmosphereTeardowns(rejected, report); session.Draw(heldInput);
            Check("trail-invalid-candidate-keeps-owner", !rejected.Applied && rejected.Diagnostics.Any(d => d.Message.Contains("RENDER_GEOMETRY_GPU_INVALID", StringComparison.Ordinal))
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved) && SameBits(heldVertices, session.ReadPipelineTensor(resource)),
                "The existing zero-normal geometry guard refuses a candidate while the accepted finite input, owned product, revision and vertices remain usable.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static double VfxTrailSampleTriangleArea(ForwardMesh mesh, float[] vertices, int triangle)
    {
        Vector3 Point(uint index) { int i = (int)index * 8; return new(vertices[i], vertices[i + 1], vertices[i + 2]); }
        var a = Point(mesh.Indices[triangle * 3]); var b = Point(mesh.Indices[triangle * 3 + 1]); var c = Point(mesh.Indices[triangle * 3 + 2]);
        return Vector3.Cross(b - a, c - a).LengthSquared();
    }
    private static bool VfxTrailSampleDegenerate(ForwardMesh mesh, float[] vertices) => vertices.All(float.IsFinite)
        && Enumerable.Range(0, mesh.Indices.Length / 3).All(t => VfxTrailSampleTriangleArea(mesh, vertices, t) == 0);

    private readonly record struct VfxTrailDouble3(double X, double Y, double Z)
    {
        public static VfxTrailDouble3 operator +(VfxTrailDouble3 a, VfxTrailDouble3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static VfxTrailDouble3 operator -(VfxTrailDouble3 a, VfxTrailDouble3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static VfxTrailDouble3 operator *(VfxTrailDouble3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double LengthSquared => X * X + Y * Y + Z * Z;
        public VfxTrailDouble3 Unit() => this * (1 / Math.Sqrt(LengthSquared));
        public Vector3 Float() => new((float)X, (float)Y, (float)Z);
        public static VfxTrailDouble3 From(Vector3 v) => new(v.X, v.Y, v.Z);
        public static double Dot(VfxTrailDouble3 a, VfxTrailDouble3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static VfxTrailDouble3 Cross(VfxTrailDouble3 a, VfxTrailDouble3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    private static ForwardVertex[] VfxTrailSampleVertices(double time, ForwardCamera camera)
    {
        const double start = .45f, end = 4.65f, tail = 1.05f;
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_TRAIL_CAMERA_INVERSE");
        VfxTrailDouble3 Unproject(float x, float y)
        {
            var p = Vector4.Transform(new Vector4(x * 2 - 1, y * 2 - 1, .5f, 1), inverse);
            return new(p.X / (double)p.W, p.Y / (double)p.W, p.Z / (double)p.W);
        }
        var eye = VfxTrailDouble3.From(camera.Eye);
        VfxTrailDouble3 Incident(VfxTrailDouble3 center) => camera.Orthographic
            ? VfxTrailDouble3.From(-camera.ViewDirection).Unit() : (center - eye).Unit();
        var mid = Unproject(.5f, .5f); var right = (Unproject(.75f, .5f) - mid).Unit(); var rawUp = (Unproject(.5f, .25f) - mid).Unit();
        var up = (rawUp - right * VfxTrailDouble3.Dot(rawUp, right)).Unit(); var facing = VfxTrailDouble3.Cross(right, up).Unit();
        if (VfxTrailDouble3.Dot(facing, Incident(mid)) >= 0) facing *= -1;
        var result = new ForwardVertex[512];
        Vector2[] corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        for (int vertex = 0; vertex < result.Length; vertex++)
        {
            int kind, lane, local, corner;
            if (vertex < 324) { kind = 0; lane = vertex / 162; local = vertex % 162 / 2; corner = vertex % 2; }
            else if (vertex < 332) { kind = 1; lane = (vertex - 324) / 4; local = 0; corner = (vertex - 324) % 4; }
            else if (vertex < 428) { kind = 2; lane = (vertex - 332) / 48; local = (vertex - 332) / 4 % 12; corner = (vertex - 332) % 4; }
            else { result[vertex] = new(Vector3.Zero, Vector3.UnitZ, new(0, 12)); continue; }
            double head = Math.Clamp(time, start, end), first = Math.Min(head, Math.Max(start, time - tail));
            double birth = kind == 0 ? head + (first - head) * local / 80
                : kind == 2 ? start + (Math.Floor(Math.Max(0, Math.Min(time, end) - start) * 16) - local) / 16 : head;
            double u = Math.Clamp((birth - start) / (end - start), 0, 1), angle = -.75 * Math.PI + Math.Tau * 1.4 * u + lane * Math.PI;
            var center = new VfxTrailDouble3(1.12 * Math.Cos(angle), .62 + 1.03 * u + .12 * Math.Sin(Math.PI * u), .65 * Math.Sin(angle));
            var tangent = new VfxTrailDouble3(-1.12 * Math.Sin(angle) * Math.Tau * 1.4, 1.03 + .12 * Math.PI * Math.Cos(Math.PI * u),
                .65 * Math.Cos(angle) * Math.Tau * 1.4).Unit();
            var side = VfxTrailDouble3.Cross(tangent, Incident(center));
            if (side.LengthSquared <= 1e-8) side = VfxTrailDouble3.Cross(tangent, Math.Abs(tangent.Y) < .9 ? new(0, 1, 0) : new(1, 0, 0));
            side = side.Unit();
            bool alive = kind == 0 ? time >= start && time < end + tail && Math.Min(time, end) > Math.Max(start, time - tail)
                : kind == 1 ? time >= start && time < end + .18 : birth >= start && birth <= end && time >= birth && time - birth < .75;
            double smooth = Math.Clamp((time - end) / .18, 0, 1); smooth = smooth * smooth * (3 - 2 * smooth);
            double radius = kind == 0 ? .05 * Math.Pow(Math.Clamp(1 - (time - birth) / tail, 0, 1), .65) * Math.Pow(1 - local / 80.0, .25)
                : kind == 1 ? (.065 + .01 * lane) * (1 - smooth) : .018 * Math.Pow(Math.Clamp(1 - (time - birth) / .75, 0, 1), .7);
            var position = new VfxTrailDouble3(0, 0, 0); Vector2 uv; VfxTrailDouble3 normal;
            if (kind == 0)
            {
                if (alive) position = center + side * ((corner * 2 - 1) * radius);
                uv = new(local / 80f, lane * 2 + corner); normal = VfxTrailDouble3.Cross(tangent, side).Unit();
            }
            else
            {
                var c = corners[corner];
                if (alive)
                {
                    position = center + (right * (c.X * 2 - 1) + up * (c.Y * 2 - 1)) * radius;
                    if (kind == 2) position += new VfxTrailDouble3(Math.Sin((local + 1) * 2.73 + (birth - start) * 3 + lane),
                        .45 + .45 * Math.Sin((local + 1) * 4.91 + lane), Math.Sin((local + 1) * 3.61 + lane)) * (.18 * (time - birth) / .75);
                }
                uv = kind == 1 ? c + new Vector2(0, 4 + lane * 2) : c + new Vector2(local * 2, 8 + lane * 2);
                normal = facing;
            }
            result[vertex] = new(position.Float(), normal.Float(), uv);
        }
        return result;
    }
}
