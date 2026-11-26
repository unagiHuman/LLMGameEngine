using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderLineRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root")
            || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!,
            BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe"))) };
        try
        {
            RenderLineCpuChecks();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"),
                null, ShaderCookReflectionEncoding.CompactJson);
            var job = new RenderAuthoringJob(cooker);
            var line = RenderLineFixture(); var material = line.Material();
            var build = job.Build(c => { c.Material("lineSurface", material); return c.Forward("scene", "world", "view").Color; },
                RenderLineProfile(), RenderLineFacts());
            Check("line-public-cook", build.Succeeded, string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var dashed = line.WithOptions(line.Options with { Dash = new(.15f, .1f) }).Material();
            var dashBuild = job.Build(c => { c.Material("lineSurface", dashed); return c.Forward("scene", "world", "view").Color; },
                RenderLineProfile(), RenderLineFacts());
            Check("line-dash-public-cook", dashBuild.Succeeded, string.Join(';', dashBuild.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var atlas = new Texture2DAsset(1, 1, [255, 255, 255, 128], TextureColorSpace.Data);
            var additive = GpuBillboardParticleAuthoring.SpriteMaterial(atlas, Vector3.One, ForwardMaterialBlend.Additive);
            var additiveBuild = job.Build(c => { c.Material("additiveSprite", additive); return c.Forward("scene", "world", "view").Color; },
                RenderLineProfile(), RenderLineFacts());
            Check("billboard-additive-public-cook", additiveBuild.Succeeded,
                string.Join(';', additiveBuild.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            string json = ColorPipelineJson.Write(build.RequirePlan()); File.WriteAllText(Path.Combine(output, "line-plan.json"), json);
            var restored = ColorPipelineJson.Load(Path.Combine(output, "line-plan.json"));
            Check("line-existing-plan-roundtrip", ColorPipelineJson.Write(restored) == json
                && !restored.UsesComputeGeometry && restored.InspectHistory().Length == 0,
                "CPU point-list geometry and ordinary authored Material use the existing Forward/owned plan; no new GPU geometry, History, shader ABI or backend.");
            if (gpu)
            {
                cooker.BeginJob(); RenderLineGpuChecks(job, cooker, options["--shaders"], output, report);
                Check("line-native-reclaimed", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
                    "Accepted, cold, replacement and rejected owners release every tracked native resource.");
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderTargetProfile RenderLineProfile() => new("windows-lines", 1, "windows", ["forward-v1"],
        requiredFeatures: ["forward-additive-hdr-v1", "forward-premultiplied-hdr-v1"]);
    private static RenderDeviceCapabilities RenderLineFacts() => new("declared line fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false,
        features: ["forward-additive-hdr-v1", "forward-premultiplied-hdr-v1"]);
    private static bool RenderLineRefuses(Action action)
    { try { action(); return false; } catch (RenderContractException) { return true; } }
    private static bool RenderLineMeshEqual(ForwardMesh a, ForwardMesh b) => a.Indices.SequenceEqual(b.Indices)
        && MemoryMarshal.AsBytes(a.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.Vertices.AsSpan()));
    private static bool RenderLineContains(RenderGeometryBounds bounds, Vector3 p, float epsilon = .0001f)
        => p.X >= bounds.Minimum.X - epsilon && p.Y >= bounds.Minimum.Y - epsilon && p.Z >= bounds.Minimum.Z - epsilon
            && p.X <= bounds.Maximum.X + epsilon && p.Y <= bounds.Maximum.Y + epsilon && p.Z <= bounds.Maximum.Z + epsilon;
    private static bool RenderLineCollapsed(ForwardMesh mesh) => Enumerable.Range(0, mesh.Indices.Length / 3).All(t =>
        Vector3.Cross(mesh.Vertices[mesh.Indices[t * 3 + 1]].Position - mesh.Vertices[mesh.Indices[t * 3]].Position,
            mesh.Vertices[mesh.Indices[t * 3 + 2]].Position - mesh.Vertices[mesh.Indices[t * 3]].Position).LengthSquared() == 0);

    private static RenderLineDefinition RenderLineFixture() => new([new(-.75f, 0, .25f), new(.75f, 0, .25f)],
        new() { Alignment = RenderLineAlignment.FixedNormal, Normal = Vector3.UnitZ, Width = .32f,
            TextureMode = RenderLineTextureMode.Tile, TileLength = .4f, EmissionScale = 1.7f, EdgeFeather = .1f,
            ColorGradient = [new(0, new(2, .2f, .05f, .25f)), new(.4f, new(.3f, 1.5f, .5f, .8f)), new(1, new(.1f, .3f, 2.5f, .4f))] });

    private static void RenderLineCpuChecks()
    {
        Vector3[] points = [new(-.75f, 0, .25f), new(-.25f, 0, .25f), new(.75f, 0, .25f)];
        RenderLineWidthKey[] widths = [new(0, .5f), new(.4f, 1.5f), new(1, .75f)];
        RenderLineColorKey[] colors = [new(0, new(2, .25f, .1f, .3f)), new(1, new(.1f, .25f, 2, .8f))];
        var options = new RenderLineOptions { Alignment = RenderLineAlignment.FixedNormal, Width = .16f,
            WidthCurve = widths, ColorGradient = colors };
        var line = new RenderLineDefinition(points, options); var original = line.CreateMesh("line");
        var pixels = line.CreatePixelMesh("pixels", ForwardCamera.Patch, 1920, 1080, widthPixels: 3);
        Check("line-pixel-width", Math.Abs((pixels.Vertices[0].Position.Y - pixels.Vertices[1].Position.Y) * 540 + 3) < .0001,
            "A three pixel line has the requested screen width at 1080p.");
        var pairs = new RenderLineDefinition([new(-1, 0, .25f), new(-.5f, 0, .25f), new(.5f, 0, .25f), new(1, 0, .25f)]);
        Check("line-independent-segments", pairs.CreatePixelMesh("pairs", ForwardCamera.Patch, 1920, 1080, disconnected: true).Indices.Length == 12,
            "Two pairs produce two quads, with no connection.");
        var manyPoints = Enumerable.Range(0, 100_000).Select(i => new Vector3(i * .0001f, 0, .25f));
        var budget = new RenderBudgetPolicy(inputBytes: 32L * 1024 * 1024);
        var large = new RenderLineDefinition(manyPoints, options with { DeviceBudget = budget }).CreateMesh("large");
        Check("line-budgeted-100000", large.Vertices.Length == 399_996 && large.Indices.Length == 599_994,
            "The budgeted 100,000-point ribbon passes mesh validation.");
        var sprite = ForwardGeometry.Sprite("sprite", ForwardCamera.Patch, new(0, 0, .25f), new(1, 2), MathF.PI / 2);
        Check("sprite-camera-rotation", Math.Abs(sprite.Vertices[1].Position.X - sprite.Vertices[0].Position.X) < 1e-6f &&
            Math.Abs(Vector3.Distance(sprite.Vertices[1].Position, sprite.Vertices[0].Position) - 1) < 1e-6f,
            "Rotating a camera-facing sprite preserves size and turns its horizontal edge.");
        points[0] = new(99); widths[0] = new(0, 10); colors[0] = new(0, new(9));
        var exported = line.Positions; if (exported is Vector3[] array) array[0] = new(999);
        var exportedOptions = line.Options;
        if (exportedOptions.WidthCurve is RenderLineWidthKey[] widthArray) widthArray[0] = new(0, 8);
        if (exportedOptions.ColorGradient is RenderLineColorKey[] colorArray) colorArray[0] = new(0, new(8));
        Check("line-cpu-owned-recipe", RenderLineMeshEqual(original, line.CreateMesh("line")) && line.PositionCount == 3,
            "Point list, width and HDR/alpha key inputs and exported snapshots cannot mutate the accepted immutable recipe.");
        var changed = line.WithPosition(1, new(-.25f, .1f, .25f));
        var replacement = line.WithPositions([Vector3.Zero, Vector3.UnitX]);
        var thick = line.WithOptions(line.Options with { Width = .28f });
        Check("line-cpu-immutable-updates", RenderLineMeshEqual(original, line.CreateMesh("line"))
            && !RenderLineMeshEqual(original, changed.CreateMesh("line")) && replacement.PositionCount == 2
            && !RenderLineMeshEqual(original, thick.CreateMesh("line")),
            "Single-point, point-list and style replacement produce independent definitions; old authored geometry remains bit-identical.");

        double positionError = 0, widthError = 0, uvError = 0; bool fields = true;
        double[] distance = [0, .5, 1.5]; float[] nodeX = [-.75f, -.25f, .75f];
        foreach (var v in original.Vertices)
        {
            int node = Enumerable.Range(0, 3).MinBy(i => Math.Abs(v.Position.X - nodeX[i]));
            double u = distance[node] / distance[^1], multiplier = u < .4 ? .5 + u / .4 : 1.5 + (u - .4) / .6 * (-.75);
            positionError = Math.Max(positionError, Math.Abs(v.Position.X - nodeX[node]));
            positionError = Math.Max(positionError, Math.Abs(v.Position.Z - .25));
            widthError = Math.Max(widthError, Math.Abs(Math.Abs(v.Position.Y) - .16 * multiplier * .5));
            uvError = Math.Max(uvError, Math.Abs(v.Uv.X - u));
            fields &= Math.Abs(v.Normal.Length() - 1) < .00001 && Math.Abs(v.Normal.Z) > .99999
                && v.Uv.Y is 0 or 1 && Math.Abs(v.Position.Y) > .001;
        }
        Check("line-cpu-independent-width-and-stretch", fields && positionError < .00001 && widthError < .000001 && uvError < .000001
            && Math.Abs(line.Length - 1.5) < .000001 && Math.Abs(line.UvLength - 1) < .000001 && Marshal.SizeOf<ForwardVertex>() == 32,
            "Independent double arc lengths and piecewise width keys predict every vertex of a nonuniformly spaced straight line, 32-byte layout and Stretch UV; position="
            + positionError + " width=" + widthError + " uv=" + uvError);
        var tile = line.WithOptions(line.Options with { TextureMode = RenderLineTextureMode.Tile, TileLength = .2f });
        var tiledMesh = tile.CreateMesh("line");
        Check("line-cpu-independent-tile-length", Math.Abs(tile.UvLength - 7.5) < .00001
            && tiledMesh.Vertices.Zip(original.Vertices).All(p => p.First.Position == p.Second.Position
                && Math.Abs(p.First.Uv.X - p.Second.Uv.X * 7.5) < .00001 && p.First.Uv.Y == p.Second.Uv.Y),
            "Tile U measures world arc metres divided by declared tile metres while preserving width and geometry exactly.");

        var transform = Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateTranslation(.4f, .8f, -.1f);
        var transformed = line.WithTransform(transform); var transformedMesh = transformed.CreateMesh("line");
        bool transformedCenters = true;
        for (int i = 0; i < 3; i++)
        {
            var expected = Vector3.Transform(new(nodeX[i], 0, .25f), transform);
            var atNode = transformedMesh.Vertices.Where(v => Math.Abs(v.Uv.X - distance[i] / 1.5) < .00001).Select(v => v.Position).ToArray();
            transformedCenters &= atNode.Length >= 2 && Vector3.Distance((atNode.First() + atNode.Last()) * .5f, expected) < .00001;
        }
        Check("line-cpu-world-baked-transform", transformedCenters && Math.Abs(transformed.Length - 3) < .00001
            && RenderLineMeshEqual(original, line.CreateMesh("line")),
            "Explicit finite affine transform bakes transformed point centres and new world arc distance while retaining the original source definition.");

        var viewLine = new RenderLineDefinition([new(-.6f, 0, .25f), new(.6f, 0, .25f)], new() { Width = .2f });
        var cameraA = ForwardCamera.Create(new(0, 0, 3), new(0, 0, .25f), new(0, 2, 3), Vector3.Zero);
        var cameraB = ForwardCamera.Create(new(0, 2, 3), new(0, 0, .25f), new(0, 3, 3), Vector3.Zero);
        double facingError = 0;
        foreach (var camera in new[] { cameraA, cameraB, ForwardCamera.Patch })
        {
            var mesh = viewLine.CreateMesh("line", camera); mesh.Validate();
            foreach (var v in mesh.Vertices)
            {
                var center = new Vector3(v.Position.X < 0 ? -.6f : .6f, 0, .25f); var offset = v.Position - center;
                var facing = camera.Orthographic ? -camera.ViewDirection : camera.Eye - center;
                facingError = Math.Max(facingError, Math.Abs(Vector3.Dot(offset, Vector3.Normalize(facing))));
                facingError = Math.Max(facingError, Math.Abs(offset.Length() - .1));
            }
        }
        Check("line-cpu-explicit-view-facing", facingError < .00001
            && !RenderLineMeshEqual(viewLine.CreateMesh("line", cameraA), viewLine.CreateMesh("line", cameraB))
            && RenderLineRefuses(() => viewLine.CreateMesh("line")),
            "Independent perpendicular-width constraints hold for two perspective Cameras and an orthographic Camera; View alignment requires its explicit Camera; error=" + facingError);
        var fixedA = line.CreateMesh("line", cameraA); var fixedB = line.CreateMesh("line", cameraB);
        Check("line-cpu-fixed-normal-camera-independent", RenderLineMeshEqual(fixedA, fixedB),
            "FixedNormal emits identical geometry for different Cameras and works without a Camera.");

        var capLine = new RenderLineDefinition([Vector3.Zero, Vector3.UnitX], new() { Alignment = RenderLineAlignment.FixedNormal, Width = .2f });
        var butt = capLine.CreateMesh("line");
        var square = capLine.WithOptions(capLine.Options with { Cap = RenderLineCap.Square }).CreateMesh("line");
        var round = capLine.WithOptions(capLine.Options with { Cap = RenderLineCap.Round, CapSegments = 8 }).CreateMesh("line");
        Check("line-cpu-cap-support", Math.Abs(butt.Vertices.Min(v => v.Position.X)) < .00001
            && Math.Abs(butt.Vertices.Max(v => v.Position.X) - 1) < .00001
            && Math.Abs(square.Vertices.Min(v => v.Position.X) + .1f) < .00001
            && Math.Abs(square.Vertices.Max(v => v.Position.X) - 1.1f) < .00001
            && Math.Abs(round.Vertices.Min(v => v.Position.X) + .1f) < .00001
            && Math.Abs(round.Vertices.Max(v => v.Position.X) - 1.1f) < .00001
            && round.Indices.Length > butt.Indices.Length
            && round.Vertices.Where(v => v.Position.X < 0).All(v => v.Position.Length() <= .10001)
            && round.Vertices.Where(v => v.Position.X > 1).All(v => Vector3.Distance(v.Position, Vector3.UnitX) <= .10001),
            "Butt stops at the point, Square adds half-width and Round adds independently bounded semicircular end support.");
        var cornerLine = new RenderLineDefinition([new(-1, 0, 0), Vector3.Zero, new(0, 1, 0)], capLine.Options);
        var bevel = cornerLine.WithOptions(cornerLine.Options with { Corner = RenderLineCorner.Bevel }).CreateMesh("line");
        var boundedBevel = cornerLine.WithOptions(cornerLine.Options with { Corner = RenderLineCorner.Bevel, MiterLimit = 1 }).CreateMesh("line");
        var fallback = cornerLine.WithOptions(cornerLine.Options with { Corner = RenderLineCorner.Miter, MiterLimit = 1 }).CreateMesh("line");
        var miter = cornerLine.WithOptions(cornerLine.Options with { Corner = RenderLineCorner.Miter, MiterLimit = 2 }).CreateMesh("line");
        var roundCorner = cornerLine.WithOptions(cornerLine.Options with { Corner = RenderLineCorner.Round, CornerSegments = 8 }).CreateMesh("line");
        Check("line-cpu-bounded-corner-fallback", RenderLineMeshEqual(boundedBevel, fallback)
            && miter.Vertices.Any(v => Math.Abs(v.Position.X - .1f) < .00001 && Math.Abs(v.Position.Y + .1f) < .00001)
            && roundCorner.Indices.Length > bevel.Indices.Length,
            "Independent right-angle miter intersection is (+halfWidth,-halfWidth); exceeding MiterLimit switches to the same finite bevel, and Round subdivides outside support.");

        Vector3[] loopPoints = [new(0, 0, .25f), new(1, 0, .25f), new(0, 1, .25f)];
        var loop = new RenderLineDefinition(loopPoints, capLine.Options with { Loop = true, Width = .08f });
        var loopMesh = loop.CreateMesh("line");
        Check("line-cpu-loop-closing-arc", Math.Abs(loop.Length - (2 + Math.Sqrt(2))) < .00001
            && loopMesh.Vertices.Any(v => v.Uv.X == 0) && loopMesh.Vertices.Any(v => v.Uv.X == 1)
            && RenderLineMeshEqual(loopMesh, loop.WithOptions(loop.Options with { Cap = RenderLineCap.Round }).CreateMesh("line")),
            "Loop includes the closing segment in independently computed arc length, duplicates the 0/1 UV seam and ignores open-line caps.");
        var repeatedLoop = new RenderLineDefinition([Vector3.Zero, Vector3.UnitX, Vector3.Zero, Vector3.UnitX],
            capLine.Options with { Loop = true });
        var repeatedLoopMesh = repeatedLoop.CreateMesh("line"); repeatedLoopMesh.Validate();
        var nearClosedLoop = new RenderLineDefinition([.. loopPoints, new(.0000008f, 0, .25f), new(-.0000008f, 0, .25f)], loop.Options);
        Check("line-cpu-loop-distinct-and-closing-neighbors", repeatedLoop.Length == 0 && RenderLineCollapsed(repeatedLoopMesh)
            && RenderLineMeshEqual(loopMesh, nearClosedLoop.CreateMesh("line")),
            "A-B-A-B has only two distinct positions and is a finite collapsed loop; all consecutive closing points inside one micrometre are removed before the same three-point closed mesh is emitted.");
        var repeated = new RenderLineDefinition([Vector3.Zero, Vector3.Zero, new(.0000001f, 0, 0), Vector3.UnitX], capLine.Options);
        Check("line-cpu-near-duplicate-coalescing", RenderLineMeshEqual(capLine.CreateMesh("line"), repeated.CreateMesh("line")),
            "Adjacent zero and sub-micrometre separations coalesce without spikes, unstable lengths or extra triangles.");
        bool degenerate = true;
        foreach (var d in new[] { new RenderLineDefinition([Vector3.One, Vector3.One], capLine.Options),
            capLine.WithOptions(capLine.Options with { Width = 0 }),
            capLine.WithOptions(capLine.Options with { Loop = true }) })
        { var mesh = d.CreateMesh("line"); mesh.Validate(); degenerate &= RenderLineCollapsed(mesh); }
        Check("line-cpu-empty-shape-finite", degenerate,
            "Coincident points, zero width and a loop with fewer than three distinct points produce a valid finite zero-area draw shape.");

        bool envelope = true, normals = true; int examined = 0;
        Vector3[][] shapes = [ [Vector3.Zero, Vector3.UnitX, Vector3.Zero], [Vector3.Zero, Vector3.UnitX, new(.999999f, .000001f, 0)],
            [Vector3.Zero, Vector3.UnitZ], [new(-.8f, -.2f, .3f), new(-.2f, .4f, -.2f), new(.1f, -.3f, .1f), new(.8f, .2f, .4f)] ];
        foreach (var shape in shapes) foreach (var alignment in Enum.GetValues<RenderLineAlignment>())
            foreach (var corner in Enum.GetValues<RenderLineCorner>()) foreach (var cap in Enum.GetValues<RenderLineCap>())
            {
                var d = new RenderLineDefinition(shape, capLine.Options with { Alignment = alignment, Corner = corner, Cap = cap,
                    CornerSegments = 16, CapSegments = 16, MiterLimit = 2 });
                var mesh = d.CreateMesh("line", cameraB); mesh.Validate();
                foreach (var v in mesh.Vertices) { examined++; envelope &= RenderLineContains(d.Bounds, v.Position); normals &= Math.Abs(v.Normal.Length() - 1) < .0001; }
            }
        Check("line-cpu-degenerate-joins-envelope", envelope && normals,
            "U-turns, near-reversals, tangent/normal parallelism and spatial bends across both alignments and every cap/corner remain inside Bounds with finite unit normals; vertices=" + examined);

        var material = tile.Material(); var changedLength = tile.WithPositions([new(-1, 0, .25f), new(1, 0, .25f)]);
        var binding = changedLength.MaterialBinding(material, "lineSurface");
        Check("line-cpu-tile-gradient-value-update", material.Program.CanonicalJson == changedLength.Material().Program.CanonicalJson
            && Math.Abs(binding.Uniforms["lineUvLength"][0] - 10) < .00001
            && Math.Abs(tile.MaterialBinding(material, "lineSurface").Uniforms["lineUvLength"][0] - 7.5) < .00001,
            "Changed world line length updates Tile gradient normalization as an owned uniform value without changing or recooking Material graph.");
        var tinyTile = new RenderLineDefinition([Vector3.Zero, new(.001f, 0, 0)], capLine.Options with {
            TextureMode = RenderLineTextureMode.Tile, TileLength = 10000 });
        var tinyMaterial = tinyTile.Material(); var tinyBinding = tinyTile.MaterialBinding(tinyMaterial, "lineSurface");
        var collapsedTile = tinyTile.WithPositions([Vector3.Zero, Vector3.Zero]);
        Check("line-cpu-tiny-tile-positive-normalization", tinyTile.UvLength > 0 && tinyTile.UvLength < .000001f
            && Math.Abs(tinyTile.UvLength - 1e-7) < 1e-13
            && tinyMaterial.Uniforms[RenderLineDefinition.UvLengthUniform][0] == tinyTile.UvLength
            && tinyBinding.Uniforms[RenderLineDefinition.UvLengthUniform][0] == tinyTile.UvLength
            && collapsedTile.MaterialBinding(tinyMaterial, "lineSurface").Uniforms[RenderLineDefinition.UvLengthUniform][0] == 1,
            "A legal one-millimetre line with ten-kilometre tiles retains its positive 1e-7 UV normalization exactly in shader defaults and bindings; only a zero-length line substitutes one.");
        RenderLineMaterialCpuChecks();
        RenderLineInvalidChecks(line, capLine.Options);
    }

    private static void RenderLineInvalidChecks(RenderLineDefinition line, RenderLineOptions valid)
    {
        bool badPoints = RenderLineRefuses(() => new RenderLineDefinition([Vector3.Zero], valid))
            && RenderLineRefuses(() => new RenderLineDefinition(Array.Empty<Vector3>(), valid))
            && RenderLineRefuses(() => new RenderLineDefinition([new(float.NaN), Vector3.Zero], valid))
            && RenderLineRefuses(() => new RenderLineDefinition([new(float.PositiveInfinity), Vector3.Zero], valid))
            && RenderLineRefuses(() => new RenderLineDefinition([new(1000001, 0, 0), Vector3.Zero], valid))
            && RenderLineRefuses(() => new RenderLineDefinition(Enumerable.Repeat(Vector3.Zero, 1025), valid))
            && RenderLineRefuses(() => line.WithPosition(-1, Vector3.Zero)) && RenderLineRefuses(() => line.WithPosition(line.PositionCount, Vector3.Zero));
        Check("line-cpu-point-domain-rejected", badPoints, "Fewer than two points, nonfinite/out-of-world points, excess point count and invalid point indices are refused before replacing a definition.");
        RenderLineOptions[] bad = [valid with { Width = float.NaN }, valid with { Width = -.1f }, valid with { Width = 100.1f },
            valid with { TileLength = 0 }, valid with { TileLength = float.PositiveInfinity }, valid with { Normal = Vector3.Zero },
            valid with { Alignment = (RenderLineAlignment)99 }, valid with { TextureMode = (RenderLineTextureMode)99 },
            valid with { Corner = (RenderLineCorner)99 }, valid with { Cap = (RenderLineCap)99 },
            valid with { MiterLimit = .9f }, valid with { MiterLimit = 16.1f }, valid with { CornerSegments = 0 }, valid with { CornerSegments = 17 },
            valid with { CapSegments = 0 }, valid with { CapSegments = 17 }, valid with { Cap = RenderLineCap.Round, CapSegments = 1 },
            valid with { EmissionScale = -.1f }, valid with { EdgeFeather = float.NaN },
            valid with { WidthCurve = [new(0, 1), new(.5f, -1), new(1, 1)] },
            valid with { WidthCurve = [new(0, 1), new(.5f, 1), new(.5f, 2), new(1, 1)] },
            valid with { WidthCurve = [new(0, 1), new(.5f, 1), new(.5000001f, 2), new(1, 1)] },
            valid with { WidthCurve = [new(0, 1), new(1, 16.1f)] },
            valid with { Loop = true, WidthCurve = [new(0, 1), new(1, .5f)] },
            valid with { WidthCurve = Enumerable.Range(0, 9).Select(i => new RenderLineWidthKey(i / 8f, 1)).ToArray() },
            valid with { ColorGradient = [new(0, new(1, 1, 1, -1)), new(1, Vector4.One)] },
            valid with { ColorGradient = [new(0, new(10001, 1, 1, 1)), new(1, Vector4.One)] },
            valid with { ColorGradient = [new(0, Vector4.One), new(0, Vector4.One), new(1, Vector4.One)] },
            valid with { ColorGradient = [new(0, Vector4.One), new(.5f, Vector4.One), new(.5000001f, Vector4.One), new(1, Vector4.One)] },
            valid with { ColorGradient = Enumerable.Range(0, 9).Select(i => new RenderLineColorKey(i / 8f, Vector4.One)).ToArray() } ];
        Check("line-cpu-style-domain-rejected", bad.All(o => RenderLineRefuses(() => line.WithOptions(o))),
            "Invalid widths/keys/HDR/alpha, enum values, tile metres, normal, bounded miter/subdivision and emission/feather inputs are refused atomically; cases=" + bad.Length);
        var nonfinite = Matrix4x4.Identity; nonfinite.M11 = float.NaN;
        Check("line-cpu-transform-domain-rejected", RenderLineRefuses(() => line.WithTransform(nonfinite))
            && RenderLineRefuses(() => line.WithTransform(Matrix4x4.CreateTranslation(1000001, 0, 0))),
            "A nonfinite transform or transformed points outside the world domain is rejected before publishing new points.");
    }

    private static Dictionary<string, Vector4> RenderLineArguments(RenderShaderDefinition material, MaterialProgramBinding binding, Vector2 uv)
    {
        var result = new Dictionary<string, Vector4> { ["uv"] = new(uv, 0, 0), ["worldNormal"] = new(0, 0, 1, 0) };
        foreach (var pair in binding.Uniforms)
        {
            var a = pair.Value; result[pair.Key] = new(a.Length > 0 ? a[0] : 0, a.Length > 1 ? a[1] : 0,
                a.Length > 2 ? a[2] : 0, a.Length > 3 ? a[3] : 0);
        }
        return result;
    }
    private static Vector4 RenderLineIndependentGradient(double u)
    {
        double t; double[] a, b;
        if (u < .4f) { t = Math.Clamp(u / (double).4f, 0, 1); a = [2, .2f, .05f, .25f]; b = [.3f, 1.5f, .5f, .8f]; }
        else { t = Math.Clamp((u - .4f) / (1 - (double).4f), 0, 1); a = [.3f, 1.5f, .5f, .8f]; b = [.1f, .3f, 2.5f, .4f]; }
        return new((float)(a[0] + (b[0] - a[0]) * t), (float)(a[1] + (b[1] - a[1]) * t),
            (float)(a[2] + (b[2] - a[2]) * t), (float)(a[3] + (b[3] - a[3]) * t));
    }
    private static void RenderLineMaterialCpuChecks()
    {
        var line = RenderLineFixture(); bool nativeReferenceRefused = true;
        foreach (var blend in new[] { ForwardMaterialBlend.Additive, ForwardMaterialBlend.Premultiplied, ForwardMaterialBlend.Opaque })
        {
            var material = line.Material(blend: blend); var binding = line.MaterialBinding(material, "lineSurface");
            try
            {
                ShaderEvaluator.EvaluateSurface(material.Program, RenderLineArguments(material, binding, new(line.UvLength * .5f, .5f)));
                nativeReferenceRefused = false;
            }
            catch (ShaderBuildException error) { nativeReferenceRefused &= error.Diagnostic.Code == "SHADER_REFERENCE_NATIVE"; }
            var parsed = ShaderProgram.ParseJson(material.Program.CanonicalJson);
            Check("line-cpu-owned-shader-roundtrip-" + blend, parsed.CanonicalJson == material.Program.CanonicalJson
                && parsed.SurfaceOutputs is not null && parsed.IrSha256 == material.Program.IrSha256
                && MaterialShaderAuthoring.IsPremultiplied(parsed) == (blend == ForwardMaterialBlend.Premultiplied),
                "Line gradient/feather uses canonical ordinary typed Surface IR with exact owned roundtrip.");
        }
        Check("line-cpu-native-reference-explicit", nativeReferenceRefused,
            "CPU ShaderEvaluator explicitly refuses native expressions instead of pretending to execute them; independent HDR/alpha/feather math is checked against actual GPU captures.");
    }

    private static RenderShaderDefinition RenderLineBackgroundMaterial()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        return b.BuildSurface("lineBackground", new(g.Constant(Vector4.One, ShaderSemantic.LinearColor), g.Constant(0f), g.Constant(1f),
            g.Constant(new Vector3(.035f, .05f, .075f), ShaderSemantic.LinearColor), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
            { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) });
    }
    private static RenderSceneFrame RenderLineScene(string hash, RenderLineDefinition line, RenderShaderDefinition material,
        RenderShaderDefinition background, ForwardMaterialBlend blend, MaterialProgramBinding? lineBinding = null)
    {
        var lineAsset = new ForwardMaterial("line-effect", new(0, 0, 0, 1), 0, 1, [0, 0, 0, 255], hash, "RenderLineChecks")
            { Blend = blend, ProgramBinding = lineBinding ?? line.MaterialBinding(material, "lineSurface") };
        var bgAsset = new ForwardMaterial("line-background", Vector4.One, 0, 1, [255, 255, 255, 255], hash, "RenderLineChecks")
            { ProgramBinding = background.MaterialBinding("lineBackground") };
        return new RenderSceneBuilder().AddMesh(line.CreateMesh("line", ForwardCamera.Patch)).AddMesh(ForwardGeometry.Quad("background", .75f))
            .AddMaterial(lineAsset).AddMaterial(bgAsset).AddInstance("line", "line", "line-effect", Matrix4x4.Identity, 2, false)
            .AddInstance("background", "background", "line-background", Matrix4x4.CreateScale(2, 2, 1), 1, false)
            .AddCamera("view", ForwardCamera.Patch with { Ambient = 0, LightIntensity = 0, Exposure = 1 })
            .BuildFrame(SceneBuilderBinding(hash), "view", shadowEnabled: false);
    }

    private static void RenderLineGpuChecks(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        const int width = 192, height = 128;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var line = RenderLineFixture(); var material = line.Material(); var background = RenderLineBackgroundMaterial();
        var frame = RenderLineScene(report.BuildHash, line, material, background, ForwardMaterialBlend.Additive);
        RenderColor? color = null;
        RenderColor Compose(RenderAuthoringComposer c, RenderShaderDefinition active)
        { c.Material("lineSurface", active); c.Material("lineBackground", background); color = c.Forward("scene", "world", "view").Color; return color; }
        using var session = job.CreateSession(VfxVolumePaths(shaders), settings, effects);
        try
        {
            report.Device = session.DeviceInfo;
            var apply = job.TryApply(session, session.Revision, frame, "world", settings, effects, c => Compose(c, material), RenderLineProfile());
            AtmosphereTeardowns(apply, report);
            Check("line-gpu-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            string resource = color!.ResourceId; var input = frame.ToForwardFrameInput();
            int cooks = cooker.CookCount;
            var ordinary = session.Draw(input); var transfer = session.LastReadbackObservation();
            Check("line-gpu-normal-image-transfer-zero", ordinary.ColorRgba.Length == 0
                && transfer is { HostMappedBytes: 0, Copies.Length: 0 } && session.InspectGeometryValidation().Length == 0
                && session.InspectColorHistory().Length == 0 && cooker.CookCount == cooks,
                "Ordinary CPU point-list mesh Draw transfers no images, uses no generated-geometry guard or History, and performs no shader Cook.");
            var captured = session.Capture(input); var hdr = session.ReadPipelineTensor(resource);
            SaveCompositionCapture("line-additive", captured, report, output);
            RenderLineGpuColorOracle("line-gpu-independent-additive-alpha", hdr, width, height, line, ForwardMaterialBlend.Additive);

            var changed = line.WithPositions([new(-.8f, 0, .25f), new(.9f, 0, .25f)]);
            var changedFrame = RenderLineScene(report.BuildHash, changed, material, background, ForwardMaterialBlend.Additive);
            var changedInput = changedFrame.ToForwardFrameInput();
            session.Draw(changedInput); var changedHdr = session.ReadPipelineTensor(resource); var changedCapture = session.Capture(changedInput);
            Check("line-gpu-position-and-length-update-no-cook", !hdr.SequenceEqual(changedHdr) && cooker.CookCount == cooks,
                "Ordinary Scene mesh replacement and latest Tile normalization binding change point positions/gradient without a new Material graph or Cook.");
            RenderLineGpuColorOracle("line-gpu-independent-updated-tile-gradient", changedHdr, width, height, changed, ForwardMaterialBlend.Additive);
            var tinyTile = line.WithPositions([new(-.05f, 0, .25f), new(.05f, 0, .25f)])
                .WithOptions(line.Options with { TileLength = 1000000 });
            var tinyInput = RenderLineScene(report.BuildHash, tinyTile, material, background, ForwardMaterialBlend.Additive).ToForwardFrameInput();
            session.Draw(tinyInput);
            RenderLineGpuColorOracle("line-gpu-independent-tiny-tile-gradient", session.ReadPipelineTensor(resource), width, height,
                tinyTile, ForwardMaterialBlend.Additive, minimumPixels: 70);
            Check("line-gpu-tiny-normalization-no-cook", cooker.CookCount == cooks
                && tinyTile.MaterialBinding(material, "lineSurface").Uniforms[RenderLineDefinition.UvLengthUniform][0] == tinyTile.UvLength,
                "The same cooked Material renders a ten-centimetre line with million-metre tiles and positive 1e-7 normalization through its current binding without Cook.");
            session.Draw(changedInput);
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "line.dpv"), saved);
            var package = DevelopmentPipelinePackage.Load(saved);
            Check("line-owned-current-material-defaults", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && package.MaterialPrograms!.Defaults["line-effect"].Uniforms["lineUvLength"][0] == changed.UvLength
                && package.ColorPipeline!.InspectHistory().Length == 0 && !package.ColorPipeline.UsesComputeGeometry,
                "Current Material/Tile normalization and shaders are fully owned within unchanged 512KiB; the CPU point-list Scene mesh remains explicit caller input; bytes=" + saved.Length);
            using var cold = package.CreateRenderer();
            try
            {
                var noBindings = changedInput with { Scene = changedInput.Scene with {
                    Materials = changedInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); var coldImage = cold.CapturePipeline(noBindings);
                Check("line-bindingless-cold-exact-with-same-scene", coldImage.ColorRgba.SequenceEqual(changedCapture.ColorRgba)
                    && SameBits(cold.ReadPipelineTensor(resource), changedHdr) && cold.InspectColorHistory().Length == 0,
                    "A fresh owner restores exact HDR and image from saved Material defaults and the same immutable caller-supplied mesh Scene, without binding callbacks or GPU checkpoint.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }

            var bad = new RenderShaderBuilder(RenderShaderKind.Material); var g = bad.Graph;
            var badMaterial = bad.BuildSurface("lineSurface", new(g.Constant(Vector4.One, ShaderSemantic.LinearColor), g.Constant(0f), g.Constant(1f),
                g.Constant(new Vector3(-1, 0, 0), ShaderSemantic.LinearColor), g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
                { LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) });
            var badFrame = RenderLineScene(report.BuildHash, changed, badMaterial, background, ForwardMaterialBlend.Additive,
                badMaterial.MaterialBinding("lineSurface")); long revision = session.Revision;
            var failed = job.TryApply(session, revision, badFrame, "world", settings, effects, c => Compose(c, badMaterial), RenderLineProfile());
            AtmosphereTeardowns(failed, report);
            Check("line-invalid-candidate-keeps-owner", !failed.Applied && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(saved) && session.Capture(changedInput).ColorRgba.SequenceEqual(changedCapture.ColorRgba)
                && SameBits(session.ReadPipelineTensor(resource), changedHdr),
                "Negative candidate radiance is rejected before replacing accepted revision, defaults, HDR and displayed pixels; diagnostics="
                + string.Join(';', failed.Diagnostics.Select(d => d.Code + ":" + d.Message)));

            var premul = line.Material(blend: ForwardMaterialBlend.Premultiplied);
            var premulFrame = RenderLineScene(report.BuildHash, line, premul, background, ForwardMaterialBlend.Premultiplied);
            var premulApply = job.TryApply(session, revision, premulFrame, "world", settings, effects, c => Compose(c, premul), RenderLineProfile());
            AtmosphereTeardowns(premulApply, report);
            Check("line-premultiplied-gpu-apply", premulApply.Applied, string.Join(';', premulApply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var premulInput = premulFrame.ToForwardFrameInput(); var premulCapture = session.Capture(premulInput);
            RenderLineGpuColorOracle("line-gpu-independent-premultiplied-alpha", session.ReadPipelineTensor(color!.ResourceId), width, height,
                line, ForwardMaterialBlend.Premultiplied);
            SaveCompositionCapture("line-premultiplied", premulCapture, report, output);
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static void RenderLineGpuColorOracle(string name, float[] hdr, int width, int height, RenderLineDefinition line, ForwardMaterialBlend blend,
        int minimumPixels = 500)
    {
        double start = line.Positions[0].X, end = line.Positions[^1].X, max = 0; int compared = 0;
        double[] background = [.035f, .05f, .075f];
        for (int x = 0; x < width; x++)
        {
            double worldX = 2 * (x + .5) / width - 1;
            if (worldX < start + .025 || worldX > end - .025) continue;
            var expected = RenderLineIndependentGradient((worldX - start) / (end - start));
            for (int y = 0; y < height; y++)
            {
                double worldY = 2 * (y + .5) / height - 1;
                if (Math.Abs(worldY) >= .16) continue;
                double across = .5 - Math.Abs(worldY) / .32, feather = Math.Clamp(across / (double).1f, 0, 1);
                feather = feather * feather * (3 - 2 * feather);
                double coverage = expected.W * feather;
                int offset = (y * width + x) * 4;
                double[] rgb = [expected.X, expected.Y, expected.Z];
                for (int c = 0; c < 3; c++)
                {
                    double value = background[c] * (blend == ForwardMaterialBlend.Premultiplied ? 1 - coverage : 1)
                        + rgb[c] * coverage * 1.7f;
                    max = Math.Max(max, Math.Abs(hdr[offset + c] - value));
                }
                compared++;
            }
        }
        Check(name, hdr.All(float.IsFinite) && compared > minimumPixels && max < .003,
            "Independent pixel-centre world coordinate, double HDR/alpha gradient, smooth edge coverage and known opaque background verify exactly-once additive/premultiplied opacity before tone mapping; pixels="
            + compared + " maximumHDR=" + max);
    }
}
