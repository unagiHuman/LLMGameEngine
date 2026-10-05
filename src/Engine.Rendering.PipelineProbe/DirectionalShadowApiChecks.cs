using System.Buffers.Binary;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Public directional-shadow contracts. These checks generate source but do not Cook, create a device or validate GPU pixels.</summary>
internal static class DirectionalShadowApiChecks
{
    internal static PipelineCheck[] Run(string engineRoot)
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail){checks.Add(new("directional-shadow-api-"+name,passed,detail));if(!passed)throw new RenderContractException("DIRECTIONAL_SHADOW_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {
            try{action();}catch(ShaderBuildException error){Check(name,error.Diagnostic.Code==code,error.Message);return;}
            catch(RenderContractException error){Check(name,error.Code==code,error.Message);return;}Check(name,false,"An invalid declaration was accepted.");
        }
        var sun=RenderLight.Directional("sun",new(0,0,-1),Vector3.One,2,castShadow:true);
        var shadow=new RenderDirectionalShadow("sunMap","scene",sun,Matrix4x4.Identity,65,.001f,1);
        var restored=RenderDirectionalShadow.ParseJson(shadow.ToJson());
        Check("owned-roundtrip",restored.ContentSha256==shadow.ContentSha256&&restored.ViewProjection==shadow.ViewProjection&&restored.DirectionToLight==sun.DirectionToLight&&restored.LightId==sun.Id&&restored.SceneId=="scene","Light ID, Scene ID, projection and sampling values survive canonical owned restoration.");
        Check("declaration-limits",RenderDirectionalShadow.MaximumMaps==1&&RenderDirectionalShadow.ParameterBytes==80&&new RenderDirectionalShadow("small","scene",sun,Matrix4x4.Identity,16,0,0).Size==16&&new RenderDirectionalShadow("large","scene",sun,Matrix4x4.Identity,2048,1,1).Size==2048,"The first profile supports one 16..2048 map and independent 80-byte metadata.");
        var oldSun=RenderLight.Directional("sun",new(0,0,-1),Vector3.One,2);var oldRig=new RenderLighting([oldSun]);var rig=new RenderLighting([sun]);
        Check("light-old-buffer",oldRig.ExportBuffer().Length==1040&&oldRig.ExportBuffer().SequenceEqual(rig.ExportBuffer())&&oldRig.ContentSha256!=rig.ContentSha256,"Shadow requests change owned light identity while preserving every byte of the 1040-byte GPU light UBO.");
        Check("light-owned-roundtrip",RenderLighting.ParseJson(rig.ToJson()).ContentSha256==rig.ContentSha256&&RenderLighting.ParseJson(rig.ToJson()).Lights.Single().CastShadow&&!oldRig.ToJson().Contains("\"castShadow\":true",StringComparison.Ordinal),"True directional requests are restored; the old false JSON contract remains explicit.");
        Reject("point-unsupported","RENDER_LIGHT_SHADOW_UNSUPPORTED",()=>RenderLight.Point("point",Vector3.Zero,Vector3.One,1,2,true));
        Reject("spot-unsupported","RENDER_LIGHT_SHADOW_UNSUPPORTED",()=>RenderLight.Spot("spot",Vector3.Zero,Vector3.UnitZ,Vector3.One,1,2,.1f,.5f,true));
        Reject("light-request-required","RENDER_SHADOW_LIGHT",()=>new RenderDirectionalShadow("bad","scene",oldSun,Matrix4x4.Identity,65));
        Reject("small-map","RENDER_SHADOW_SIZE",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.Identity,15));
        Reject("large-map","RENDER_SHADOW_SIZE",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.Identity,2049));
        Reject("bias-nonfinite","RENDER_SHADOW_SAMPLING",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.Identity,65,float.NaN));
        Reject("bias-negative","RENDER_SHADOW_SAMPLING",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.Identity,65,-.01f));
        Reject("pcf-capacity","RENDER_SHADOW_SAMPLING",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.Identity,65,.001f,2));
        Reject("singular-projection","RENDER_SHADOW_PROJECTION",()=>new RenderDirectionalShadow("bad","scene",sun,new Matrix4x4(),65));
        Reject("perspective-projection","RENDER_SHADOW_PROJECTION",()=>new RenderDirectionalShadow("bad","scene",sun,Matrix4x4.CreatePerspectiveFieldOfView(1,1,.1f,10),65));
        var nan=Matrix4x4.Identity;nan.M11=float.NaN;
        Reject("nonfinite-projection","RENDER_SHADOW_PROJECTION",()=>new RenderDirectionalShadow("bad","scene",sun,nan,65));
        Reject("projection-direction","RENDER_SHADOW_PROJECTION_DIRECTION",()=>new RenderDirectionalShadow("bad","scene",RenderLight.Directional("other",Vector3.UnitZ,Vector3.One,1,true),Matrix4x4.Identity,65));
        Reject("duplicate-json","RENDER_SHADOW_JSON_SCHEMA",()=>RenderDirectionalShadow.ParseJson(shadow.ToJson().Replace("\"size\":65","\"size\":65,\"size\":65",StringComparison.Ordinal)));

        var builder=new RenderShaderBuilder(RenderShaderKind.Material);var gain=builder.Uniform("gain",1f);builder.SetLighting(rig);var map=builder.Shadow("sunDepth",shadow);var surface=builder.MaterialSurface();
        surface=surface with{LightingRadiance=builder.Graph.Scale(MaterialLighting.Direct(builder.Graph,surface,map),gain.Expression)};
        var definition=builder.BuildSurface("shadowMaterial",surface);var program=definition.Program;var binding=definition.MaterialBinding("material");
        var generated=ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.AbiFor(program));var vertex=MaterialShaderAuthoring.Vertex();
        Check("ir-owned-roundtrip",program.IrSchemaVersion==13&&ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256&&program.Resources.Any(r=>r.Kind==RenderShadowSampling.Kind)&&program.Nodes.Any(n=>n.Operation=="DirectLightingShadowed"),"Explicit shadow resources and their named direct-light connection use canonical IR13.");
        Check("new-abi-capability",generated.Success&&generated.Manifest!.BindingAbi==MaterialShaderAuthoring.ShadowSurfaceBindingAbi&&generated.Manifest.Capabilities.Contains(RenderShadowSampling.Capability),"A declaring material receives its own ABI and capability requirement.");
        Check("node-provenance",program.Nodes.All(n=>generated.SourceMap.Any(m=>m.NodeId==n.Id))&&generated.SourceMap.Any(m=>m.Source.Symbol==map.Name),"Generated Shadow and direct-light nodes retain named resource provenance.");
        var wrongAbi=ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.ResourceSurfaceBindingAbi);
        Check("old-abi-rejected",!wrongAbi.Success&&wrongAbi.Diagnostics.Any(d=>d.Code=="SHADER_SHADOW_ABI"),"A Shadow declaration cannot silently bind the previous resource Surface ABI.");
        var absentCapability=ShaderCompiler.Generate(program,new(Capabilities:["fragment","float32","sampled2d-explicit-lod"]),MaterialShaderAuthoring.ShadowSurfaceBindingAbi);
        Check("capability-required",!absentCapability.Success&&absentCapability.Diagnostics.Any(d=>d.Code=="SHADER_CAPABILITY_REQUIRED"&&d.Expected==RenderShadowSampling.Capability),"An explicit target that lacks directional Shadow support is rejected.");
        byte[] metadata=MaterialShaderAuthoring.ShadowData(program,binding);
        float Value(int i)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(i*4,4)));
        Check("metadata-layout",metadata.Length==80&&Value(0)==1&&Value(5)==1&&Value(10)==1&&Value(15)==1&&Value(16)==0&&Value(17)==shadow.DepthBias&&Value(18)==1&&Value(19)==65,"Four row-vector matrix rows precede exact ordinal Light index, device-depth bias, PCF radius and map size.");
        var valueChanged=definition.WithParameter(gain,.5f);var rebound=binding.WithUniforms(new Dictionary<string,float[]>{{"gain",[.5f]}});
        Check("value-change-retains-shadow",ReferenceEquals(valueChanged.Shadows[map.Name],shadow)&&ReferenceEquals(rebound.Shadows[map.Name],shadow)&&valueChanged.Program.IrSha256==program.IrSha256&&rebound.StaticContentSha256==binding.StaticContentSha256,"Uniform-only changes preserve the exact Shadow owner, IR and static resource dependency.");
        Check("with-variants-retain-shadow",ReferenceEquals(binding.WithLighting(rig).Shadows[map.Name],shadow)&&ReferenceEquals(binding.WithCubes(new Dictionary<string,TextureCubeAsset>()).Shadows[map.Name],shadow)&&ReferenceEquals(definition.WithLighting(rig).Shadows[map.Name],shadow),"Existing WithLighting/WithCubes/definition changes retain Shadow declarations.");
        Reject("missing-map","MATERIAL_SHADOW_BINDING",()=>MaterialShaderAuthoring.ValidateBinding(program,binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>())));
        var otherMap=new RenderDirectionalShadow("otherMap","scene",RenderLight.Directional("other",new(0,0,-1),Vector3.One,1,true),Matrix4x4.Identity,65);
        Reject("light-id-mismatch","MATERIAL_SHADOW_LIGHT",()=>MaterialShaderAuthoring.ValidateBinding(program,binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{map.Name,otherMap}})));
        Reject("light-disabled","MATERIAL_SHADOW_LIGHT",()=>MaterialShaderAuthoring.ValidateBinding(program,binding.WithLighting(oldRig)));
        Reject("light-direction-mismatch","MATERIAL_SHADOW_LIGHT",()=>MaterialShaderAuthoring.ValidateBinding(program,binding.WithLighting(new([RenderLight.Directional("sun",Vector3.UnitX,Vector3.One,2,true)]))));
        Reject("schema-downgrade","SHADER_SCHEMA_UNSUPPORTED",()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":13","\"schemaVersion\":8",StringComparison.Ordinal)));
        var source=MaterialShaderAuthoring.Wrap(program,vertex,File.ReadAllText(Path.Combine(engineRoot,"assets/shaders/w66-forward/forward.slang")),File.ReadAllText(Path.Combine(engineRoot,"assets/shaders/pipeline/hdr.slang")));
        Check("source-projection-pcf",source.Contains("position.x*_engineMaterialShadowParameters.values[0]",StringComparison.Ordinal)&&source.Contains("_engineMaterialShadowMap.Load(int3(texel,0))",StringComparison.Ordinal)&&source.Contains("if(any(texel<0)||any(texel>=size)){lit+=1;continue;}",StringComparison.Ordinal),"Generated nearest/PCF reads preserve explicit row-vector projection and lit out-of-map taps.");
        Check("source-per-light",source.Contains("j==int(_engineMaterialShadowParameters.values[4].x)?_engineShadowVisibility_sunDepth(position):1",StringComparison.Ordinal)&&source.Contains("_engineAuthoredSurface.lightingRadiance+_engineAuthoredSurface.emission",StringComparison.Ordinal),"Visibility is applied inside the matching direct Light term; author Emission remains outside that sum.");

        var standalone=new RenderShaderBuilder(RenderShaderKind.Material);var standaloneMap=standalone.Shadow("standaloneDepth",shadow);var standaloneSurface=standalone.MaterialSurface();
        var position=standalone.Graph.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);var visibility=standalone.Graph.ShadowVisibility(standaloneMap,position);
        standaloneSurface=standaloneSurface with{LightingRadiance=standalone.Graph.Scale(standalone.Graph.Rgb(standaloneSurface.BaseColor),visibility)};var standaloneDefinition=standalone.BuildSurface("visibilityMaterial",standaloneSurface);
        Check("standalone-visibility",visibility.Type==ShaderValueType.Float&&visibility.Semantic==ShaderSemantic.None&&!MaterialLighting.RequiresLights(standaloneDefinition.Program)&&BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(MaterialShaderAuthoring.ShadowData(standaloneDefinition.Program,standaloneDefinition.MaterialBinding("standalone")).AsSpan(64,4)))==-1,"Custom composition can consume typed visibility without a sceneLights block; ordinal metadata is -1.");
        var foreign=new ShaderGraphBuilder();Reject("foreign-map","SHADER_RESOURCE_OWNER",()=>foreign.ShadowVisibility(standaloneMap,foreign.Constant(Vector3.Zero,ShaderSemantic.WorldPosition)));
        var wrongPositionGraph=new ShaderGraphBuilder();var wrongPositionMap=wrongPositionGraph.ShadowMap2D("depth");
        Reject("world-position-required","SHADER_SHADOW_POSITION",()=>wrongPositionGraph.ShadowVisibility(wrongPositionMap,wrongPositionGraph.Constant(Vector3.Zero)));
        Reject("map-capacity","SHADER_SHADOW_CAPACITY",()=>wrongPositionGraph.ShadowMap2D("secondDepth"));
        foreach(var stage in new[]{ShaderStage.Vertex})
        {var wrongStage=new ShaderGraphBuilder();var wrongMap=wrongStage.ShadowMap2D("depth");_=wrongStage.ShadowVisibility(wrongMap,wrongStage.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));Reject("stage-"+stage,"SHADER_SHADOW_STAGE",()=>wrongStage.Build("wrongStage",wrongStage.Constant(Vector4.One),stage));}
        var generic=new RenderShaderBuilder(RenderShaderKind.Compute);var genericMap=generic.Shadow("depth",shadow);var genericVisibility=generic.Graph.ShadowVisibility(genericMap,generic.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
        var genericProgram=generic.Build("computeVisibility",generic.Graph.Compose(generic.Graph.Broadcast(genericVisibility),generic.Graph.Constant(1f))).Program;
        var genericGenerated=ComputeShaderAuthoring.Generate(genericProgram);
        Check("compute-shadow-ir17",genericProgram.IrSchemaVersion==17&&ShaderProgram.ParseJson(genericProgram.CanonicalJson).IrSha256==genericProgram.IrSha256&&genericGenerated.Success&&genericGenerated.Manifest!.BindingAbi==RenderShadowSampling.ComputeBindingAbi,"General numerical Compute declares typed Shadow visibility without Surface or Material light bindings.");
        var oldBuilder=new RenderShaderBuilder(RenderShaderKind.Material);oldBuilder.SetLighting(oldRig);var oldSurface=oldBuilder.MaterialSurface();var oldDefinition=oldBuilder.BuildSurface("oldLightingMaterial",MaterialLighting.Lit(oldBuilder.Graph,oldSurface));
        Reject("unmapped-shadow-request","MATERIAL_SHADOW_REQUIRED",()=>oldDefinition.WithLighting(rig));
        var oldGenerated=ShaderCompiler.Generate(oldDefinition.Program,bindingAbi:MaterialShaderAuthoring.AbiFor(oldDefinition.Program));
        Check("old-material-route",oldDefinition.Program.IrSchemaVersion==7&&oldGenerated.Success&&oldGenerated.Manifest!.BindingAbi==MaterialShaderAuthoring.ResourceSurfaceBindingAbi&&!oldGenerated.GeneratedSource.Contains("_engineShadow",StringComparison.Ordinal)&&!oldGenerated.Manifest.Capabilities.Contains(RenderShadowSampling.Capability),"Undeclaring light materials retain their IR7/resource Surface ABI and original generation route.");
        return checks.ToArray();
    }
}
