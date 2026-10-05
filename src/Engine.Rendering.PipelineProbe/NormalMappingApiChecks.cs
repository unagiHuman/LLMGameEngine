using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU contracts and source generation only; Native normal-map numeric results are verified by the caller on the GPU.</summary>
internal static class NormalMappingApiChecks
{
    private static ShaderMaterialSurface Surface(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> normal)=>new(
        graph.Constant(Vector4.One,ShaderSemantic.LinearColor),graph.Constant(0f),graph.Constant(.4f),
        graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),normal);
    internal static PipelineCheck[] Run()
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail){checks.Add(new("normal-map-api-"+name,passed,detail));if(!passed)throw new RenderContractException("NORMAL_MAP_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {
            try{action();}catch(ShaderBuildException error){Check(name,error.Diagnostic.Code==code,error.Message);return;}
            catch(RenderContractException error){Check(name,error.Code==code,error.Message);return;}Check(name,false,"An invalid graph operation was accepted.");
        }
        Check("old-semantic-values",(int)ShaderSemantic.WorldNormal==5&&(int)ShaderSemantic.ViewNormal==6&&(int)ShaderSemantic.WorldDirection==7&&(int)ShaderSemantic.TangentNormal==8,"New coordinate meanings are appended; previous enum values remain unchanged.");
        var graph=new ShaderGraphBuilder();var data=graph.Input<ShaderFloat4>("sampledData");var strength=graph.Uniform<ShaderFloat>("normalStrength");var geometric=graph.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var decoded=MaterialNormalMapping.Decode(graph,data,strength);var decodedAgain=MaterialNormalMapping.Decode(graph,data,strength);
        var world=MaterialNormalMapping.ToWorld(graph,decoded,geometric);var worldAgain=MaterialNormalMapping.ToWorld(graph,decodedAgain);
        Check("typed-result",decoded.Type==ShaderValueType.Float3&&decoded.Semantic==ShaderSemantic.TangentNormal&&world.Type==ShaderValueType.Float3&&world.Semantic==ShaderSemantic.WorldNormal,"Decode and transformation keep tangent/world coordinates distinct.");
        var material=graph.BuildSurface("normalMapped",Surface(graph,graph.Lerp(world,worldAgain,graph.Constant(.5f))));
        Check("shared-declarations",material.NativeFunctions.Length==2&&material.Parameters.Count(p=>p.Name=="worldNormal")==1&&material.Parameters.Count(p=>p.Name=="worldTangent")==1&&material.Parameters.Count(p=>p.Name=="worldBitangent")==1,"Repeated helper calls do not register duplicate functions or built-in inputs.");
        Check("frame-meanings",material.Parameters.Where(p=>p.Name is "worldTangent" or "worldBitangent").All(p=>p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldDirection),"Tangent and bitangent directions are world-space vectors rather than normals or colors.");
        Check("fragment-only",material.NativeFunctions.All(f=>f.Stages.SequenceEqual(new[]{ShaderStage.Fragment})),"Normal-map helpers explicitly permit only opaque Fragment use.");
        var generated=ShaderCompiler.Generate(material,bindingAbi:MaterialShaderAuthoring.SurfaceBindingAbi);
        Check("function-generation",generated.Success,"The pure reusable helper declarations generate with the existing Surface ABI.");
        Check("helper-provenance",generated.SourceMap.Any(s=>s.Source.File.EndsWith("MaterialNormalMapping.cs",StringComparison.Ordinal)&&s.Source.Symbol=="MaterialNormalMapping.Decode")&&generated.SourceMap.Any(s=>s.Source.Symbol=="MaterialNormalMapping.ToWorld"),"Compiler diagnostics retain the public helper source as well as call-node provenance.");
        Check("old-ir-shape",material.IrSchemaVersion==4&&ShaderProgram.ParseJson(material.CanonicalJson).IrSha256==material.IrSha256,"Typed helper functions reuse the existing resource-free Surface IR schema.");
        var decodeFunction=material.NativeFunctions.Single(f=>f.ReturnSemantic==ShaderSemantic.TangentNormal);
        Check("positive-y-strength",decodeFunction.Expression.Contains("(data.xy*2.0-1.0)*strength",StringComparison.Ordinal)&&decodeFunction.Expression.Contains("data.z*2.0-1.0",StringComparison.Ordinal),"RGB is decoded without color transforms, positive tangent Y is retained, and strength scales xy only.");
        Check("finite-zero-guards",material.NativeFunctions.All(f=>f.Expression.Contains("asuint",StringComparison.Ordinal)&&f.Expression.Contains("2139095040",StringComparison.Ordinal)&&f.Expression.Contains(">0.0",StringComparison.Ordinal)&&f.Expression.Contains("asfloat(uint3(2143289344))",StringComparison.Ordinal)),"Finite input/result/norm guards return an explicit NaN sentinel for zero or nonfinite normals.");
        var invalid=new ShaderGraphBuilder();var invalidData=invalid.Constant(Vector4.One);var scalar=invalid.Constant(1f);
        Reject("foreign-data","SHADER_GRAPH_OWNER",()=>MaterialNormalMapping.Decode(invalid,data,scalar));
        Reject("foreign-strength","SHADER_GRAPH_OWNER",()=>MaterialNormalMapping.Decode(invalid,invalidData,strength));
        Reject("color-not-data","MATERIAL_NORMAL_MEANING",()=>MaterialNormalMapping.Decode(invalid,invalid.Constant(Vector4.One,ShaderSemantic.LinearColor),scalar));
        Reject("world-not-tangent","MATERIAL_NORMAL_MEANING",()=>MaterialNormalMapping.ToWorld(invalid,invalid.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal)));
        var d=MaterialNormalMapping.Decode(invalid,invalidData,scalar);
        Reject("frame-direction-meaning","MATERIAL_NORMAL_MEANING",()=>MaterialNormalMapping.ToWorld(invalid,d,invalid.Constant(Vector3.UnitX,ShaderSemantic.WorldNormal),invalid.Constant(Vector3.UnitY,ShaderSemantic.WorldDirection),invalid.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal)));
        var conflict=new ShaderGraphBuilder();conflict.Uniform<ShaderFloat3>("worldTangent",ShaderSemantic.WorldDirection);var mapped=MaterialNormalMapping.Decode(conflict,conflict.Constant(Vector4.One),conflict.Constant(1f));
        Reject("builtin-uniform-conflict","MATERIAL_INPUT_CONFLICT",()=>MaterialNormalMapping.ToWorld(conflict,mapped));
        var conflictingFunction=new ShaderGraphBuilder();conflictingFunction.RegisterNative(decodeFunction with{Expression="float3(0,0,1)"});
        Reject("function-name-conflict","SHADER_NATIVE_CONFLICT",()=>MaterialNormalMapping.Decode(conflictingFunction,conflictingFunction.Constant(Vector4.One),conflictingFunction.Constant(1f)));
        var wrongStage=new ShaderGraphBuilder();var wrongMapped=MaterialNormalMapping.Decode(wrongStage,wrongStage.Constant(Vector4.One),wrongStage.Constant(1f));
        var dot=wrongStage.Dot(wrongMapped,wrongStage.Constant(Vector3.UnitZ,ShaderSemantic.TangentNormal));var compute=wrongStage.Build("wrongStage",wrongStage.Scale(wrongStage.Constant(Vector4.One),dot));
        var rejected=ShaderCompiler.Generate(compute);Check("compute-stage-rejected",!rejected.Success&&rejected.Diagnostics.Any(diagnostic=>diagnostic.Code=="SHADER_STAGE_UNSUPPORTED"),"Fragment helper declarations cannot be compiled as a Compute program.");
        var explicitFrame=new ShaderGraphBuilder();var explicitMapped=MaterialNormalMapping.Decode(explicitFrame,explicitFrame.Constant(new Vector4(.5f,.5f,1,1)),explicitFrame.Constant(0f));
        var explicitWorld=MaterialNormalMapping.ToWorld(explicitFrame,explicitMapped,explicitFrame.Constant(Vector3.UnitX,ShaderSemantic.WorldDirection),explicitFrame.Constant(Vector3.UnitY,ShaderSemantic.WorldDirection),explicitFrame.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal));
        var explicitProgram=explicitFrame.BuildSurface("explicitNormalFrame",Surface(explicitFrame,explicitWorld));
        Check("explicit-frame-no-inputs",explicitProgram.Parameters.Length==0&&ShaderCompiler.Generate(explicitProgram,bindingAbi:MaterialShaderAuthoring.SurfaceBindingAbi).Success,"Advanced composition may provide all typed TBN expressions without implicit input declarations.");
        return checks.ToArray();
    }
}
