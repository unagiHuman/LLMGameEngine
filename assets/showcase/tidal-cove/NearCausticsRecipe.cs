using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    internal static readonly Vector2 NearCausticOrigin=new(-7,-10), NearCausticSize=new(8);
    internal static float NearCausticBlendWidthFor(Vector3 sun,bool reference)
    {
        var flat=WaterForwardCausticsAuthoring.Evaluate(new(0,1,0),Vector3.UnitY,sun,_=>0,
            new(){Origin=CausticOrigin,Size=CausticSize,MaximumRayDistance=4});
        var worldOffset=new Vector2(flat.RefractedDirection.X,flat.RefractedDirection.Z)/MathF.Max(-flat.RefractedDirection.Y,.01f)*(reference?1.55f:.75f);
        return MathF.Max(MathF.Abs(worldOffset.X),MathF.Abs(worldOffset.Y))+17*NearCausticSize.X/CausticResolution;
    }
    private static ShaderExpr<ShaderFloat3> SampleCausticTiledRipple(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point,ShaderExpr<ShaderFloat> clock,ShaderGridSplatTileContext tile)
    {
        var g=b.Graph;bool legacy=ReadFineWaveQuality()==TidalCoveFineWaveQuality.Legacy;
        ShaderNativeParameter[] parameters=[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("time",ShaderValueType.Float),
            new("wave",ShaderValueType.Float4),new("footprint",ShaderValueType.Float)];
        if(!legacy)parameters=[..parameters,new("phaseOffset",ShaderValueType.Float)];
        Native(g,"tidalRippleHeightGradient",ShaderValueType.Float3,ShaderSemantic.None,parameters,
            (legacy?LegacyRippleCode:RippleCode).HeightGradient,[ShaderStage.Compute,ShaderStage.Fragment]);
        var packed=g.Constant(Vector3.Zero);
        var footprint=g.Multiply(g.Pow(tile.WorldCellArea,g.Constant(.5f)),g.Constant(1/MathF.Sqrt(12)));
        var spectrum=ActiveRippleSpectrum;
        for(int i=0;i<spectrum.Length;i++)
        {
            var coarse=spectrum[i];var near=coarse;
            if(MathF.Abs(coarse.X)*RippleCausticNyquistMargin>MathF.PI*CausticResolution/CausticSize.X||MathF.Abs(coarse.Y)*RippleCausticNyquistMargin>MathF.PI*CausticResolution/CausticSize.Y)coarse.W=0;
            if(MathF.Abs(near.X)*RippleCausticNyquistMargin>MathF.PI*CausticResolution/NearCausticSize.X||MathF.Abs(near.Y)*RippleCausticNyquistMargin>MathF.PI*CausticResolution/NearCausticSize.Y)near.W=0;
            var wave=g.Select(tile.IsNear,g.Constant(near),g.Constant(coarse));
            ShaderValue[] arguments=[ShaderValue.From(point),ShaderValue.From(clock),ShaderValue.From(wave),ShaderValue.From(footprint)];
            if(!legacy)arguments=[..arguments,ShaderValue.From(g.Constant(RipplePhases[i]))];
            packed=g.Add(packed,g.Call<ShaderFloat3>("tidalRippleHeightGradient",null,arguments));
        }
        return packed;
    }
    private GridTiledComposition BuildNearCaustics(RenderAuthoringComposer c, OceanGeometryComposition geometry)
    {
        var sun=scene.Sky.Model.Parameters.SunDirection;
        var flat=WaterForwardCausticsAuthoring.Evaluate(new(0,1,0),Vector3.UnitY,sun,_=>0,
            new(){Origin=CausticOrigin,Size=CausticSize,MaximumRayDistance=4});
        // Centre the declared [0, 1.5m] shallow source band. A 1m reference already
        // exceeds the 1m residual envelope at the dry edge under the low Beach Sun.
        bool reference=scene.ReferenceView==TidalCoveReferenceView.Clearwater;
        // The reference camera targets 1.6m terrain depth, outside the ordinary shallow band.
        // Declare a limited deeper band and re-centre its nominal ray; do not enlarge the guard.
        float nominalDepth=reference?1.55f:.75f;
        var offset=new Vector2(flat.RefractedDirection.X,flat.RefractedDirection.Z)/MathF.Max(-flat.RefractedDirection.Y,.01f)*nominalDepth/CausticSize;
        var tile=new GridSplatTileOptions { Width=CausticResolution,Height=CausticResolution,
            Origin=CausticOrigin,Size=CausticSize,NominalOffsetUv=offset,MaximumResidualCells=8,
            MaximumMass=1,Filter=GridSplatFilter.NormalizedQuadratic };
        var options=new GridTiledOptions { Coarse=tile,
            Near=tile with { Origin=NearCausticOrigin,Size=NearCausticSize,
                NominalOffsetUv=offset*CausticSize/NearCausticSize,MaximumResidualCells=16 },
            NearBlendWidth=NearCausticBlendWidthFor(sun,reference),MappingLifetime=RenderResourceLifetime.Retained,DensityFormat=RenderBufferFormat.Rgba32Float };
        return GridSplatAuthoring.BuildTiled(c,"tidal-caustics",(b,tileContext)=>
        {
            var uv=tileContext.SourceUv;
            var g=b.Graph;g.OutlineComputeValidation();g.ReuseComputeConstantProofs();
            Native(g,"tidalCausticSource",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
                [new("uv",ShaderValueType.Float2),new("origin",ShaderValueType.Float2),new("size",ShaderValueType.Float2)],
                "float3(origin.x+uv.x*size.x,0.0,origin.y+uv.y*size.y)",[ShaderStage.Compute]);
            var rest=g.Call<ShaderFloat3>("tidalCausticSource",null,ShaderValue.From(uv),ShaderValue.From(tileContext.WorldOrigin),ShaderValue.From(tileContext.WorldSize));
            var (point,normal)=CausticSourceSurface(b,geometry,rest,(p,clock)=>SampleCausticTiledRipple(b,p,clock,tileContext));
            WaterCausticsReceiverHeight receiver=UsesWideSeabed?MemoizeCausticReceiver(b):SeabedHeight;var projected=WaterForwardCausticsAuthoring.ProjectToHeightfield(b,point,normal,g.Constant(sun,ShaderSemantic.WorldDirection),
                receiver,new(){Origin=CausticOrigin,Size=CausticSize,MaximumRayDistance=4,MarchSteps=4,RefinementSteps=6});
            // A declared shallow source band bounds ray displacement. Misses and excluded depths deposit no mass.
            Native(g,"tidalCausticActive",ShaderValueType.Bool,ShaderSemantic.None,
                [new("hit",ShaderValueType.Bool),new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("h",ShaderValueType.Float)],
                reference?"hit&&p.y-h>=0.9&&p.y-h<=2.2":"hit&&p.y-h>0.0&&p.y-h<=1.5",[ShaderStage.Compute]);
            var active=g.Call<ShaderBool>("tidalCausticActive",null,ShaderValue.From(projected.Hit),ShaderValue.From(point),ShaderValue.From(receiver(b,point)));if(UsesWideSeabed&&CausticNativeFunctionCalls)g.OutlineComputeNativeFunctions("terrainHeightDecode","terrainHeightAtlasTapUv","terrainHeightTriangle");
            var receiverWorldUv=g.Add(g.Constant(CausticOrigin),g.Multiply(projected.TargetUv,g.Constant(CausticSize)));
            var localTarget=g.Divide(g.Subtract(receiverWorldUv,tileContext.WorldOrigin),tileContext.WorldSize);
            return new(g.Select(active,localTarget,g.Add(uv,tileContext.NominalOffsetUv)),g.Constant(1f),active);
        },options);
    }

}
