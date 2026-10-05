using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Public coordinate contracts and source/CPU checks. Actual GPU images are checked by the caller.</summary>
internal static class RenderViewCoordinateApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail){checks.Add(new("view-coordinate-api-"+name,passed,detail));if(!passed)throw new RenderContractException("VIEW_COORDINATE_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {try{action();}catch(ShaderBuildException e){Check(name,e.Diagnostic.Code==code,e.Message);return;}catch(RenderContractException e){Check(name,e.Code==code,e.Message);return;}Check(name,false,"An invalid coordinate operation was accepted.");}
        var camera=RenderViewInputs.Create(ForwardCamera.Patch);
        var sample=camera.Sample(new(.625f,.25f),.4f);var projected=camera.Project(sample.WorldPosition);
        Check("identity-roundtrip",sample.SurfaceValid&&projected.Valid&&Vector2.Distance(projected.Uv,new(.625f,.25f))<1e-6f&&MathF.Abs(projected.DeviceDepth-.4f)<1e-6f,"Row-vector identity reconstruction and projection use Vulkan depth and the existing Y convention.");
        var perspective=RenderViewInputs.Create(ForwardCamera.Create(new(2,3,5),Vector3.Zero,new(5,9,4),Vector3.Zero));
        var p=perspective.Sample(new(.23f,.61f),.8f);var q=perspective.Project(p.WorldPosition);
        Check("perspective-roundtrip",p.SurfaceValid&&q.Valid&&Vector2.Distance(q.Uv,new(.23f,.61f))<.00003f&&MathF.Abs(q.DeviceDepth-.8f)<.00003f,"Perspective inverse VP and original VP are owned together.");
        Check("background",!camera.Sample(new(.5f),1).SurfaceValid&&camera.Sample(new(.5f),1).WorldPosition==Vector3.Zero,"Device depth 1 retains the clear/background convention.");
        Check("unclamped-reconstruction",camera.Sample(new(2,.5f),.4f).WorldPosition.X==3,"Explicit finite UV is not silently clamped during mathematical reconstruction.");
        Check("offscreen-invalid",!camera.Project(new(3,0,.4f)).Valid&&camera.Project(new(3,0,.4f)).Uv==Vector2.Zero,"Finite offscreen points are invalid and zero, not NaN candidates.");
        Check("behind-invalid",!camera.Project(camera.Eye-camera.Forward).Valid&&!perspective.Project(perspective.Eye-perspective.Forward).Valid,"Behind-camera positions are invalid in both projection modes.");
        Check("depth-range",!camera.Project(new(0,0,1)).Valid&&!camera.Project(new(0,0,-.1f)).Valid,"Projected depth belongs to [0,1); the clear depth is not a visible surface.");
        Check("texel-centers",Vector2.Distance(RenderViewInputs.TexelUv(new(.37f,.68f),7,5),new(2.5f/7,3.5f/5))<1e-7f&&Vector2.Distance(RenderViewInputs.TexelUv(new(-1,2),7,5),new(.5f/7,4.5f/5))<1e-7f,"Nearest/clamp coordinates and center reconstruction use the same Depth texel.");
        Check("incident-projection-mode",camera.IncidentDirection(new(.7f,.1f,.4f))==camera.Forward&&Vector3.Distance(perspective.IncidentDirection(p.WorldPosition),Vector3.Normalize(p.WorldPosition-perspective.Eye))<1e-6f&&perspective.IncidentDirection(perspective.Eye)==Vector3.Zero,"Orthographic incidence stays parallel; perspective incidence is Eye to surface with a safe zero ray.");
        var oldData=Enumerable.Repeat(123f,48).ToArray();camera.Write(oldData);
        Check("legacy-layout",RenderViewInputs.FloatCount==24&&oldData[19]==0&&oldData[23]==0&&oldData[24]==123,"Existing View write still owns exactly 24 floats with old padding values.");
        camera.WriteCoordinates(oldData,7,5);
        Check("coordinate-layout",oldData[19]==7&&oldData[23]==5&&oldData[24]==1&&oldData[29]==1&&oldData[34]==1&&oldData[39]==1&&oldData[40]==1&&oldData[41]==0&&oldData[43]==0&&oldData[44]==123,"The new 44-float ABI appends original VP and projection mode, and does not write caller storage beyond its contract.");
        Reject("nonfinite-sample","COLOR_VIEW_SAMPLE",()=>camera.Sample(new(float.NaN,0),.5f));
        Reject("nonfinite-project","COLOR_VIEW_PROJECT",()=>camera.Project(new(float.PositiveInfinity,0,0)));
        Reject("invalid-extent","COLOR_VIEW_EXTENT",()=>RenderViewInputs.TexelUv(Vector2.Zero,0,5));
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var depth=g.Uniform<ShaderFloat>("sampleDepth");var reconstructed=RenderViewShader.Reconstruct(g,uv,depth);
        var factor=g.Dot(reconstructed.WorldPosition,g.Constant(Vector3.UnitX,ShaderSemantic.WorldPosition));
        var program=g.Build("coordinateColor",g.Scale(g.Constant(Vector4.One,ShaderSemantic.LinearColor),g.Select(reconstructed.Valid,factor,g.Constant(0f))));
        var generated=ColorShaderAuthoring.Generate(program);var source=ColorShaderAuthoring.Wrap(program,generated);
        Check("new-ir-abi",program.IrSchemaVersion==9&&ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256&&generated.Success&&generated.Manifest!.BindingAbi==ColorShaderAuthoring.CoordinateBindingAbi&&RenderViewInputs.RequiredUniformFloatCount(program)==44,"Coordinate declarations carry their schema and ABI and roundtrip without Camera runtime values.");
        Check("new-source-guards",source.Contains("_engineViewReconstruct",StringComparison.Ordinal)&&source.Contains("_engineViewInvalid",StringComparison.Ordinal)&&source.Contains("uniformValues[40]",StringComparison.Ordinal),"Runtime matrix data follows numeric uniforms and generated helpers preserve finite/w guards.");
        var sharedGraph=new ShaderGraphBuilder();var sharedUv=sharedGraph.Input<ShaderFloat2>("uv");var sharedDepth=sharedGraph.Uniform<ShaderFloat>("deviceDepth");
        var firstSurface=RenderViewShader.Reconstruct(sharedGraph,sharedUv,sharedDepth);var repeatedSurface=RenderViewShader.Reconstruct(sharedGraph,sharedUv,sharedDepth);
        var firstProjection=RenderViewShader.Project(sharedGraph,firstSurface.WorldPosition);var repeatedProjection=RenderViewShader.Project(sharedGraph,firstSurface.WorldPosition);
        var sharedProgram=sharedGraph.Build("sharedCoordinates",sharedGraph.Scale(sharedGraph.Constant(Vector4.One,ShaderSemantic.LinearColor),sharedGraph.Add(repeatedSurface.ViewDepth,repeatedProjection.DeviceDepth)));
        var sharedGenerated=ColorShaderAuthoring.Generate(sharedProgram);
        Check("shared-coordinate-lowering",sharedGenerated.Success&&sharedGenerated.GeneratedSource.Split("_engineViewReconstruct(_engineN",StringSplitOptions.None).Length==2&&sharedGenerated.GeneratedSource.Split("_engineViewProject(_engineN",StringSplitOptions.None).Length==2&&sharedGenerated.GeneratedSource.StartsWith("// Generated Shader IR schema 9.",StringComparison.Ordinal),"Identical input nodes use one guarded multi-result reconstruction and projection instead of repeating matrix work per output.");
        Check("shared-source-map",sharedProgram.Nodes.All(n=>sharedGenerated.SourceMap.Any(m=>m.NodeId==n.Id))&&sharedGenerated.SourceMap.Any(m=>m.GeneratedLineEnd>m.GeneratedLineStart),"Every original node retains provenance, including first-call declarations and the shared helper call.");
        var values=new Dictionary<string,Vector4>{{"uv",new(.625f,.25f,0,0)},{"sampleDepth",new(.4f,0,0,0)}};
        Check("explicit-cpu-view",Vector4.Distance(ShaderEvaluator.Evaluate(program,values,camera,7,5),new(.25f))<1e-6f,"CPU interpretation receives the current immutable View explicitly.");
        Reject("cpu-view-missing","SHADER_REFERENCE_VIEW",()=>ShaderEvaluator.Evaluate(program,values));
        var old=ColorShaderAuthoring.DistanceFog();
        Check("old-view-abi",old.IrSchemaVersion==1&&ColorShaderAuthoring.AbiFor(old)==ColorShaderAuthoring.ViewBindingAbi&&RenderViewInputs.RequiredUniformFloatCount(old)==24,"Current-pixel View shaders retain their original ABI and schema.");
        var computeGraph=new ShaderGraphBuilder();var computeUv=computeGraph.Input<ShaderFloat2>("uv");var computeSample=RenderViewShader.Reconstruct(computeGraph,computeUv,computeGraph.Constant(.4f));
        var compute=computeGraph.Build("coordinateCompute",computeGraph.Compose(computeGraph.Broadcast(computeSample.ViewDepth),computeGraph.Constant(1f)));
        var computeGenerated=ComputeShaderAuthoring.Generate(compute);
        Check("numerical-compute",computeGenerated.Success&&computeGenerated.Manifest!.BindingAbi==ComputeShaderAuthoring.ViewBindingAbi&&ComputeShaderAuthoring.Wrap(compute,computeGenerated).Contains("_engineViewInvalid||",StringComparison.Ordinal)&&computeGenerated.GeneratedSource.Contains("_engineComputeCheck(_engineViewGroup",StringComparison.Ordinal),"Numerical Compute shares the same typed View operations, shared lowering and per-numeric-node candidate guards.");
        var foreign=new ShaderGraphBuilder();
        Reject("foreign-uv","SHADER_GRAPH_OWNER",()=>RenderViewShader.TexelUv(foreign,uv));
        Reject("position-meaning","SHADER_TYPE_MISMATCH",()=>RenderViewShader.Project(foreign,foreign.Constant(Vector3.Zero)));
        var postGraph=new ShaderGraphBuilder();var postEye=RenderViewShader.Eye(postGraph);var post=postGraph.Build("wrongPost",postGraph.Compose(postGraph.Constant(Vector3.One,ShaderSemantic.SrgbColor),postGraph.Constant(1f)));
        Reject("post-rejected","POST_VIEW_COORDINATE_UNSUPPORTED",()=>PostShaderAuthoring.Validate(post));
        var vertexGraph=new ShaderGraphBuilder();_ =RenderViewShader.Eye(vertexGraph);
        Reject("vertex-rejected","SHADER_VIEW_STAGE",()=>vertexGraph.Build("wrongVertex",vertexGraph.Constant(Vector4.One),ShaderStage.Vertex));
        var materialGraph=new ShaderGraphBuilder();_ =RenderViewShader.Eye(materialGraph);
        Reject("material-rejected","SHADER_VIEW_STAGE",()=>materialGraph.BuildSurface("wrongSurface",new(materialGraph.Constant(Vector4.One,ShaderSemantic.LinearColor),materialGraph.Constant(0f),materialGraph.Constant(.4f),materialGraph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),materialGraph.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal))));
        Reject("schema-downgrade","SHADER_SCHEMA_UNSUPPORTED",()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":9","\"schemaVersion\":1",StringComparison.Ordinal)));
        return checks.ToArray();
    }
}
