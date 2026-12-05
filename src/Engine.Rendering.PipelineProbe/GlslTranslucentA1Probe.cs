using System.Numerics;
using System.Text.Json;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int TranslucentExtent=128;
    private const string PlateProgram="plateProgram";
    private static readonly RenderPipelineSettings TranslucentSettings=new(TranslucentExtent,TranslucentExtent,TranslucentExtent,TranslucentExtent);
    private static readonly Vector3 PlateBackground=new(.25f,.25f,.5f);

    private static ForwardShaderPaths TranslucentPaths(string shaders)
        =>new(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));

    private static RenderShaderDefinition TranslucentPlate(string expression,ShaderProgram? vertex=null,
        ShaderNumericChecks checks=ShaderNumericChecks.PerNode,string entry="plate", string module="plate.frag.glsl",
        Vector4? uniforms=null,string declarations="")
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material,ShaderCapacity.Standard,checks);
        var g=b.Graph;
        var glsl=GlslInputs.Material(g,g.Constant(0f));
        if(uniforms is {} value)glsl.Bind("rgba",b.Uniform("rgba",value).Expression);
        var rgba=glsl.CompileTranslucentMaterial(declarations+"\nvoid main() {\n    gl_FragColor = "+expression+";\n}",module,vertex);
        return b.BuildSurface(entry,GlslOutputs.TranslucentMaterial(g,rgba));
    }

    private static RenderShaderDefinition LegacyPlate(string entry,Vector3 rgb,bool premultiplied=false,bool depth=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);
        var g=b.Graph;
        var alpha=g.Constant(premultiplied?.5f:1f);
        if(depth)alpha=g.Multiply(alpha,g.Saturate(g.Subtract(b.MaterialOpaqueDeviceDepth(),b.MaterialFragmentDeviceDepth())));
        var surface=new ShaderMaterialSurface(g.Compose(g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),alpha),
            g.Constant(0f),g.Constant(1f),g.Constant(rgb,ShaderSemantic.LinearColor),g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal));
        return premultiplied?b.BuildPremultipliedSurface(entry,surface):b.BuildSurface(entry,surface);
    }

    private static ForwardMesh TranslucentQuad(string id,float z,float scale=2,float offset=0)
    {
        var mesh=ForwardGeometry.Quad(id,z);
        return mesh with{Vertices=mesh.Vertices.Select(v=>v with{Position=new(v.Position.X*scale+offset,v.Position.Y*scale,z)}).ToArray()};
    }

    private static RenderSceneFrame TranslucentScene(RenderShaderDefinition? plate,ForwardMesh? mesh=null,
        ForwardMaterialBlend blend=ForwardMaterialBlend.Premultiplied,Matrix4x4? world=null,bool cast=false,bool second=false,
        RenderShaderDefinition? depth=null,bool defaults=false,bool ordered=false)
    {
        var builder=new RenderSceneBuilder().AddMesh(TranslucentQuad("background",.75f))
            .AddMaterial(Input(new string('a',64)).Scene.Materials[0] with{Id="backgroundMat",ProgramBinding=defaults?null:new MaterialProgramBinding("backgroundProgram")})
            .AddInstance("back","background","backgroundMat",Matrix4x4.Identity,1,false);
        if(plate is not null)
        {
            builder.AddMesh(mesh??TranslucentQuad("plate",.25f))
                .AddMaterial(Input(new string('a',64)).Scene.Materials[0] with{Id="plateMat",Blend=blend,AuthorOrderedPremultiplied=ordered,ProgramBinding=defaults?null:plate.MaterialBinding(PlateProgram)})
                .AddInstance("front","plate","plateMat",world??Matrix4x4.Identity,2,cast);
            if(second)builder.AddInstance("second","plate","plateMat",Matrix4x4.Identity,3,false);
        }
        // An off-screen legacy material demands the existing depth snapshot without changing visible pixels.
        if(depth is not null)
            builder.AddMesh(TranslucentQuad("trigger",.25f,.125f,8))
                .AddMaterial(Input(new string('a',64)).Scene.Materials[0] with{Id="triggerMat",Blend=ForwardMaterialBlend.Premultiplied,
                    AuthorOrderedPremultiplied=true,ProgramBinding=depth.MaterialBinding("depthProgram")})
                .AddInstance("triggerObject","trigger","triggerMat",Matrix4x4.Identity,4,false);
        return builder.AddCamera("view",ForwardCamera.Patch with{Ambient=0,LightIntensity=0})
            .BuildFrame(Input(new string('a',64)).Binding,"view",shadowEnabled:false);
    }

    private static void RequireTranslucent(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    private static void ExportTranslucentPackage(MaterialShaderPackage package,string folder)
    {
        Directory.CreateDirectory(folder);
        foreach(var file in package.ExportFiles())File.WriteAllBytes(Path.Combine(folder,file.Key),file.Value);
    }

    private static int GlslTranslucentA1Probe(string root,string shaders,string output,bool includeFrameReceipts=false)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        try
        {
            var paths=TranslucentPaths(shaders);
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var settings=TranslucentSettings;
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            using var session=job.CreateSession(paths,settings,effects);
            var windows=RenderTargetProfile.WindowsLight;
            var background=LegacyPlate("back",PlateBackground);
            var trigger=LegacyPlate("depthTrigger",Vector3.One,true,true);
            using var stream=File.Create(Path.Combine(output,"summary.json"));
            using var json=new Utf8JsonWriter(stream,new(){Indented=true});
            json.WriteStartObject();json.WriteString("device",session.DeviceInfo.ToString());
            void FrameReceipt(string name,PipelineFrameCapture frame,float[] hdr)
            {
                if(!includeFrameReceipts)return;
                string dir=Path.Combine(output,"frames");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir,name+"-passes.txt"),string.Join('\n',frame.Graph.Passes.Select(p=>p.Id)));
                File.WriteAllText(Path.Combine(dir,name+"-resources.txt"),string.Join('\n',frame.Graph.Resources.Select(r=>r.ToString())));
                File.WriteAllBytes(Path.Combine(dir,name+".f32"),MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
            }

            RenderColor Compose(RenderAuthoringComposer c,RenderShaderDefinition plate,ShaderProgram? vertex=null,bool separate=false)
            {
                c.Material("backgroundProgram",background);
                c.Material(PlateProgram,plate,vertex,null);
                if(separate)c.Material("depthProgram",trigger);
                return c.Forward("geometry","world","view").Color;
            }

            RenderAuthoringBuildResult Apply(RenderShaderDefinition plate,RenderSceneFrame scene,ShaderProgram? vertex=null,bool separate=false)
            {
                var a=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,plate,vertex,separate),windows);
                RequireTranslucent(a.Applied,"Apply failed: "+string.Join(", ",a.Diagnostics));
                if(a.Application?.PreviousTeardown is {} previous)A2Reclaimed(previous);
                return a.Build!;
            }

            json.WriteStartArray("blend");
            foreach(bool separate in new[]{false,true})
            foreach(var (label,source,opacity) in new[]{
                ("constant",new Vector3(1.5f,.625f,.125f),.5f),
                ("computed-low",new Vector3(.125f,1.5f,.25f),.25f),
                ("computed-high",new Vector3(.5f,.25f,1.25f),.875f)})
            {
                bool constant=label=="constant";
                var plate=TranslucentPlate(constant?"vec4(rgba.rgb, 0.5)":"vec4(rgba.rgb, rgba.a * 0.5 + vUv.x * 0.25)",
                    uniforms:new Vector4(source,opacity),declarations:"uniform vec4 rgba;");
                var scene=TranslucentScene(plate,depth:separate?trigger:null,ordered:separate);
                _=Apply(plate,scene,separate:separate);
                var capture=session.Capture(scene.ToForwardFrameInput());
                var hdr=session.ReadPipelineTensor("extracted");
                _=session.Capture(TranslucentScene(null).ToForwardFrameInput());
                var dst=session.ReadPipelineTensor("extracted");
                RequireTranslucent(capture.Graph.Passes.Any(p=>p.Id=="transparent-pass")==separate,"Unexpected Forward phase");
                int count=0;double maxError=0;double maxUlps=0;
                foreach(int y in new[]{12,42,75,112})
                foreach(int x in new[]{15,41,81,113})
                {
                    int i=(y*TranslucentExtent+x)*4;
                    float a=constant?.5f:opacity*.5f+((x+.5f)/TranslucentExtent)*.25f;
                    for(int c=0;c<3;c++)
                    {
                        RequireTranslucent(dst[i+c]==PlateBackground[c],"Opaque plate did not produce the expected HDR");
                        double expected=(double)source[c]*a+(double)dst[i+c]*(1-a);
                        double error=Math.Abs(hdr[i+c]-expected);
                        float rounded=(float)expected;
                        double ulps=error/(MathF.BitIncrement(rounded)-rounded);
                        RequireTranslucent(ulps<=1,$"{label}/{separate} at {x},{y} lane {c}: expected {expected:R}, read {hdr[i+c]:R} ({ulps:R} ULP)");
                        maxError=Math.Max(error,maxError);maxUlps=Math.Max(ulps,maxUlps);
                    }
                    RequireTranslucent(hdr[i+3]==dst[i+3],"Premultiplied draw changed opaque alpha");
                    count++;
                }
                string name=(separate?"transparent-":"single-")+label;
                FrameReceipt(name,capture,hdr);
                if(label!="computed-low")PngCapture.Write(Path.Combine(output,name+".png"),capture.ColorRgba,TranslucentExtent,TranslucentExtent);
                json.WriteStartObject();json.WriteString("case",name);json.WriteNumber("pixels",count);
                json.WriteNumber("maxAbsoluteError",maxError);json.WriteNumber("maxUlp",maxUlps);
                json.WriteBoolean("opaqueAlphaUnchanged",true);json.WriteEndObject();json.Flush();
            }
            json.WriteEndArray();

            const string displacement="varying float vLocal; void main() { transformed = position + vec3(1.5,0.0,0.0); objectNormal=vec3(1.0,0.0,0.0); vLocal=uv.x; }";
            ShaderProgram Vertex(float bound,string code=displacement)
            {
                var graph=new ShaderGraphBuilder();
                return graph.BuildVertex(GlslInputs.Vertex(graph,graph.Constant(0f)).CompileVertex(code,bound,"plate.vert.glsl"));
            }
            var moved=Vertex(1.5f);
            var movedPlate=TranslucentPlate("vec4(0.5 + vLocal * 0.5, vNormal.x * 0.5, 0.25, 0.5)",moved,checks:ShaderNumericChecks.FinalOutput,declarations:"varying float vLocal;");
            var offscreen=TranslucentQuad("plate",.25f,.75f,-1.5f);
            var referenceMesh=offscreen with{Vertices=offscreen.Vertices.Select(v=>v with{Normal=Vector3.UnitX}).ToArray()};
            var referenceShader=new RenderShaderBuilder(RenderShaderKind.Material);
            var g=referenceShader.Graph;
            var opaqueCompiler=GlslInputs.Material(g,g.Constant(0f));
            var opaqueRgba=opaqueCompiler.CompileMaterial("void main(){gl_FragColor=vec4(0.375+vUv.x*0.25,0.375,0.375,1.0);}");
            var reference=referenceShader.BuildSurface("reference",GlslOutputs.Material(g,opaqueRgba));

            RenderSceneFrame MovedScene(RenderShaderDefinition plate,bool separate=false,
                ForwardMaterialBlend blend=ForwardMaterialBlend.Premultiplied, Matrix4x4? world=null)
                =>TranslucentScene(plate,offscreen,blend,world,depth:separate?trigger:null,ordered:separate&&blend==ForwardMaterialBlend.Premultiplied);

            var localMove = Vertex(.5f, displacement.Replace("1.5,0.0,0.0", "0.5,0.0,0.0", StringComparison.Ordinal));
            var localPlate = TranslucentPlate("vec4(0.5 + vLocal * 0.5, vNormal.x * 0.5, 0.25, 0.5)", localMove,
                checks: ShaderNumericChecks.FinalOutput, declarations: "varying float vLocal;");

            byte[]? firstMoved=null;
            json.WriteStartArray("vertex");
            foreach(bool separate in new[]{false,true})
            {
                var referenceScene=TranslucentScene(reference,referenceMesh,ForwardMaterialBlend.Opaque,Matrix4x4.CreateTranslation(1.5f,0,0),depth:separate?trigger:null);
                _=Apply(reference,referenceScene,separate:separate);
                var instance=session.Capture(referenceScene.ToForwardFrameInput());
                var instanceHdr=session.ReadPipelineTensor("extracted");

                var scene=MovedScene(movedPlate,separate);
                _=Apply(movedPlate,scene,moved,separate);
                var shifted=session.Capture(scene.ToForwardFrameInput());
                var shiftedHdr=session.ReadPipelineTensor("extracted");
                RequireTranslucent(shifted.Graph.Passes.Any(p=>p.Id=="transparent-pass")==separate,"Displacement misses the requested draw path");
                RequireTranslucent(instance.ColorRgba.SequenceEqual(shifted.ColorRgba),"Vertex move differs from instance move in output pixels");
                var hdrDiff=instanceHdr.Zip(shiftedHdr).Count(pair=>BitConverter.SingleToUInt32Bits(pair.First)!=BitConverter.SingleToUInt32Bits(pair.Second));
                RequireTranslucent(hdrDiff==0,$"Vertex move differs from instance move in {hdrDiff} HDR components");
                if(firstMoved is not null)RequireTranslucent(firstMoved.SequenceEqual(shifted.ColorRgba),"Two Forward phases differ in displaced pixels");
                firstMoved=shifted.ColorRgba;
                string phase=separate?"transparent":"single";
                FrameReceipt(phase+"-displacement",shifted,shiftedHdr);
                FrameReceipt(phase+"-instance-reference",instance,instanceHdr);
                PngCapture.Write(Path.Combine(output,phase+"-displacement.png"),shifted.ColorRgba,TranslucentExtent,TranslucentExtent);
                PngCapture.Write(Path.Combine(output,phase+"-instance-reference.png"),instance.ColorRgba,TranslucentExtent,TranslucentExtent);

                var combined = MovedScene(localPlate, separate, world: Matrix4x4.CreateTranslation(1, 0, 0));
                _ = Apply(localPlate, combined, localMove, separate);
                var combinedCapture = session.Capture(combined.ToForwardFrameInput());
                RequireTranslucent(combinedCapture.ColorRgba.SequenceEqual(shifted.ColorRgba) &&
                    session.ReadPipelineTensor("extracted").SequenceEqual(shiftedHdr),
                    "The premultiplied world transform did not follow the authored local GLSL deformation.");

                var noBound=Vertex(0);
                var culledMaterial=TranslucentPlate("vec4(0.5 + vLocal * 0.5, vNormal.x * 0.5, 0.25, 0.5)",noBound,declarations:"varying float vLocal;");
                var culledScene=MovedScene(culledMaterial,separate);
                _=Apply(culledMaterial,culledScene,noBound,separate);
                var culled=session.Capture(culledScene.ToForwardFrameInput());
                var culledHdr=session.ReadPipelineTensor("extracted");
                _=session.Capture(TranslucentScene(null).ToForwardFrameInput());
                var bg=session.ReadPipelineTensor("extracted");
                int visible=Enumerable.Range(0,TranslucentExtent*TranslucentExtent).Count(i=>shiftedHdr[4*i]!=bg[4*i]);
                RequireTranslucent(visible==48*48&&culledHdr.SequenceEqual(bg),$"Culling widened {visible} pixels or drew the unbounded plate");
                FrameReceipt(phase+"-culled",culled,culledHdr);
                PngCapture.Write(Path.Combine(output,phase+"-culled.png"),culled.ColorRgba,TranslucentExtent,TranslucentExtent);
                json.WriteStartObject();json.WriteString("pass",phase);json.WriteNumber("pixelCount",TranslucentExtent*TranslucentExtent);
                json.WriteNumber("differentHdrComponents",hdrDiff);json.WriteNumber("bound",1.5);
                json.WriteNumber("visibleWithBound",visible);json.WriteNumber("visibleWithoutBound",0);json.WriteEndObject();json.Flush();
            }
            json.WriteEndArray();

            var sun=RenderLight.Directional("plateSun",Vector3.UnitZ,Vector3.One,2,true);
            RenderShaderDefinition? litPlate=null;
            var litBuild=job.Build(c=>
            {
                var map=c.DirectionalShadow("plateSunMap","world",sun,ShadowProjection,32,.001f,0);
                var shader=new RenderShaderBuilder(RenderShaderKind.Material);
                var graph=shader.Graph;
                var glsl=GlslInputs.Material(graph,graph.Constant(0f));
                var rgba=glsl.CompileTranslucentMaterial("void main(){gl_FragColor=vec4(0.125,0.0,0.0,0.5);}");
                var surface=GlslOutputs.TranslucentMaterial(graph,rgba) with
                {BaseColor=graph.Constant(new Vector4(.4f,.5f,.6f,.5f),ShaderSemantic.LinearColor)};
                shader.SetLighting(new([sun]));
                litPlate=shader.BuildSurface("litPlate",MaterialLighting.Lit(graph,surface,shader.Shadow("plateSunDepth",map)));
                return Compose(c,litPlate);
            },windows,session.Capabilities);
            RequireTranslucent(litBuild.Succeeded,"MaterialLighting Cook: "+string.Join(", ",litBuild.Diagnostics));
            RenderSceneFrame LightingScene(bool cast)
                =>new RenderSceneBuilder().AddMesh(TranslucentQuad("background",.75f))
                    .AddMesh(TranslucentQuad("plate",.25f,1.5f))
                    .AddMesh(TranslucentQuad("caster",.5f,.5f))
                    .AddMaterial(Input(new string('a',64)).Scene.Materials[0] with {Id="bg",ProgramBinding=background.MaterialBinding("backgroundProgram")})
                    .AddMaterial(Input(new string('a',64)).Scene.Materials[0] with {Id="lit",Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=litPlate!.MaterialBinding(PlateProgram)})
                    .AddInstance("back","background","bg",Matrix4x4.Identity,1,false)
                    .AddInstance("litObj","plate","lit",Matrix4x4.Identity,2,false)
                    .AddInstance("casterObj","caster","bg",Matrix4x4.Identity,3,cast)
                    .AddCamera("view",ForwardCamera.Patch with{Ambient=0,LightIntensity=0})
                    .BuildFrame(Input(new string('a',64)).Binding,"view",shadowEnabled:false);
            var litScene=LightingScene(true);
            var litApply=session.TryApplyAuthoring(session.Revision,litBuild.RequirePlan(),settings,effects,litScene,"world",litBuild.MaterialPrograms);
            RequireTranslucent(litApply.Applied,"MaterialLighting Apply: "+string.Join(", ",litApply.AuthoringDiagnostics));
            if(litApply.PreviousTeardown is {} oldLit)A2Reclaimed(oldLit);
            var shadowed=session.Capture(litScene.ToForwardFrameInput());
            float[] shadowHdr=session.ReadPipelineTensor("extracted");
            _=session.Capture(LightingScene(false).ToForwardFrameInput());
            float[] litHdr=session.ReadPipelineTensor("extracted");
            int center=(64*TranslucentExtent+64)*4;
            RequireTranslucent(shadowHdr[center]==.1875f&&litHdr[center]>shadowHdr[center]+.05f,
                $"Directional light or shadow did not change the translucent plate: {litHdr[center]:R}/{shadowHdr[center]:R}");
            FrameReceipt("directional-shadow",shadowed,shadowHdr);
            PngCapture.Write(Path.Combine(output,"directional-shadow.png"),shadowed.ColorRgba,TranslucentExtent,TranslucentExtent);
            json.WriteStartObject("materialLighting");json.WriteNumber("shadowedRed",shadowHdr[center]);
            json.WriteNumber("unshadowedRed",litHdr[center]);json.WriteEndObject();json.Flush();

            var accepted=MovedScene(movedPlate);
            var built=Apply(movedPlate,accepted,moved);
            var active=session.Capture(accepted.ToForwardFrameInput());
            var activeHdr=session.ReadPipelineTensor("extracted");
            byte[] saved=job.SaveCurrent(session);
            File.WriteAllBytes(Path.Combine(output,"translucent.dpv"),saved);
            var package=built.MaterialPrograms!.Programs[PlateProgram];
            ExportTranslucentPackage(package,Path.Combine(output,"material"));
            RequireTranslucent(package.Manifest.SchemaVersion==10&&package.Fragment.IrSchemaVersion==42&&package.Vertex.IrSchemaVersion==41,
                "Unexpected translucent schema markers");
            var restored=DevelopmentPipelinePackage.Load(saved);
            RequireTranslucent(restored.MaterialPrograms!.Programs[PlateProgram].Fragment.NumericChecks==ShaderNumericChecks.FinalOutput,
                "Cold load changed the fragment numeric policy");
            RequireTranslucent(restored.MaterialPrograms.Programs[PlateProgram].ExportFiles().All(f=>package.ExportFiles()[f.Key].SequenceEqual(f.Value)),
                "Cold load changed the material products");
            using(var renderer=restored.CreateRenderer())
            {
                var frame=renderer.CaptureComposition(accepted,"world");
                RequireTranslucent(frame.ColorRgba.SequenceEqual(active.ColorRgba)&&renderer.ReadPipelineTensor("extracted").SequenceEqual(activeHdr),"Cold load changed the frame");
                var activeInput=accepted.ToForwardFrameInput();
                var withPlate=renderer.CapturePipelineDevelopment(activeInput);
                var opaqueOnly=renderer.CapturePipelineDevelopment(activeInput with
                { Scene=activeInput.Scene with { Instances=activeInput.Scene.Instances.Where(i=>i.ObjectId==1).ToArray() } });
                RequireTranslucent(withPlate.Depth.SequenceEqual(opaqueOnly.Depth)&&withPlate.ObjectIds.SequenceEqual(opaqueOnly.ObjectIds),
                    "Translucent output overwrote opaque depth or object IDs");
                renderer.Dispose();A2Reclaimed(renderer.Resources());
            }
            json.WriteBoolean("opaqueDepthAndIdsUnchanged",true);
            json.WriteNumber("fragmentSchema",package.Fragment.IrSchemaVersion);json.WriteNumber("vertexSchema",package.Vertex.IrSchemaVersion);
            json.WriteNumber("materialSchema",package.Manifest.SchemaVersion);json.WriteBoolean("coldHdrAndProductsIdentical",true);

            long revision=session.Revision;
            json.WriteStartArray("rejections");
            void AssertRejected(string label,string code,RenderingAuthoringDiagnostic diagnostic,bool hint,string? source=null,int line=0)
            {
                RequireTranslucent(diagnostic.Code==code&&(!hint||diagnostic.Message.Contains("TranslucentMaterial",StringComparison.Ordinal))&&
                    (source is null||diagnostic.Source?.File==source&&diagnostic.Source.Line==line),
                    $"{label} expected {code} at {source}:{line}, got {diagnostic}");
                RequireTranslucent(revision==session.Revision&&session.Capture(accepted.ToForwardFrameInput()).ColorRgba.SequenceEqual(active.ColorRgba)&&
                    session.ReadPipelineTensor("extracted").SequenceEqual(activeHdr)&&job.SaveCurrent(session).SequenceEqual(saved),label+" changed the accepted version");
                json.WriteStartObject();json.WriteString("case",label);json.WritePropertyName("diagnostic");
                RenderingAuthoringDiagnostics.WriteTo(json,diagnostic);
                json.WriteBoolean("revisionHdrImageAndSaveRetained",true);json.WriteEndObject();json.Flush();
            }
            void Reject(string label,string code,Func<RenderAuthoringComposer,RenderColor> compose,RenderSceneFrame? scene=null,
                bool hint=true,string? source=null,int line=0)
            {
                var result=job.TryApply(session,revision,scene??accepted,"world",settings,effects,compose,windows);
                RequireTranslucent(!result.Applied,label+" was accepted");
                if(result.Application?.CandidateTeardown is {} teardown)A2Reclaimed(teardown);
                AssertRejected(label,code,result.Diagnostics.FirstOrDefault(d=>d.Code==code)??result.Diagnostics.First(),hint,source,line);
            }
            void RejectContract(string label,string code,Action action)
            {
                try{action();throw new InvalidOperationException(label+" was accepted");}
                catch(RenderContractException error)
                {AssertRejected(label,code,RenderingAuthoringDiagnostics.Create(error.Code,error.Message),true);}
            }

            var identityPlate=TranslucentPlate("vec4(0.5,0.25,0.75,0.5)");
            var identityScene=TranslucentScene(identityPlate);
            Reject("straight-surface","MATERIAL_GLSL_TRANSLUCENT_BLEND_REQUIRED",c=>Compose(c,
                TranslucentPlate("vec4(1.0)",entry:MaterialShaderAuthoring.StraightAlphaEntryPoint("wrong"))));
            Reject("straight-instance","MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED",c=>Compose(c,movedPlate,moved),
                MovedScene(movedPlate,blend:ForwardMaterialBlend.AlphaBlend));
            Reject("opaque-instance","MATERIAL_PREMULTIPLIED_PROGRAM_BLEND_REQUIRED",c=>Compose(c,identityPlate),
                TranslucentScene(identityPlate,blend:ForwardMaterialBlend.Opaque));
            Reject("temporal","MATERIAL_TEMPORAL_SURFACE_ENTRY",c=>Compose(c,
                TranslucentPlate("vec4(1.0)",entry:MaterialShaderAuthoring.PremultipliedTemporalEntryPoint("wrong"))));
            Reject("legacy-premultiplied-vertex","MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED",c=>Compose(c,trigger,moved));
            Reject("masked-vertex","MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED",c=>Compose(c,
                MaskedShadowSurfaceForTranslucentProbe(),moved));
            Reject("grass-vertex","MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED",c=>
            {
                var shader=new RenderShaderBuilder(RenderShaderKind.Material);
                return Compose(c,shader.BuildSurface(RenderGrassWind.MaterialEntryPoint("wind"),shader.MaterialSurface()),moved);
            });
            RejectContract("gbuffer","GBUFFER_PREMULTIPLIED_SURFACE_UNSUPPORTED",
                ()=>MaterialShaderAuthoring.ValidateGBuffer(identityPlate.Program,MaterialShaderAuthoring.Vertex(),RenderGBufferLayout.Standard));
            Reject("deferred-layer","MATERIAL_GLSL_TRANSLUCENT_DEFERRED_UNSUPPORTED",c=>
            {
                c.Material(PlateProgram,identityPlate);
                var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
                var deferred=c.Deferred("geometry","world","view",lighting.BuildRadiance("lighting",lighting.Surface.Emission,false));
                return c.PremultipliedLayer("layer",deferred.Color,deferred.Depth,RenderSceneSelection.Include(2u));
            },identityScene);
            Reject("webgpu","TARGET_MATERIAL_SURFACE_UNSUPPORTED",_=>throw new RenderingAuthoringFailure(
                new RenderAuthoringMaterialProgram(PlateProgram,identityPlate.Program,MaterialShaderAuthoring.Vertex()).CheckWebGpu()
                    .Single(d=>d.Code=="TARGET_MATERIAL_SURFACE_UNSUPPORTED")),identityScene);
            RejectContract("shadow-cast","MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED",()=>TranslucentScene(identityPlate,cast:true));
            RejectContract("projective-world", "MATERIAL_PREMULTIPLIED_AFFINE_WORLD_REQUIRED",
                () => TranslucentScene(identityPlate, world: Matrix4x4.Identity with { M14 = .25f }));
            RejectContract("missing-named-program", "MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_NAMED_REQUIRED",
                () => TranslucentScene(identityPlate, defaults: true, ordered: true));
            RejectContract("unordered-two","MATERIAL_PREMULTIPLIED_SINGLE_INSTANCE_REQUIRED",()=>TranslucentScene(identityPlate,second:true));
            foreach(string invalid in new[]{"-0.25","1.25"})
            {
                var bad=TranslucentPlate("vec4(1.0, 0.5, 0.25, "+invalid+")");
                Reject("alpha-"+invalid,"MATERIAL_NONFINITE_RESULT",c=>Compose(c,bad),TranslucentScene(bad),false,"plate.frag.glsl",3);
            }
            foreach(bool separate in new[]{false,true})
            foreach(var mode in new[]{ShaderNumericChecks.PerNode,ShaderNumericChecks.FinalOutput})
            {
                var bad=TranslucentPlate("vec4(0.5,0.25,0.75,rgba.a/(rgba.x-rgba.x))",checks:mode,
                    uniforms:Vector4.Zero,declarations:"uniform vec4 rgba;");
                Reject($"fragment-{mode}-{separate}","MATERIAL_NONFINITE_RESULT",c=>Compose(c,bad,separate:separate),
                    TranslucentScene(bad,depth:separate?trigger:null,ordered:separate),false,"plate.frag.glsl",3);
            }
            foreach(bool separate in new[]{false,true})
            {
                var badVertex=Vertex(0,"void main() {\n    transformed = position + vec3(time / (time - time));\n}");
                var plate=TranslucentPlate("vec4(0.5,0.25,0.75,0.5)",badVertex);
                Reject("vertex-nonfinite-"+separate,"MATERIAL_NONFINITE_RESULT",c=>Compose(c,plate,badVertex,separate),
                    TranslucentScene(plate,depth:separate?trigger:null,ordered:separate),false,"plate.vert.glsl",2);
            }
            Reject("opaque-alpha-check","SHADER_GLSL_TYPE",_=>throw OpaqueAlphaDiagnostic(),hint:false,source:"opaque.frag.glsl",line:1);
            json.WriteEndArray();
            session.Dispose();var resources=session.Resources();A2Reclaimed(resources);
            json.WriteNumber("live",resources.Live);json.WriteNumber("allocationBytes",resources.AllocationBytes);
            json.WriteEndObject();
            Console.WriteLine("Passed translucent blend, vertex, culling, version and rejection proofs.");
            return 0;
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(output,"failure.txt"),error.ToString());
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static Exception OpaqueAlphaDiagnostic()
    {
        var graph=new ShaderGraphBuilder();
        try{_=GlslInputs.Material(graph,graph.Constant(0f)).CompileMaterial("void main(){gl_FragColor=vec4(1.0,0.0,0.0,0.5);}","opaque.frag.glsl");}
        catch(ShaderBuildException error){return error;}
        return new InvalidOperationException("Opaque alpha 0.5 was accepted.");
    }

    private static RenderShaderDefinition MaskedShadowSurfaceForTranslucentProbe()
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);
        return b.BuildSurface(MaterialShaderAuthoring.MaskedShadowEntryPoint("masked"),b.MaterialSurface());
    }
}
