using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>An independent masked low sheet with exactly the current water's
/// vertex order and indexed triangles. Water and sheet previous-successful
/// positions share the existing water Motion History: even texels are the
/// original water float4; odd texels are sheet xyz and unmodified elapsed seconds.
/// No separate History, full-frame Motion output or engine path is introduced.</summary>
internal sealed class CoastalFoamSheetAuthoring
{
    internal const string MeshId = "coastal-foam-sheet";
    internal const string GeometryPass = "coastal-foam-sheet-geometry";
    internal const string PreviousPass = "coastal-foam-sheet-previous";
    internal const string MotionPass = "tidal-motion";
    internal const float MinimumClearance = .0004f;
    internal static readonly RenderBufferExtent StreamExtent = new(338, 193);
    internal static readonly RenderBufferExtent PreviousWorldExtent = new(169, 193);

    private readonly RenderAuthoringComposer composer;
    private readonly OceanGeometryComposition water;
    private readonly RenderHistory history;
    private readonly RenderStorageBuffer combined;
    private readonly RenderShaderDefinition geometryShader, previousShader;
    private readonly RenderShaderParameter<ShaderFloat> geometryTime, previousTime;
    private bool motionBuilt;
    internal RenderStorageBuffer Vertices { get; }
    internal RenderStorageBuffer PreviousWorld { get; }
    internal RenderGeometryBounds Bounds { get; }

    private static string Finite(string value)
        => "all((asuint(" + value + ")&2139095040)!=2139095040)";

    private static void Native(RenderShaderBuilder b, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression,
        ShaderSemantic semantic = ShaderSemantic.None)
    {
        int depth = 0, openings = 0;
        foreach (char value in expression)
        {
            if (value == '(') { depth++; openings++; }
            else if (value == ')' && --depth < 0)
                throw new InvalidOperationException("COASTAL_FOAM_SHEET_NATIVE_PARENTHESES:" + name);
        }
        if (depth != 0 || openings > 64 || expression.Length > 4096)
            throw new InvalidOperationException("COASTAL_FOAM_SHEET_NATIVE_BOUNDS:" + name);
        b.Graph.RegisterNative(new(name, type, semantic, parameters, expression,
            [ShaderStage.Compute], ["float32"])
        { Source = new("<CoastalFoamSheetAuthoring>", Symbol: name) });
    }

    // The same published a,b,a+1 / a+1,b,b+1 topology and inclusive UV knots.
    // This GPU PreviousWorld mesh must not opt into CPU FixedTopologyMotion.
    internal static ForwardMesh CreateGeometry()
        => OceanGeometryAuthoring.CreateGeometry(ContinuousCrestRecipe.Grid, MeshId);

    internal CoastalFoamSheetAuthoring(RenderAuthoringComposer c, TidalCoveScene scene,
        OceanGeometryComposition water, CoastalFoamLayerField field)
    {
        ArgumentNullException.ThrowIfNull(c); ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(water); ArgumentNullException.ThrowIfNull(field);
        if (!scene.ContinuousCrest || water.Grid != ContinuousCrestRecipe.Grid
            || water.MeshId != TidalCoveScene.WaterMesh || water.Vertices.Extent != StreamExtent
            || water.Vertices.Format != RenderBufferFormat.Rgba32Float
            || water.Vertices.Lifetime != RenderResourceLifetime.Retained
            || scene.CoastalFoamSheetObjectId == 0)
            throw new InvalidOperationException("COASTAL_FOAM_SHEET_CURRENT_GRID_REQUIRED");
        composer = c; this.water = water;
        Bounds = new(water.Bounds.Minimum, water.Bounds.Maximum + Vector3.UnitY * .0305f);
        Vertices = c.Resources.StorageBuffer("coastal-foam-sheet-vertices", StreamExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        combined = c.Resources.StorageBuffer("coastal-foam-sheet-history-pack", StreamExtent);
        history = c.Resources.NumericHistory("tidal-motion-vertices", StreamExtent, new(0, 0, 0, -1));
        PreviousWorld = c.Resources.StorageBuffer("coastal-foam-sheet-previous-world", PreviousWorldExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead);

        {
            var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
            var invocation = g.Input<ShaderFloat2>("uv");
            geometryTime = b.HistoryClockUniform("coastalFoamSheetTime", 0);
            Native(b, "coastalFoamSheetNode", ShaderValueType.Float4,
                [new("uv", ShaderValueType.Float2)],
                Finite("uv") + "&&all(uv>=0.0)&&all(uv<1.0)?"
                + "float4(floor(floor(uv.x*338.0)*0.5),floor(uv.y*193.0),"
                + "floor(uv.x*338.0)-floor(floor(uv.x*338.0)*0.5)*2.0,0.0):float4(asfloat(2143289344))");
            var node = g.Call<ShaderFloat4>("coastalFoamSheetNode", null, ShaderValue.From(invocation));
            var sourceAddress = g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Scale(g.Component(node, 0), g.Constant(2f))),
                g.Scale(g.Constant(Vector2.UnitY), g.Component(node, 1)));
            var source = b.Buffer("coastalFoamSheetCurrentWater", water.Vertices, TextureFilter.Nearest);
            var even = g.LoadBufferTexel(source, sourceAddress);
            var odd = g.LoadBufferTexel(source, g.Add(sourceAddress, g.Constant(Vector2.UnitX)));
            var uvRecord = g.Compose(g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Scale(g.Component(node, 0), g.Constant(1f / 168))),
                g.Scale(g.Constant(Vector3.UnitY), g.Scale(g.Component(node, 1), g.Constant(1f / 192)))), g.Constant(0f));
            var rest = ContinuousCrestRecipe.RestFromRecord(b, uvRecord);
            // H already tapers as density squared and is zero in open pores.
            // The fragment's optical cutout selects its visible support. Applying
            // a second opacity ramp here would flatten a dense rim into a Film.
            // The fine pore field is smaller than a water grid cell. A fixed
            // convex footprint filter prevents point-sampled holes from making
            // alternating planar height strips. Fragment opacity keeps the fine
            // field; this filters only the coarse geometry's metre thickness.
            ShaderExpr<ShaderFloat>? levelSum=null,gxSum=null,gzSum=null;
            int[] kernel=[1,2,1];
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
            {
                var at=g.Add(rest,g.Constant(new Vector3(x*ContinuousCrestRecipe.NearCell.X*.5f,0,z*ContinuousCrestRecipe.NearCell.Y*.5f)));
                var height=g.Component(field.Read(b,at),1);
                var h=g.Scale(height,g.Constant(kernel[x+1]*kernel[z+1]/16f));
                levelSum=levelSum.HasValue?g.Add(levelSum.Value,h):h;
                if(x!=0){var hx=g.Scale(height,g.Constant(x*kernel[z+1]/(4*ContinuousCrestRecipe.NearCell.X)));gxSum=gxSum.HasValue?g.Add(gxSum.Value,hx):hx;}
                if(z!=0){var hz=g.Scale(height,g.Constant(z*kernel[x+1]/(4*ContinuousCrestRecipe.NearCell.Y)));gzSum=gzSum.HasValue?g.Add(gzSum.Value,hz):hz;}
            }
            var level=levelSum??throw new InvalidOperationException("COASTAL_FOAM_SHEET_THICKNESS_FILTER");
            var clearance = g.Add(g.Constant(MinimumClearance), g.Max(level, g.Constant(0f)));
            Native(b,"coastalFoamSheetNeighborTexel",ShaderValueType.Float2,
                [new("at",ShaderValueType.Float2),new("offset",ShaderValueType.Float2)],
                "clamp(at+offset,float2(0.0),float2(336.0,192.0))");
            ShaderExpr<ShaderFloat4> ReadNeighbor(Vector2 offset)=>g.LoadBufferTexel(source,
                g.Call<ShaderFloat2>("coastalFoamSheetNeighborTexel",null,ShaderValue.From(sourceAddress),ShaderValue.From(g.Constant(offset))));
            Native(b,"coastalFoamSheetTangent",ShaderValueType.Float3,
                [new("p",ShaderValueType.Float4),new("m",ShaderValueType.Float4),new("span",ShaderValueType.Float),new("gradient",ShaderValueType.Float)],
                "(p.xyz-m.xyz)/span+float3(0.0,gradient,0.0)");
            var tx=g.Call<ShaderFloat3>("coastalFoamSheetTangent",null,ShaderValue.From(ReadNeighbor(new(2,0))),
                ShaderValue.From(ReadNeighbor(new(-2,0))),ShaderValue.From(g.Constant(2*ContinuousCrestRecipe.NearCell.X)),ShaderValue.From(gxSum!.Value));
            var tz=g.Call<ShaderFloat3>("coastalFoamSheetTangent",null,ShaderValue.From(ReadNeighbor(new(0,1))),
                ShaderValue.From(ReadNeighbor(new(0,-1))),ShaderValue.From(g.Constant(2*ContinuousCrestRecipe.NearCell.Y)),ShaderValue.From(gzSum!.Value));
            const string crossed="cross(tz,tx)";
            Native(b,"coastalFoamSheetSmoothNormal",ShaderValueType.Float3,
                [new("tx",ShaderValueType.Float3),new("tz",ShaderValueType.Float3),new("even",ShaderValueType.Float4),new("odd",ShaderValueType.Float4)],
                Finite("tx")+"&&"+Finite("tz")+"&&"+Finite("even")+"&&"+Finite("odd")+"&&"+Finite(crossed)+"?"
                +"(dot("+crossed+","+crossed+")>1e-12?normalize("+crossed+")*(dot("+crossed+",float3(even.w,odd.xy))<0.0?-1.0:1.0):float3(even.w,odd.xy)):float3(asfloat(2143289344))");
            var smooth=g.Call<ShaderFloat3>("coastalFoamSheetSmoothNormal",null,ShaderValue.From(tx),ShaderValue.From(tz),ShaderValue.From(even),ShaderValue.From(odd));
            const string normal = "float3(even.w,odd.xy)";
            string currentValid = Finite("even") + "&&" + Finite("odd") + "&&" + Finite("clearance")
                + "&&clearance>=0.0004&&clearance<=0.030402"
                + "&&" + Finite(normal) + "&&dot(" + normal + "," + normal + ")>1e-8";
            Native(b, "coastalFoamSheetVertexPack", ShaderValueType.Float4,
                [new("node", ShaderValueType.Float4), new("even", ShaderValueType.Float4),
                    new("odd", ShaderValueType.Float4), new("rest", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("clearance", ShaderValueType.Float),new("smooth",ShaderValueType.Float3)],
                currentValid + "&&" + Finite("rest") +"&&"+Finite("smooth")+ "?"
                + "(node.z<0.5?float4(even.xyz+float3(0.0,clearance,0.0),smooth.x):"
                + "float4(smooth.yz,4.0+(rest.x+11.0)/16.0,(rest.z+1.0)/6.0)):float4(asfloat(2143289344))");
            var vertices = g.Call<ShaderFloat4>("coastalFoamSheetVertexPack", null,
                ShaderValue.From(node), ShaderValue.From(even), ShaderValue.From(odd),
                ShaderValue.From(rest), ShaderValue.From(clearance),ShaderValue.From(smooth));
            Native(b, "coastalFoamSheetHistoryPack", ShaderValueType.Float4,
                [new("node", ShaderValueType.Float4), new("even", ShaderValueType.Float4),
                    new("odd", ShaderValueType.Float4), new("clearance", ShaderValueType.Float), new("time", ShaderValueType.Float)],
                currentValid + "&&" + Finite("time") + "&&time>=0.0&&time<=86400.0?"
                + "(node.z<0.5?even:float4(even.xyz+float3(0.0,clearance,0.0),time)):float4(asfloat(2143289344))");
            var packed = g.Call<ShaderFloat4>("coastalFoamSheetHistoryPack", null,
                ShaderValue.From(node), ShaderValue.From(even), ShaderValue.From(odd),
                ShaderValue.From(clearance), ShaderValue.From(geometryTime.Expression));
            g.ReuseComputeConstantProofs();
            geometryShader = b.BuildComputePair("coastalFoamSheetGeometry", new("vertices", vertices), new("history", packed));
            c.ComputePair(GeometryPass, geometryShader, new("vertices", Vertices), new("history", combined));
            c.Resources.GeometryVertices(MeshId, Vertices, Bounds);
        }

        {
            var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
            var invocation = g.Input<ShaderFloat2>("uv");
            previousTime = b.HistoryClockUniform("coastalFoamSheetTime", 0);
            Native(b, "coastalFoamSheetPreviousTexel", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2)],
                Finite("uv") + "&&all(uv>=0.0)&&all(uv<1.0)?"
                + "floor(uv*float2(169.0,193.0))*float2(2.0,1.0)+float2(1.0,0.0):float2(asfloat(2143289344))");
            var address = g.Call<ShaderFloat2>("coastalFoamSheetPreviousTexel", null, ShaderValue.From(invocation));
            var prior = g.LoadBufferTexel(b.NumericHistory("coastalFoamSheetPrior", history), address);
            var now = g.LoadBufferTexel(b.Buffer("coastalFoamSheetCurrent", combined, TextureFilter.Nearest), address);
            // w=-1 is the one finite cold record; elapsed time is stored raw.
            // Both lanes are stored/committed by one owner after the same guard
            // and Fence. Raw equal-time Pause is accepted; the upper boundary is
            // the authored float32 oldTime+0.10, without clock subtraction.
            Native(b, "coastalFoamSheetPreviousRecord", ShaderValueType.Float4,
                [new("old", ShaderValueType.Float4), new("current", ShaderValueType.Float4), new("time", ShaderValueType.Float)],
                Finite("old") + "&&" + Finite("current") + "&&" + Finite("time")
                + "&&time>=0.0&&time<=86400.0&&current.w==time"
                + "&&(old.w==-1.0&&all(old.xyz==0.0)||old.w>=0.0&&old.w<=86400.0)?"
                + "float4(old.xyz,old.w>=0.0&&time>=old.w&&time<=old.w+0.10?1.0:-1.0):float4(asfloat(2143289344))");
            var record = g.Call<ShaderFloat4>("coastalFoamSheetPreviousRecord", null,
                ShaderValue.From(prior), ShaderValue.From(now), ShaderValue.From(previousTime.Expression));
            g.ReuseComputeConstantProofs();
            previousShader = b.Build("coastalFoamSheetPrevious", GeometryPreviousWorldAuthoring.CheckedRecord(b, record));
            c.Compute(PreviousPass, PreviousWorld, previousShader);
            c.Resources.GeometryPreviousWorld(MeshId, PreviousWorld, scene.CoastalFoamSheetObjectId);
        }
    }

    /// <summary>The existing public water Motion recipe, reading only the
    /// unchanged even water lanes. Indexed sheet/crest/child previous-world
    /// guides merge into this same output. The background GBuffer is not a
    /// second History owner. Call once instead of the stock water Motion Build.</summary>
    internal RenderStorageBuffer BuildMotion(RenderAuthoringComposer c, RenderDeferredOutputs view)
    {
        ArgumentNullException.ThrowIfNull(c); ArgumentNullException.ThrowIfNull(view);
        if (!ReferenceEquals(c, composer) || motionBuilt)
            throw new InvalidOperationException("COASTAL_FOAM_SHEET_MOTION_OWNER_OR_DUPLICATE");
        const int width = 169, height = 193;
        var attachment = view.Layout.Attachments.SingleOrDefault(a => a.Id == "surface-uv")
            ?? throw new RenderContractException("GEOMETRY_MOTION_UV_ATTACHMENT");
        if (attachment.Channel(0) != RenderGBufferChannel.SurfaceUvX || attachment.Channel(1) != RenderGBufferChannel.SurfaceUvY
            || attachment.StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float)
            throw new RenderContractException("GEOMETRY_MOTION_FULL_PRECISION_UV");
        c.Resources.RequireWorldSpaceFixedGrid(water.MeshId, water.Vertices, width, height, 1);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var screen = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var parameterRecord = g.Sample(b.Image("currentSurfaceUv", view.Attachment("surface-uv")), screen, g.Constant(0f));
        var previous = b.NumericHistory("previousVertices", history); var motion = b.Motion("sceneMotion", view.Motion);
        Native(b, "geometryMotionParameter", ShaderValueType.Float2,
            [new("value", ShaderValueType.Float4)], "value.xy");
        var uv = g.Call<ShaderFloat2>("geometryMotionParameter", null, ShaderValue.From(parameterRecord));
        var cells = g.Constant(new Vector2(width - 1, height - 1));
        Native(b, "geometryMotionCell", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2)],
            "floor(clamp(uv*cells,float2(0.0),cells-1.0))");
        var cell = g.Call<ShaderFloat2>("geometryMotionCell", null, ShaderValue.From(uv), ShaderValue.From(cells));
        Native(b, "geometryMotionFraction", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2), new("cell", ShaderValueType.Float2)],
            "clamp(uv*cells-cell,float2(0.0),float2(1.0))");
        var f = g.Call<ShaderFloat2>("geometryMotionFraction", null, ShaderValue.From(uv), ShaderValue.From(cells), ShaderValue.From(cell));
        Native(b, "geometryMotionTexel", ShaderValueType.Float2,
            [new("cell", ShaderValueType.Float2), new("f", ShaderValueType.Float2), new("corner", ShaderValueType.Float)],
            "(cell+(corner==1.0?float2(0.0,1.0):(f.x+f.y<=1.0?(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)");
        ShaderExpr<ShaderFloat4> Read(int corner) => g.LoadBufferTexel(previous, g.Call<ShaderFloat2>("geometryMotionTexel", null,
            ShaderValue.From(cell), ShaderValue.From(f), ShaderValue.From(g.Constant((float)corner))));
        Native(b, "geometryMotionWeights", ShaderValueType.Float3,
            [new("f", ShaderValueType.Float2)],
            "f.x+f.y<=1.0?float3(1.0-f.x-f.y,f.y,f.x):float3(1.0-f.y,1.0-f.x,f.x+f.y-1.0)");
        var weights = g.Call<ShaderFloat3>("geometryMotionWeights", null, ShaderValue.From(f));
        Native(b, "geometryMotionPreviousWorld", ShaderValueType.Float3,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("c", ShaderValueType.Float4), new("weights", ShaderValueType.Float3)],
            "a.xyz*weights.x+b.xyz*weights.y+c.xyz*weights.z", ShaderSemantic.WorldPosition);
        var position = g.Call<ShaderFloat3>("geometryMotionPreviousWorld", null,
            ShaderValue.From(Read(0)), ShaderValue.From(Read(1)), ShaderValue.From(Read(2)), ShaderValue.From(weights));
        var projection = RenderPreviousViewShader.Project(g, motion, position);
        var identity = RenderMotionShader.SurfaceIdentity(g, motion, screen); var rigid = RenderMotionShader.Sample(g, motion, screen);
        Native(b, "geometryMotionRecord", ShaderValueType.Float4,
            [new("identity", ShaderValueType.Float4), new("target", ShaderValueType.Float2), new("parameter", ShaderValueType.Float2),
                new("previousUv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool),
                new("rigidUv", ShaderValueType.Float2), new("rigidDepth", ShaderValueType.Float), new("rigidValid", ShaderValueType.Bool)],
            "identity.w==1.0&&all(identity.xy==target)?(all(parameter>=0.0)&&all(parameter<=1.0)?float4(previousUv,depth,valid?1.0:0.0):float4(0.0)):float4(rigidUv,rigidDepth,rigidValid?1.0:0.0)");
        var record = g.Call<ShaderFloat4>("geometryMotionRecord", null,
            ShaderValue.From(identity), ShaderValue.From(g.Constant(new Vector2(1, 0))), ShaderValue.From(uv),
            ShaderValue.From(projection.Uv), ShaderValue.From(projection.DeviceDepth), ShaderValue.From(projection.Valid),
            ShaderValue.From(rigid.PreviousUv), ShaderValue.From(rigid.PreviousDeviceDepth), ShaderValue.From(rigid.Valid));
        g.ReuseComputeConstantProofs();
        var shader = b.Build("geometryDeformationMotion", CpuDeformationMotionAuthoring.Merge(b, view, screen, motion, record));
        var output = c.Resources.StorageBuffer(MotionPass + "-motion", RenderBufferExtent.Render,
            lifetime: RenderResourceLifetime.FrameTransient);
        c.Compute(MotionPass, output, shader);
        c.Resources.StoreHistory(history, combined);
        motionBuilt = true;
        return output;
    }

    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0 || elapsed > 86400)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        yield return new("user-" + GeometryPass, geometryShader.WithParameter(geometryTime, elapsed));
        yield return new("user-" + PreviousPass, previousShader.WithParameter(previousTime, elapsed));
    }
}
