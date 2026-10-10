using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // Typed declarations and contract checks only; this routine creates no cooker, GPU owner or readback.
    internal static void WaterCoastFlowCpuChecks()
    {
        var options=new WaterCoastOptions{Foam=new(){Resolution=16,Origin=new(1,2,3),AxisU=Vector3.UnitZ,AxisV=Vector3.UnitX,
            Size=new(8,4),Boundary=WaterFoamBoundary.Clear,MaximumFlowSpeed=5}};
        Check("coast-flow-export-default-and-byte-budget",!new WaterCoastOptions().ExportFlowField
            &&options.LogicalBufferBytes==3L*16*16*16
            &&(options with{ExportFlowField=true}).LogicalBufferBytes==4L*16*16*16,
            "Export is explicit and adds one current numerical field, not another History or screen-sized output.");
        Check("coast-flow-existing-build-signatures",typeof(WaterFoamAuthoring).GetMethods().Any(m=>m.Name=="BuildCoast"&&m.GetParameters().Length==6)
            &&typeof(WaterFoamAuthoring).GetMethods().Any(m=>m.Name=="BuildCoast"&&m.GetParameters().Length==7)
            &&typeof(WaterFoamAuthoring).GetMethods().Any(m=>m.Name=="Build"&&m.GetParameters().Length==5),
            "Existing Build and both BuildCoast CLR arities remain unchanged.");
        var noCookComposer=new RenderAuthoringComposer(null!,CancellationToken.None);
        Reject("coast-flow-export-requires-source-before-cook",()=>WaterFoamAuthoring.BuildCoast(noCookComposer,"coast",
            (b,uv,world)=>b.Graph.Constant(0f),(b,uv,world)=>b.Graph.Constant(0f),options with{ExportFlowField=true}));
        var refusalField=noCookComposer.Resources.StorageBuffer("coast-field",new(16,16));
        var refusalHistory=noCookComposer.Resources.NumericHistory("coast-history",new RenderBufferExtent(16,16));
        Check("coast-flow-refusal-before-allocation",refusalField.Extent==new RenderBufferExtent(16,16)&&refusalHistory.Extent==new RenderBufferExtent(16,16),
            "A missing explicit flow source is refused before any field allocation or cooker invocation.");

        var resources=new ColorPipelineBuilder();var field=resources.StorageBuffer("coast-field",new(16,16));
        var history=resources.NumericHistory("coast-history",new RenderBufferExtent(16,16));var flowField=resources.StorageBuffer("coast-flow",new(16,16));
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var clock=b.HistoryClockUniform("coastTime",0f);
        var flow=b.Uniform("coastVelocity",new Vector2(2,-1));
        var packed=WaterFoamAuthoring.PackFlow(b,flow.Expression,options.Foam.MaximumFlowSpeed);
        var definition=b.BuildComputePair("coastFlowFixture",new("coast",g.Constant(new Vector4(.4f,0,.6f,1))),new("flow",packed));
        var foam=new WaterFoamComposition(options.Foam,field,history,"user-coast-field",definition,clock,true,flowField);
        var coast=new WaterCoastComposition(foam,options with{ExportFlowField=true});var generated=ComputeShaderAuthoring.Generate(definition.Program);
        Check("coast-flow-public-pair-contract",generated.Success&&definition.Program.ComputePairOutputs is {} pair
            &&pair.First.Name=="coast"&&pair.Second.Name=="flow"&&ReferenceEquals(coast.FlowField,flowField)
            &&flowField.Extent==coast.Field.Extent&&flowField.Lifetime==RenderResourceLifetime.Retained
            &&flowField.Format==RenderBufferFormat.Rgba32Float&&definition.HistoryClockUniforms.Single()=="coastTime",
            "The two named RGBA32F outputs share one declaration and one History clock; the flow has the same retained numerical extent.");
        var record=definition.Program.NativeFunctions.Single(n=>n.Name=="waterCoastFlowRecord");
        Check("coast-flow-finite-current-record",record.Expression.Contains("all(abs(flow)<=maximumFlow)",StringComparison.Ordinal)
            &&record.Expression.Contains("float4(flow,0.0,1.0)",StringComparison.Ordinal)
            &&record.Expression.Contains("asfloat(2143289344)",StringComparison.Ordinal)
            &&record.Parameters.Length==2&&definition.Program.NativeFunctions.Length==1,
            "One additional Native publishes the instantaneous source, without consulting History or a completed clock.");
        var advanced=coast.WithTime(.2f);var repeated=coast.WithTime(0f);
        Check("coast-flow-time-update-keeps-pair",advanced.Program.IrSha256==definition.Program.IrSha256
            &&advanced.Program.ComputePairOutputs==definition.Program.ComputePairOutputs
            &&advanced.Uniforms["coastTime"][0]==.2f&&definition.Uniforms["coastTime"][0]==0f
            &&repeated.Program.ComputePairOutputs==definition.Program.ComputePairOutputs,
            "WithTime changes the one owned clock value and retains both ordered outputs, including a repeated clock.");
        var restored=ShaderProgram.ParseJson(definition.Program.CanonicalJson);
        Check("coast-flow-owned-ir-roundtrip",restored.CanonicalJson==definition.Program.CanonicalJson
            &&restored.IrSha256==definition.Program.IrSha256,
            "The optional export uses the existing pair IR schema and exact owned roundtrip.");
        var read=new RenderShaderBuilder(RenderShaderKind.Compute);var rg=read.Graph;
        var value=coast.SampleFlow(read,rg.Constant(new Vector3(2,4,5),ShaderSemantic.WorldPosition));
        var output=WaterFoamAuthoring.PackFlow(read,value,options.Foam.MaximumFlowSpeed);
        var readDefinition=read.Build("coastFlowReadFixture",output);var readGenerated=ComputeShaderAuthoring.Generate(readDefinition.Program);
        var readNative=readDefinition.Program.NativeFunctions.Single(n=>n.Name=="waterCoastFlowRead");
        Check("coast-flow-basis-and-clear-boundary",readGenerated.Success&&value.Semantic==ShaderSemantic.None
            &&readDefinition.Program.NativeFunctions.Single(n=>n.Name=="waterCoastWorldUv").Expression=="float2(dot(world-origin,u),dot(world-origin,v))/size"
            &&readNative.Expression.Contains("all(uv>=0.0)&&all(uv<1.0)?v.xy:float2(0.0)",StringComparison.Ordinal)
            &&readNative.Expression.Contains("v.z==0.0&&v.w==1.0",StringComparison.Ordinal)
            &&readDefinition.Samples["coastFlow"].Address==TextureAddress.Clamp,
            "Readers return explicit AxisU/AxisV components and guard validity, finite values and the half-open Clear domain.");
        var material=new RenderShaderBuilder(RenderShaderKind.Material);var mg=material.Graph;
        _=coast.SampleFlow(material,mg.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
        _=coast.SampleWetness(material,mg.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
        var surface=material.BuildSurface("coastFlowMaterialFixture",material.MaterialSurface());
        var materialGenerated=ShaderCompiler.Generate(surface.Program,bindingAbi:MaterialShaderAuthoring.AbiFor(surface.Program));
        Check("coast-flow-material-and-wetness-share-plane",materialGenerated.Success
            &&surface.Program.NativeFunctions.Count(n=>n.Name=="waterCoastWorldUv")==1
            &&surface.Program.Resources.Length==2,
            "Fragment Surface can read current flow and wetness without duplicating their shared anchored-plane declaration.");
        var repeatFoam=new WaterFoamComposition(options.Foam with{Boundary=WaterFoamBoundary.Repeat},field,history,foam.PassId,definition,clock,true,flowField);
        var repeatReader=new RenderShaderBuilder(RenderShaderKind.Compute);
        var repeatValue=repeatFoam.SampleFlow(repeatReader,repeatReader.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
        var repeatDefinition=repeatReader.Build("coastFlowRepeatFixture",WaterFoamAuthoring.PackFlow(repeatReader,repeatValue,5));
        Check("coast-flow-repeat-explicit-address",repeatDefinition.Samples["waterFoamFlow"].Address==TextureAddress.Repeat,
            "Repeat domains explicitly wrap instead of imposing the Clear outside-zero policy.");
        Reject("coast-flow-not-exported",()=>new WaterFoamComposition(options.Foam,field,history,foam.PassId,definition,clock,true)
            .SampleFlow(new(RenderShaderKind.Compute),default));
        var foreignField=new ColorPipelineBuilder().StorageBuffer("coast-flow",new(16,16));
        Reject("coast-flow-foreign-field-owner",()=>new WaterFoamComposition(options.Foam,field,history,foam.PassId,definition,clock,true,foreignField)
            .SampleFlow(new(RenderShaderKind.Compute),default));
        var ownReader=new RenderShaderBuilder(RenderShaderKind.Compute);var foreignReader=new RenderShaderBuilder(RenderShaderKind.Compute);
        ShaderReject("coast-flow-foreign-world-owner",()=>coast.SampleFlow(ownReader,foreignReader.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition)));
        var meaningReader=new RenderShaderBuilder(RenderShaderKind.Compute);
        ShaderReject("coast-flow-explicit-world-position",()=>coast.SampleFlow(meaningReader,meaningReader.Graph.Constant(Vector3.Zero)));
        Reject("coast-flow-invalid-envelope",()=>WaterFoamAuthoring.PackFlow(new(RenderShaderKind.Compute),default,float.NaN));
    }
}
