using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Live;

namespace Samples.ShoreFoamLab;

/// <summary>Geometry study in metres; a deterministic ten-second advance, hold and retreat.</summary>
internal sealed class ShoreFoamScene
{
    private readonly RenderSceneBuilder scene = new();
    private readonly string identity;
    private readonly ShoreFoamPipeline pipeline;
    private readonly string view;
    private float lastClock = float.NaN;
    private ForwardMesh foam;
    private ForwardMesh water;
    private ForwardCamera sortCamera;
    private bool cameraChanged;
    private int fluidVertexCount, fluidIndexCount;
    private int foamVertexCount, foamIndexCount;
    private ShoreFoamMesh.MeshEvidence foamEvidence;
    // Scratch storage is private and never published as ForwardMesh output.
    private uint[] fluidSource = [];
    private (double Depth, int Triangle)[] fluidOrder = [];
    private static readonly Comparison<(double Depth, int Triangle)> CompareFluidOrder =
        static (a, b) => {
            int depth = b.Depth.CompareTo(a.Depth);
            return depth != 0 ? depth : a.Triangle.CompareTo(b.Triangle);
        };
    private static readonly ForwardVertex[] SandBaseVertices = CreateSandBase();
    private static readonly uint[] SandIndices = Indices(129, 129);
    private const int WaterNodesX = ShoreFoamMesh.CellsX + 1, WaterNodesZ = 13;
    private static readonly uint[] WaterIndices = Indices(WaterNodesX, WaterNodesZ);
    internal ForwardCamera Camera { get; }
    internal ShoreFoamScene(string identity, ShoreFoamPipeline pipeline)
    {
        this.identity = identity; this.pipeline = pipeline;
        view = Environment.GetEnvironmentVariable("SHORE_FOAM_VIEW") ?? "Overview";
        Camera = CreateCamera(view, pipeline.SunDirection);
        sortCamera = Camera;
        foam = ShoreFoamMesh.Create(0);
        foamEvidence = ShoreFoamMesh.LastEvidence;
        water = Water(0);
        var fluid = Fluid(water, foam, Camera);
        fluidVertexCount = fluid.Vertices.Length; fluidIndexCount = fluid.Indices.Length;
        scene.AddMesh(Sand(0)).AddMesh(fluid);
        scene.AddMaterial(Material("shore-sand", new(.29f, .22f, .14f, 1), .68f))
            .AddMaterial(Material("shore-fluid", Vector4.One, .79f, true));
        scene.AddInstance("shore-sand", "shore-sand", "shore-sand", Matrix4x4.Identity, 1, true)
            .AddInstance("shore-fluid", "shore-fluid", "shore-fluid", Matrix4x4.Identity, 2, false)
            .AddCamera("view", Camera);
        foamVertexCount = foam.Vertices.Length; foamIndexCount = foam.Indices.Length;
    }
    private ForwardMaterial Material(string id, Vector4 color, float roughness, bool water = false)
        => new(id, color, 0, roughness, [255, 255, 255, 255], Hash(id + ";shore-foam-lab-v1"), "ShoreFoamScene/" + id)
        {
            ProgramBinding = water ? FluidBinding(0)
                : pipeline.Solid.MaterialBinding(ShoreFoamPipeline.SolidProgram).WithUniforms(
                    new Dictionary<string, float[]> { ["shoreSandWeight"] = [1] }),
            Blend = water ? ForwardMaterialBlend.Premultiplied : ForwardMaterialBlend.Opaque
        };

    private MaterialProgramBinding FluidBinding(float clock)
        => pipeline.Fluid.MaterialBinding(ShoreFoamPipeline.MixedProgram).WithUniforms(
            new Dictionary<string, float[]> { ["shoreMaterialTravel"] = [ShoreFoamModel.Evaluate(clock).MaterialTravel] });

    internal void SetViewCamera(ForwardCamera camera)
    {
        camera.Validate();
        if (camera == sortCamera) return;
        // Live supplies the final free-camera after Frame. Retain the authored
        // camera for F/reset and use this accepted view for the following sort.
        sortCamera = camera; cameraChanged = true;
    }

    internal RenderSceneFrame Frame(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed is < 0 or > 86400) throw new RenderContractException("SHORE_FOAM_CLOCK");
        // An explicit authoring replay resets the entire event at ten seconds; there is no GPU History to mix across it.
        float clock = elapsed % 10;
        bool clockChanged = BitConverter.SingleToInt32Bits(clock) != BitConverter.SingleToInt32Bits(lastClock);
        if (clockChanged || cameraChanged)
        {
            var nextFoam = clockChanged ? ShoreFoamMesh.Create(clock) : foam;
            var nextWater = clockChanged ? Water(clock) : water;
            var nextFluid = Fluid(nextWater, nextFoam, sortCamera);
            var edit = scene.TryEdit(scene.Revision, draft => {
                draft.SetGeometry("shore-fluid", nextFluid);
                if (clockChanged) draft.SetGeometry("shore-sand", Sand(clock)).BindMaterialProgram("shore-fluid", FluidBinding(clock));
            });
            if (!edit.Applied) throw new RenderContractException("SHORE_FOAM_SCENE_EDIT");
            foam = nextFoam; water = nextWater;
            if (clockChanged) foamEvidence = ShoreFoamMesh.LastEvidence;
            foamVertexCount = foam.Vertices.Length; foamIndexCount = foam.Indices.Length; lastClock = clock;
            fluidVertexCount = nextFluid.Vertices.Length; fluidIndexCount = nextFluid.Indices.Length;
            cameraChanged = false;
        }
        const string state = "shore-foam-lab/render-only/v1";
        return scene.BuildFrame(new("shore-foam-lab", identity, state, Hash(state), identity, (int)(elapsed * 60), 1, 1),
            "view", shadowEnabled: false, instanced: true);
    }
    internal RenderLiveSourceInspection Inspect() => new(view,
        new Dictionary<string, double>(StringComparer.Ordinal) {
            ["eventPeriodSeconds"] = 10, ["foamVertices"] = foamVertexCount, ["foamIndices"] = foamIndexCount,
            ["shoreMinimumXMetres"] = ShoreFoamModel.MinimumX, ["shoreMaximumXMetres"] = ShoreFoamModel.MaximumX,
            ["shoreWidthMetres"] = ShoreFoamModel.MaximumX - ShoreFoamModel.MinimumX,
            ["foamGridCellsX"] = ShoreFoamMesh.CellsX, ["foamGridCellsZ"] = ShoreFoamMesh.CellsZ,
            ["fluidVertices"] = fluidVertexCount, ["fluidIndices"] = fluidIndexCount,
            ["premultipliedInstances"] = 1, ["waterVertices"] = water.Vertices.Length, ["waterIndices"] = water.Indices.Length,
            ["foamBoundarySegments"] = foamEvidence.BoundarySegments, ["foamOpenBoundaryEdges"] = foamEvidence.OpenBoundaryEdges,
            ["foamMinimumThicknessMetres"] = foamEvidence.MinimumThickness, ["foamMaximumThicknessMetres"] = foamEvidence.MaximumThickness,
            ["foamGuideDensitySamples"] = foamEvidence.GuideDensitySamples, ["foamProjectedAreaSquareMetres"] = foamEvidence.ProjectedArea,
            ["cameraEyeX"] = sortCamera.Eye.X, ["cameraEyeY"] = sortCamera.Eye.Y, ["cameraEyeZ"] = sortCamera.Eye.Z,
            ["transparentSortCameraLatencyFrames"] = 1,
            ["foamAlphaCutout"] = 0, ["foamTextureCount"] = 0, ["temporalHistoryCount"] = 0,
            ["foamMaximumMicroNormalProxyMetres"] = .0002,
            ["sandNearGridSpacingMetres"] = .04,
            ["shadowSize"] = pipeline.ShadowEnabled ? 2048 : 0,
            ["shadowWorldWidthMetres"] = pipeline.ShadowEnabled ? 3.2 : 0,
            ["shadowPcfRadius"] = 0,
            ["shadowDepthBias"] = pipeline.ShadowEnabled ? .00012 : 0 },
        new Dictionary<string, string>(StringComparer.Ordinal) {
            ["geometry"] = "Whole 16m water-front deposition plus transported rear branches, closed sidewalls and real pores; fixed world domain independent of view/capture; CPU topology changes",
            ["clock"] = "Absolute deterministic 0..10 second event; explicit ten-second authoring replay",
            ["fluidUv"] = "Foam UV=(actual local optical thickness metres,density); Water UV=(-1-depth/.35m,0); no triangles share the tag boundary",
            ["transparentComposition"] = "One identity-World premultiplied water/foam mesh, no CastShadow; stable back-to-front projected centroid order for clock or prior accepted camera changes; approximate triangle sorting, not OIT; Live supplies camera after Frame so fast camera motion has one-frame order latency",
            ["microOptics"] = "World-XZ minus explicit material travel, transported optical proxy; not exact photo-guide correspondence; bounded normal grain, no geometry displacement/cutout",
            ["wetSand"] = "UV.x from shared Model.Wetness(current Front + retained peak Front), darkened albedo and roughness to 0.20",
            ["lighting"] = pipeline.ShadowEnabled ? "PBR directional Sun + matte diffuse sky; 2048 interpolated radius-0 PCF over 3.2m with bounded normal receiver offset" : "PBR directional Sun + matte diffuse sky; shadow disabled for diagnosis",
            ["scope"] = "Single 16m whole-shore swash study; not a physically simulated full ocean or a reference-quality certification",
            ["camera"] = "SHORE_FOAM_VIEW=Overview|Top|Left|Right|Close|Side|Neck; full domain is generated for every view; final free-camera feeds next-frame transparent index order" });

    private static ForwardCamera CreateCamera(string view, Vector3 sun)
    {
        float centreX = view == "Left" ? -5.4f : view == "Right" ? 5.4f : 0;
        var target = view == "Neck" ? new Vector3(.676f,.035f,.669f) : new Vector3(centreX, .025f, .4f);
        var eye = view switch {
            "Overview" => new Vector3(0, 11.5f, 9),
            "Left" or "Right" => new Vector3(centreX, 1.6f, 1.8f),
            "Close" => new Vector3(.10f, 1.30f, 1.65f),
            "Top" => new Vector3(0, 14f, .45f),
            "Neck" => new Vector3(.676f,.36f,.95f),
            "Side" => new Vector3(1.65f, .22f, .95f),
            _ => throw new RenderContractException("SHORE_FOAM_VIEW") };
        var camera = ForwardCamera.Create(eye, target, sun * 7, target);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(view == "Close" ? .83f : .77f, 16f / 9, .035f, 45);
        projection.M22 = -projection.M22;
        return camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            DirectionToLight = sun, Ambient = 0, LightIntensity = 1, Exposure = 1 };
    }
    private static ForwardVertex[] CreateSandBase()
    {
        const int nx = 129, nz = 129; var vertices = new ForwardVertex[nx * nz];
        for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
        {
            float px = SandAxis(x, 0), pz = SandAxis(z, .4f);
            vertices[x + z * nx] = new(new(px, ShoreFoamModel.SandHeight(px, pz), pz),
                Normal(px, pz, 0, false), Vector2.Zero);
        }
        return vertices;
    }
    private static ForwardMesh Sand(float clock)
    {
        const int nx = 129, nz = 129;
        var vertices = (ForwardVertex[])SandBaseVertices.Clone();
        // The exact same contact/memory samples as Model.Wetness, in the same
        // arithmetic order. Front is independent of z, so prepare it once per
        // x column instead of repeating its trigonometry for every vertex.
        Span<float> fronts = stackalloc float[10], weights = stackalloc float[10], clocks = stackalloc float[10];
        float time = Math.Clamp(clock, 0, ShoreFoamModel.DurationSeconds);
        clocks[0] = time; weights[0] = 1; int count = 1;
        for (int i = 1; i <= 8; i++)
        {
            float lag = i * .25f; if (time < lag) break;
            clocks[count] = time - lag; weights[count++] = 1 - ShoreFoamModel.Smooth(lag, .35f, 2f);
        }
        if (time >= 4.1f && time <= 6.1f)
        {
            clocks[count] = 4.1f; weights[count++] = 1 - ShoreFoamModel.Smooth(time - 4.1f, .35f, 2f);
        }
        for (int x = 0; x < nx; x++)
        {
            float px = SandAxis(x, 0);
            for (int i = 0; i < count; i++) fronts[i] = ShoreFoamModel.Front(px, clocks[i]);
            for (int z = 0; z < nz; z++)
            {
                int at = x + z * nx; var vertex = vertices[at]; float pz = vertex.Position.Z;
                float wet = ShoreFoamModel.Smooth(fronts[0] - pz, -.025f, .045f);
                for (int i = 1; i < count; i++)
                    wet = MathF.Max(wet, weights[i] * ShoreFoamModel.Smooth(fronts[i] - pz, -.025f, .045f));
                vertices[at] = new(vertex.Position, vertex.Normal, new(Math.Clamp(wet, 0, 1), 0));
            }
        }
        return Mesh("shore-sand", vertices, SandIndices);
    }
    private static float SandAxis(int index, float centre)
        => index < 24 ? centre - 8 + 6.4f * index / 24
            : index <= 104 ? centre - 1.6f + .04f * (index - 24)
            : centre + 1.6f + 6.4f * (index - 104) / 24;
    private static ForwardMesh Water(float clock)
    {
        const int nx = WaterNodesX, nz = WaterNodesZ; var vertices = new ForwardVertex[nx * nz];
        for (int x = 0; x < nx; x++)
        {
            // Use the same world-x columns at every point of the shore. Sparse
            // outer water columns would leave the new full-width foam following
            // a different front from the actually rasterized water triangles.
            float px = ShoreFoamModel.MinimumX + (ShoreFoamModel.MaximumX - ShoreFoamModel.MinimumX) * x / (nx - 1);
            float front = ShoreFoamModel.Front(px, clock);
            for (int z = 0; z < nz; z++)
            {
                float pz = z <= 4 ? -8 + (front - .32f + 8) * z / 4
                    : front - .32f + .04f * (z - 4);
                float y = ShoreFoamModel.WaterHeight(px, pz, clock);
                float depth = Math.Clamp((y - ShoreFoamModel.SandHeight(px, pz)) / .35f, 0, 1);
                vertices[x + z * nx] = new(new(px, y, pz), Normal(px, pz, clock, true), new(-1-depth, 0));
            }
        }
        return Mesh("shore-water", vertices, WaterIndices);
    }

    private ForwardMesh Fluid(ForwardMesh water, ForwardMesh foam, ForwardCamera camera)
    {
        const int maximumFoamVertices = 65536 - WaterNodesX * WaterNodesZ;
        int maximumFoamIndices = 196608 - WaterIndices.Length;
        if (foam.Vertices.Length > maximumFoamVertices || foam.Indices.Length > maximumFoamIndices)
            throw new RenderContractException("SHORE_FOAM_FLUID_BUDGET");
        var vertices = new ForwardVertex[water.Vertices.Length + foam.Vertices.Length];
        water.Vertices.CopyTo(vertices, 0); foam.Vertices.CopyTo(vertices, water.Vertices.Length);
        int sourceCount = water.Indices.Length + foam.Indices.Length;
        if (fluidSource.Length < sourceCount) fluidSource = new uint[sourceCount];
        var source = fluidSource;
        water.Indices.CopyTo(source, 0);
        for (int i = 0; i < foam.Indices.Length; i++) source[water.Indices.Length+i] = foam.Indices[i] + (uint)water.Vertices.Length;
        int triangleCount = sourceCount / 3;
        if (fluidOrder.Length < triangleCount) fluidOrder = new (double Depth, int Triangle)[triangleCount];
        var order = fluidOrder;
        for (int i = 0; i < triangleCount; i++)
        {
            Vector3 centre = (vertices[source[i*3]].Position + vertices[source[i*3+1]].Position + vertices[source[i*3+2]].Position) / 3;
            Vector4 clip = Vector4.Transform(new Vector4(centre, 1), camera.ViewProjection);
            // A centroid behind/on the camera plane stays finite and is placed first.
            // Hardware clip/depth still determines visibility; this is not an OIT solver.
            double depth = clip.W > 1e-8f ? (double)clip.Z / clip.W : double.MaxValue;
            if (!double.IsFinite(depth)) throw new RenderContractException("SHORE_FOAM_SORT_NONFINITE");
            order[i] = (depth, i);
        }
        order.AsSpan(0, triangleCount).Sort(CompareFluidOrder);
        var indices = new uint[sourceCount];
        for (int i = 0; i < triangleCount; i++)
        {
            int input = order[i].Triangle * 3;
            indices[i*3] = source[input]; indices[i*3+1] = source[input+1]; indices[i*3+2] = source[input+2];
        }
        var fluid = Mesh("shore-fluid", vertices, indices);
        fluid.Validate(); return fluid;
    }
    private static Vector3 Normal(float x, float z, float clock, bool water)
    {
        const float e = .006f;
        float Height(float px, float pz) => water ? ShoreFoamModel.WaterHeight(px, pz, clock) : ShoreFoamModel.SandHeight(px, pz);
        return Vector3.Normalize(new(-(Height(x + e, z) - Height(x - e, z)) / (2 * e), 1,
            -(Height(x, z + e) - Height(x, z - e)) / (2 * e)));
    }
    private static uint[] Indices(int nx, int nz)
    {
        var values = new uint[(nx - 1) * (nz - 1) * 6]; int k = 0;
        for (int z = 0; z < nz - 1; z++) for (int x = 0; x < nx - 1; x++)
        {
            uint a = (uint)(x + z * nx), b = a + 1, c = a + (uint)nx, d = c + 1;
            values[k++] = a; values[k++] = d; values[k++] = b;
            values[k++] = a; values[k++] = c; values[k++] = d;
        }
        return values;
    }
    private static ForwardMesh Mesh(string id, ForwardVertex[] vertices, uint[] indices)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
        return new(id, vertices, indices, Convert.ToHexStringLower(hash.GetHashAndReset()), "ShoreFoamScene/" + id);
    }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
