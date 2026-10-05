using System.Buffers.Binary;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Bounded CPU authoring checks: independent frustum-ray coverage, owned input isolation and exact schema/ABI contracts. No Cook or GPU.</summary>
internal static class CascadeShadowApiChecks
{
    internal static PipelineCheck[] Run(string engineRoot)
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail){checks.Add(new("cascade-shadow-api-"+name,passed,detail));if(!passed)throw new RenderContractException("CASCADE_SHADOW_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {
            try{action();}catch(ShaderBuildException e){Check(name,e.Diagnostic.Code==code,e.Message);return;}
            catch(RenderContractException e){Check(name,e.Code==code,e.Message);return;}Check(name,false,"Invalid input was accepted.");
        }
        var camera=ForwardCamera.Create(new(4,3,6),Vector3.Zero,new(5,9,4),Vector3.Zero);
        var sun=RenderLight.Directional("sun",new(.2f,.9f,.3f),Vector3.One,2,true);
        float[] far=[4,12,30,80];int[] sizes=[64,80,128,192];const float near=.1f,blend=.2f;
        var fit=RenderShadowCascadeFitting.Fit("fitted","world",sun,camera,near,far,sizes,7,blend);
        Check("four-map-profile",fit.IsCascaded&&fit.CascadeCount==4&&fit.Cascades.Select(c=>c.Size).SequenceEqual(sizes)&&fit.LogicalDepthBytes==sizes.Sum(s=>(long)s*s*4),"Four independently sized NPOT maps and logical depth bytes retain the declared resolution budget.");
        var restored=RenderDirectionalShadow.ParseJson(fit.ToJson());
        Check("owned-schema-two",restored.ContentSha256==fit.ContentSha256&&restored.SelectionView==fit.SelectionView&&restored.Cascades.SequenceEqual(fit.Cascades)&&restored.MatchesSelectionView(camera),"Canonical schema2 owns all map projections, IDs, Camera selection and sampling values.");
        var source=fit.Cascades;var isolated=new RenderDirectionalShadow("isolated","world",sun,camera,source,blend);string identity=isolated.ContentSha256;source[0]=source[0] with{Size=16};var exposed=isolated.Cascades;exposed[0]=exposed[0] with{FarDepth=2};
        Check("array-owner-isolation",isolated.ContentSha256==identity&&isolated.Cascades[0].Size==64&&isolated.Cascades[0].FarDepth==4,"Caller arrays and returned arrays cannot mutate the accepted immutable declaration.");
        Check("perspective-fit-coverage",Coverage(camera,fit,blend),"Independent Eye-to-near-plane rays intersect each requested ViewDepth plane, including both sides of every blend; all eight corners lie inside each map.");
        var orthoProjection=Matrix4x4.CreateOrthographic(16,12,.1f,100);orthoProjection.M22=-orthoProjection.M22;
        var ortho=camera with{ViewProjection=Matrix4x4.CreateLookAt(camera.Eye,Vector3.Zero,Vector3.UnitY)*orthoProjection,Orthographic=true};
        var orthoFit=RenderShadowCascadeFitting.Fit("orthographic","world",sun,ortho,near,far,sizes,7,blend);
        Check("orthographic-fit-coverage",Coverage(ortho,orthoFit,blend),"Parallel Camera rays independently cover the same slices and symmetric blend overlap.");
        Check("light-gradient-and-texel-grid",fit.Cascades.All(c=>{var m=c.ViewProjection;var g=Vector3.Normalize(new Vector3(m.M13,m.M23,m.M33));return Vector3.Dot(g,-sun.DirectionToLight)>.99999f&&NearInteger(m.M41*c.Size/2)&&NearInteger(m.M42*c.Size/2);}),"Projection depth grows away from the Light and XY centers occupy integer texels, independently of the fitting implementation.");
        var map0=fit.Cascades[0];var lightX=Vector3.Normalize(new Vector3(map0.ViewProjection.M11,map0.ViewProjection.M21,map0.ViewProjection.M31));
        float texel=2/(new Vector3(map0.ViewProjection.M11,map0.ViewProjection.M21,map0.ViewProjection.M31).Length()*map0.Size);
        var delta=lightX*(texel*.0001f);var moved=camera with{Eye=camera.Eye+delta,ViewProjection=Matrix4x4.CreateTranslation(-delta)*camera.ViewProjection};
        var smallMove=RenderShadowCascadeFitting.Fit("moved","world",sun,moved,near,far,sizes,7,blend);
        Check("subtexel-projection-stability",SameXY(map0.ViewProjection,smallMove.Cascades[0].ViewProjection),"For this measured tiny Camera translation, sphere extent and snapped XY projection coefficients remain stable; this is a bounded fixture, not every motion.");
        Check("captured-view-stale-eye",!fit.MatchesSelectionView(camera with{Eye=camera.Eye+lightX*.1f})&&!fit.MatchesSelectionView(camera with{Eye=camera.Eye+Vector3.Normalize(camera.ViewDirection)*.1f}),"Both lateral and axial Eye movement invalidate the captured selection View.");
        Check("captured-view-stale-direction",!fit.MatchesSelectionView(camera with{ViewDirection=Vector3.UnitX}),"Changing Camera forward invalidates the captured selection View.");
        Check("projection-update-scope",fit.MatchesSelectionView(camera with{ViewProjection=camera.ViewProjection*Matrix4x4.CreateScale(.95f,1,1)}),"VP/FOV changes are intentionally outside selection-View stale detection; authors must explicitly refit receiver coverage.");
        var one=RenderShadowCascadeFitting.Fit("one","world",sun,camera,near,[80],[48],7,0);
        Check("single-cascade-mode",one.IsCascaded&&one.CascadeCount==1&&one.SamplingMapCount==4&&one.MetadataBytes==384&&Coverage(camera,one,0),"One split may use the cascade contract while preserving four fixed descriptor slots and one actual depth image.");
        Reject("empty-map-count","RENDER_SHADOW_CASCADE_CAPACITY",()=>new RenderDirectionalShadow("bad","world",sun,camera,Array.Empty<RenderShadowCascade>()));
        Reject("fifth-map","RENDER_SHADOW_CASCADE_CAPACITY",()=>new RenderDirectionalShadow("bad","world",sun,camera,fit.Cascades.Append(fit.Cascades[0]).ToArray()));
        var duplicate=fit.Cascades;duplicate[1]=duplicate[1] with{Id=duplicate[0].Id};Reject("duplicate-map-id","RENDER_SHADOW_CASCADE_ID",()=>new RenderDirectionalShadow("bad","world",sun,camera,duplicate));
        var gap=fit.Cascades;gap[1]=gap[1] with{NearDepth=4.1f};Reject("split-gap","RENDER_SHADOW_CASCADE_SPLITS",()=>new RenderDirectionalShadow("bad","world",sun,camera,gap));
        Reject("invalid-selection-view","RENDER_SHADOW_CASCADE_VIEW",()=>new RenderDirectionalShadow("bad","world",sun,Matrix4x4.CreateScale(2),fit.Cascades));
        Reject("blend-budget","RENDER_SHADOW_CASCADE_BLEND",()=>new RenderDirectionalShadow("bad","world",sun,camera,fit.Cascades,.51f));
        Reject("nonascending-fit","RENDER_SHADOW_CASCADE_SPLITS",()=>RenderShadowCascadeFitting.Fit("bad","world",sun,camera,near,[4,3],[64,64]));
        Reject("projection-depth-direction","RENDER_SHADOW_CASCADE_FIT_PROJECTION",()=>RenderShadowCascadeFitting.Fit("bad","world",sun,ForwardCamera.Patch,near,[4],[64]));
        Reject("duplicate-json-key","RENDER_SHADOW_JSON_SCHEMA",()=>RenderDirectionalShadow.ParseJson(fit.ToJson().Replace("\"blendFraction\":0.2","\"blendFraction\":0.2,\"blendFraction\":0.2",StringComparison.Ordinal)));

        var fill=RenderLight.Directional("fill",Vector3.UnitZ,Vector3.One,1);var rig=new RenderLighting([fill,sun]);
        var b=new RenderShaderBuilder(RenderShaderKind.Material);b.SetLighting(rig);var handle=b.Shadow("sunDepth",fit);var surface=b.MaterialSurface();var definition=b.BuildSurface("cascadeSurface",MaterialLighting.Lit(b.Graph,surface,handle));var program=definition.Program;
        Check("fragment-ir-fifteen",handle.IsCascaded&&program.IrSchemaVersion==15&&ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256,"Public material Shadow discovers cascade mode and round-trips strict IR15.");
        byte[] metadata=MaterialShaderAuthoring.ShadowData(program,definition.MaterialBinding("cascades"));
        float At(int index)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(index*4,4)));
        Check("metadata-four-independent-maps",metadata.Length==384&&Enumerable.Range(0,4).All(i=>At(i*20+16)==1&&At(i*20+19)==sizes[i]&&At(84+i)==far[i])&&At(92)==4&&At(93)==near&&At(94)==1,"Each matrix/sampling record keeps its own map size, ordered far split and the matching Light ordinal, then exact count/near metadata.");
        Check("metadata-independent-depth-plane",MathF.Abs(Vector3.Distance(new(At(80),At(81),At(82)),-Vector3.Normalize(camera.ViewDirection)))<1e-5f&&MathF.Abs(At(83)-Vector3.Dot(camera.Eye,Vector3.Normalize(camera.ViewDirection)))<1e-5f&&MathF.Abs(At(88)-.78f)<1e-6f&&MathF.Abs(At(89)-1.6f)<1e-6f&&MathF.Abs(At(90)-3.6f)<1e-6f&&At(91)==0,"Camera ViewDepth plane and explicit total transition widths match independent geometric and literal expectations.");
        var noBlend=new RenderDirectionalShadow("hard","world",sun,camera,fit.Cascades,0);var hardBuilder=new RenderShaderBuilder(RenderShaderKind.Material);hardBuilder.SetLighting(rig);var hardHandle=hardBuilder.Shadow("sunDepth",noBlend);var hard=hardBuilder.BuildSurface("hardCascade",MaterialLighting.Lit(hardBuilder.Graph,hardBuilder.MaterialSurface(),hardHandle));var hardMetadata=MaterialShaderAuthoring.ShadowData(hard.Program,hard.MaterialBinding("hard"));
        float[] probes=[.099f,.1f,3.999f,4,11.999f,12,29.999f,30,80,80.001f];int[] expected=[-1,0,0,1,1,2,2,3,3,-1];
        Check("half-open-boundary-contract",probes.Select(d=>IndexFromMetadata(hardMetadata,d)).SequenceEqual(expected),"Literal independently specified half-open interval expectations include exact splits, inclusive final Far and lit outside coverage.");
        var oneBuilder=new RenderShaderBuilder(RenderShaderKind.Material);oneBuilder.SetLighting(rig);var oneHandle=oneBuilder.Shadow("sunDepth",one);var oneDefinition=oneBuilder.BuildSurface("oneCascade",MaterialLighting.Lit(oneBuilder.Graph,oneBuilder.MaterialSurface(),oneHandle));var oneMetadata=MaterialShaderAuthoring.ShadowData(oneDefinition.Program,oneDefinition.MaterialBinding("one"));
        Check("one-map-tail-alias-records",Enumerable.Range(1,3).All(i=>oneMetadata.AsSpan(0,80).SequenceEqual(oneMetadata.AsSpan(i*80,80))),"Unused cascade metadata records duplicate the last real map, matching the backend descriptor alias contract.");
        var generated=ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.AbiFor(program));
        Check("new-abi-capability",generated.Success&&generated.Manifest!.BindingAbi==MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi&&generated.Manifest.Capabilities.Contains(RenderShadowSampling.CascadeCapability),"Cascade composition advertises its actual new ABI and capability.");
        var lacking=ShaderCompiler.Generate(program,new(Capabilities:["fragment","float32","sampled2d-explicit-lod",RenderShadowSampling.Capability]),MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi);
        Check("missing-cascade-capability",!lacking.Success&&lacking.Diagnostics.Any(d=>d.Code=="SHADER_CAPABILITY_REQUIRED"&&d.Expected==RenderShadowSampling.CascadeCapability),"A target supporting only one-map shadows cannot silently accept cascades.");
        Reject("ir-downgrade","SHADER_SCHEMA_UNSUPPORTED",()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":15","\"schemaVersion\":13",StringComparison.Ordinal)));
        var legacy=new RenderDirectionalShadow("legacy","world",sun,fit.Cascades[0].ViewProjection,64);
        Reject("binding-kind-mismatch","MATERIAL_SHADOW_KIND",()=>MaterialShaderAuthoring.ValidateBinding(program,definition.MaterialBinding("cascades").WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",legacy}})));
        var foreign=new ShaderGraphBuilder();Reject("foreign-shadow-owner","SHADER_RESOURCE_OWNER",()=>foreign.ShadowVisibility(handle,foreign.Constant(Vector3.Zero,ShaderSemantic.WorldPosition)));
        var sourceText=MaterialShaderAuthoring.Wrap(program,MaterialShaderAuthoring.Vertex(),File.ReadAllText(Path.Combine(engineRoot,"assets/shaders/w66-forward/forward.slang")),File.ReadAllText(Path.Combine(engineRoot,"assets/shaders/pipeline/hdr.slang")));
        Check("source-half-open-and-symmetric-blend",sourceText.Contains("depth>=ends[c]",StringComparison.Ordinal)&&sourceText.Contains("start=ends[c]-width*.5",StringComparison.Ordinal)&&Enumerable.Range(0,4).All(i=>sourceText.Contains("Texture2D<float> _engineMaterialShadowMap"+i,StringComparison.Ordinal)),"Generated executable helper uses exact half-open selection, symmetric total width and four independent named samplers.");
        var df=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);df.SetLighting(rig);var dfHandle=df.Shadow("sunDepth",fit);var dfDefinition=df.BuildRadiance("cascadeLighting",MaterialLighting.Direct(df.Graph,df.Surface,dfHandle));
        Check("deferred-ir-fifteen",dfDefinition.Program.IrSchemaVersion==15&&ShaderProgram.ParseJson(dfDefinition.Program.CanonicalJson).IrSha256==dfDefinition.Program.IrSha256&&GBufferLightingShaderAuthoring.Generate(dfDefinition.Program).Manifest?.BindingAbi==GBufferLightingShaderAuthoring.CascadeBindingAbi&&GBufferLightingShaderAuthoring.ShadowData(dfDefinition.Program,dfDefinition.Binding).SequenceEqual(metadata),"Deferred binds the same exact cascade ownership/metadata through its dedicated Compute ABI and strict IR15.");
        return checks.ToArray();
    }
    private static bool NearInteger(float value)=>MathF.Abs(value-MathF.Round(value))<2e-5f;
    private static bool SameXY(Matrix4x4 a,Matrix4x4 b)
        =>new[]{a.M11-b.M11,a.M21-b.M21,a.M31-b.M31,a.M12-b.M12,a.M22-b.M22,a.M32-b.M32,a.M41-b.M41,a.M42-b.M42}.All(d=>MathF.Abs(d)<1e-6f);
    private static int IndexFromMetadata(byte[] metadata,float depth)
    {
        float Value(int i)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(i*4,4)));
        int count=(int)Value(92);if(depth<Value(93)||depth>Value(84+count-1))return -1;int selected=0;for(int i=0;i<count-1;i++)if(depth>=Value(84+i))selected=i+1;return selected;
    }
    private static bool Coverage(ForwardCamera camera,RenderDirectionalShadow shadow,float blend)
    {
        if(!Matrix4x4.Invert(camera.ViewProjection,out var inverse))return false;var forward=-Vector3.Normalize(camera.ViewDirection);var maps=shadow.Cascades;
        Vector3 World(float x,float y,float depth)
        {
            // Perspective: intersect the Eye ray with the ViewDepth plane. Orthographic: translate a near-plane corner along parallel forward.
            var h=Vector4.Transform(new Vector4(x,y,0,1),inverse);var near=new Vector3(h.X,h.Y,h.Z)/h.W;
            if(camera.Orthographic)return near+forward*(depth-Vector3.Dot(near-camera.Eye,forward));
            var ray=Vector3.Normalize(near-camera.Eye);return camera.Eye+ray*(depth/Vector3.Dot(ray,forward));
        }
        for(int i=0;i<maps.Length;i++)
        {
            var map=maps[i];float first=map.NearDepth,last=map.FarDepth;
            if(i>0)first-=blend*MathF.Min(maps[i-1].FarDepth-maps[i-1].NearDepth,map.FarDepth-map.NearDepth)/2;
            if(i+1<maps.Length)last+=blend*MathF.Min(map.FarDepth-map.NearDepth,maps[i+1].FarDepth-maps[i+1].NearDepth)/2;
            foreach(float depth in new[]{first,last})foreach(float y in new[]{-1f,1f})foreach(float x in new[]{-1f,1f})
            {
                var p=Vector4.Transform(new Vector4(World(x,y,depth),1),map.ViewProjection);
                if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||MathF.Abs(p.X)>1.00002f||MathF.Abs(p.Y)>1.00002f||p.Z<-.00002f||p.Z>1.00002f)return false;
            }
        }
        return true;
    }
}
