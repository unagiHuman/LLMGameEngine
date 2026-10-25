using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var checks = new List<string>(); string? failure = null;
void Check(bool success, string name) { if (!success) throw new Exception(name); checks.Add(name); }
void Reject(string code, Action action)
{
    try { action(); }
    catch (RenderContractException error) when (error.Code == code) { checks.Add(code); return; }
    throw new Exception("Expected " + code);
}
(RenderShaderBuilder Builder, OceanSurfaceData Data, OceanSurfaceQuery Query) Fixture(bool wrap)
{
    var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
    var source = new ShaderSourceSpan("<fixed-surface-contract>");
    var uv = g.Constant(new Vector2(.25f,.5f), source: source);
    var position = g.Constant(new Vector3(2,.5f,3), ShaderSemantic.WorldPosition, source);
    var tx = g.Constant(new Vector3(1,.1f,0), source: source);
    var tz = g.Constant(new Vector3(0,.2f,1), source: source);
    var rate = g.Constant(new Vector3(.1f,.25f,.2f), source: source);
    var temporal = new OceanSurfaceTemporalExpressions(new(position,tx,tz),rate);
    var zero = g.Constant(0f,source:source); var one = g.Constant(1f,source:source);
    var slope = g.Constant(new Vector2(.1f,.2f),source:source);
    var flow = g.Constant(new Vector2(0,1),source:source);
    var signal = g.Constant(new Vector4(.5f,.4f,1,1),source:source);
    var contact = new ShaderCoastalRunupSample(signal,one,slope,one,flow,one,one);
    var ground = new ShaderWorldTerrainHeightSample(zero,g.Constant(Vector3.Zero,source:source));
    var material = new ShaderWaterFoamMaterialSample(one,zero,uv);
    var query = OceanSurfaceQuery.GridUv(uv);
    var data = OceanSurfaceData.FromTemporal(b,"test-surface",query,temporal);
    if (wrap) data=data.WithAuthoredContact(b,contact,ground).WithFoamMaterial(b,material);
    return (b,data,query);
}
try
{
    var plain=Fixture(false); var wrapped=Fixture(true);
    ShaderProgram Build(RenderShaderBuilder builder,OceanSurfaceData surface)
    {
        var g=builder.Graph;var source=new ShaderSourceSpan("<fixed-output>");
        return g.Build("surfaceDataMain",g.Scale(g.Constant(Vector4.One,source:source),
            g.Dot(surface.Position,g.Constant(Vector3.UnitY,source:source),source),source));
    }
    var plainResult=Build(plain.Builder,plain.Data);var wrappedResult=Build(wrapped.Builder,wrapped.Data);
    Check(plainResult.CanonicalJson==wrappedResult.CanonicalJson,"aggregate creates no IR nodes/functions/resources; canonical output unchanged");
    var data=wrapped.Data; var b=wrapped.Builder;
    Check(data.RequireTemporal(b).ParameterTimeDerivative.NodeId==plain.Data.RequireTemporal(plain.Builder).ParameterTimeDerivative.NodeId,"exact parameter derivative retained without renaming velocity");
    Check(data.RequireParametric(b).TangentX.NodeId==wrappedResult.Nodes.Single(n=>n.Values.SequenceEqual(new float[]{1,.1f,0})).Id,"deformation basis retains actual expression");
    Check(data.RequireAuthoredContact(b).Water.Flow.NodeId==wrappedResult.Nodes.Single(n=>n.Values.SequenceEqual(new float[]{0,1})).Id,"foam advection reads existing authored contact");
    Check(data.RequireFoamMaterial(b).MaterialCoordinate.NodeId==data.Query!.NodeId,"explicit attachment retains existing material coordinates without sampling");
    Check((data.Inspect().Channels&OceanSurfaceDataChannels.ParameterTimeDerivative)!=0&&data.Inspect().QuerySpace==OceanSurfaceQuerySpace.GridUv,"inspection exposes availability and query domain");
    Reject("OCEAN_DATA_RENDERED_UNAVAILABLE",()=>data.RequireRendered(b));
    Reject("OCEAN_DATA_SHADING_UNAVAILABLE",()=>data.RequireOpticalShading(b));
    Reject("OCEAN_DATA_CONTACT_UNAVAILABLE",()=>plain.Data.RequireAuthoredContact(plain.Builder));
    Reject("OCEAN_DATA_OWNER",()=>data.RequireTemporal(new(RenderShaderKind.Compute)));
    var other=Fixture(false);
    Reject("OCEAN_DATA_QUERY_OWNER",()=>OceanSurfaceData.FromParametric(other.Builder,"test",wrapped.Query,other.Data.RequireParametric(other.Builder)));
    Reject("OCEAN_DATA_EXPRESSION_OWNER",()=>data.WithFoamMaterial(b,new(other.Builder.Graph.Constant(1f),other.Builder.Graph.Constant(1f),other.Builder.Graph.Constant(Vector2.Zero))));
    var fresh=Fixture(false);
    Check(fresh.Query.RequireGridUv(fresh.Builder).NodeId==fresh.Query.NodeId,"public recipe can read its typed query without adding nodes");
    Reject("OCEAN_DATA_QUERY_SPACE",()=>fresh.Query.RequireWorldRest(fresh.Builder));
    var spatial=OceanSurfaceData.FromParametric(fresh.Builder,"spatial",fresh.Query,fresh.Data.RequireParametric(fresh.Builder));
    Reject("OCEAN_DATA_TEMPORAL_UNAVAILABLE",()=>spatial.RequireTemporal(fresh.Builder));
    Reject("OCEAN_DATA_ID",()=>OceanSurfaceData.FromParametric(fresh.Builder,"../bad",fresh.Query,fresh.Data.RequireParametric(fresh.Builder)));
    var recipe=new OceanSurfaceDataRecipe((shader,query)=>OceanSurfaceData.FromTemporal(shader,"replacement",query,fresh.Data.RequireTemporal(shader)));
    Check(recipe.Sample(fresh.Builder,fresh.Query).RequireTemporal(fresh.Builder).Surface.Position.NodeId==fresh.Data.Position.NodeId,"public recipe exchanges ordinary C# factory and preserves owned fields");
    Reject("OCEAN_DATA_RECIPE_QUERY",()=>new OceanSurfaceDataRecipe((shader,query)=>fresh.Data).Sample(fresh.Builder,OceanSurfaceQuery.GridUv(fresh.Builder.Graph.Constant(Vector2.Zero))));
    Reject("OCEAN_DATA_QUERY_SEMANTIC",()=>OceanSurfaceData.FromParametric(fresh.Builder,"test",OceanSurfaceQuery.WorldRest(fresh.Builder.Graph.Constant(Vector3.Zero)),fresh.Data.RequireParametric(fresh.Builder)));
    var rasterBuilder=new RenderShaderBuilder(RenderShaderKind.Compute);var rg=rasterBuilder.Graph;
    var firstPipeline=new ColorPipelineBuilder();var secondPipeline=new ColorPipelineBuilder();
    var firstView=new RenderForwardOutputs(firstPipeline.SceneColor,firstPipeline.SceneDepth);
    var secondView=new RenderForwardOutputs(secondPipeline.SceneColor,secondPipeline.SceneDepth);
    var pixel=rg.Constant(new Vector2(.5f));
    var depth=rg.SampleDepth(rasterBuilder.Depth("sourceDepth",firstView.Depth),pixel);
    var position=RenderViewShader.Reconstruct(rg,pixel,depth).WorldPosition;
    var normal=rg.SampleNormal(rasterBuilder.Normal("sourceNormal",firstView.Normal),pixel);
    Check(OceanSurfaceData.FromRaster(rasterBuilder,"raster",firstView,position,normal).RequireRendered(rasterBuilder).Position.NodeId==position.NodeId,
        "raster contract retains actual already-bound View dependencies");
    Reject("OCEAN_DATA_VIEW_DEPENDENCY",()=>OceanSurfaceData.FromRaster(rasterBuilder,"wrong-view",secondView,position,normal));
}
catch(Exception error) { failure=error.ToString(); }
using(var stream=File.Create(args[0])) using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject(); w.WriteString("status",failure is null?"passed":"failed");w.WriteString("scope","Focused CPU public surface-data contract. No GPU execution, fluid velocity, full ocean quality or complete target acceptance.");
    w.WriteString("failure",failure);w.WriteStartArray("checks");foreach(var c in checks)w.WriteStringValue(c);w.WriteEndArray();w.WriteNumber("checkCount",checks.Count);w.WriteEndObject();
}
Console.WriteLine($"OceanSurfaceData: {checks.Count} checks, {(failure is null?"passed":"failed")}");
if(failure is not null)Console.Error.WriteLine(failure);
return failure is null?0:1;
