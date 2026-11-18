using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string A2ColorUniform = "uniform sampler2D opaqueColor;";
    private const string A2DepthUniform = "uniform sampler2D opaqueViewDepth;";
    private const float A2Near = .25f, A2Far = 32f, A2Front = 3f, A2Back = 4f;

    private static RenderSceneFrame SceneReadProbeScene(RenderShaderDefinition? plate, bool perspective=false,
        ForwardMaterialBlend blend=ForwardMaterialBlend.Premultiplied, bool culled=false)
    {
        Matrix4x4 projection=perspective?Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/2,1,A2Near,A2Far):
            Matrix4x4.CreateOrthographic(2,2,A2Near,A2Far);
        projection.M22=-projection.M22;
        var eye=new Vector3(0,0,4);
        var camera=ForwardCamera.Patch with{Eye=eye,ViewProjection=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*projection,
            Orthographic=!perspective,Ambient=0,LightIntensity=0};
        float scale=perspective?A2Back:1;
        var material=Input(new string('a',64)).Scene.Materials[0];
        var builder=new RenderSceneBuilder().AddCamera("view",camera)
            .AddMesh(TranslucentQuad("background",0,1.25f*scale))
            .AddMaterial(material with {Id="bg",ProgramBinding=new MaterialProgramBinding("backgroundProgram")})
            .AddInstance("backgroundObject","background","bg",Matrix4x4.Identity,1,false);
        if(plate is not null)
        {
            builder.AddMesh(TranslucentQuad("plate",1,perspective?A2Front*2.5f:2.5f,culled?100f:0))
                .AddMaterial(material with {Id="plate",Blend=blend,ProgramBinding=plate.MaterialBinding(PlateProgram)})
                .AddInstance("plateObject","plate","plate",Matrix4x4.Identity,2,false);
        }
        return builder.BuildFrame(Input(new string('a',64)).Binding,"view",shadowEnabled:false);
    }

    private static RenderShaderDefinition A2Background()
    {
        var builder=new RenderShaderBuilder(RenderShaderKind.Material);
        var graph=builder.Graph;
        var rgba=GlslInputs.Material(graph,graph.Constant(0f)).CompileMaterial(
            "void main(){gl_FragColor=vec4(0.25+vUv.x,0.125+vUv.y,1.5,1.0);}");
        return builder.BuildSurface("a2Background",GlslOutputs.Material(graph,rgba));
    }

    private static RenderShaderDefinition A2TypedPlate(bool opaque=false)
    {
        var builder=new RenderShaderBuilder(RenderShaderKind.Material);
        var graph=builder.Graph;
        var uv=builder.MaterialScreenUv();
        var color=graph.Sample(builder.MaterialOpaqueColor(),uv,graph.Constant(0f));
        var depth=graph.Sample(builder.MaterialOpaqueViewDepth(),uv,graph.Constant(0f));
        var gap=graph.Subtract(graph.Component(depth,0),builder.MaterialFragmentViewDepth());
        var witness=graph.Add(graph.Vector3(graph.Constant(0f),gap,graph.Component(depth,0)),
            graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
        var emission=graph.Add(graph.Rgb(color),witness);
        var surface=builder.MaterialSurface() with
        {
            BaseColor=graph.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor),
            Emission=emission
        };
        return opaque?builder.BuildSurface("a2Typed",surface):builder.BuildPremultipliedSurface("a2Typed",surface);
    }

    private static double A2DepthTolerance(string format,bool perspective)
    {
        // One device-format step covers quantization. Four binary32 steps at device Z
        // cover raster depth interpolation, inverse projection and fragment arithmetic.
        // Map that interval through the CPU projection, then normalize by the thickness.
        double quantum=format switch{"D32Sfloat"=>Math.ScaleB(1d,-23),"D16Unorm"=>1d/65535,
            _=>throw new InvalidOperationException("Unexpected depth format: "+format)};
        double epsilon=quantum+4*Math.ScaleB(1d,-23);
        double near=A2Near,far=A2Far;
        double device=perspective?far/(far-near)*(1-near/A2Back):(A2Back-near)/(far-near);
        double Linear(double d)=>perspective?near*far/(far-d*(far-near)):near+d*(far-near);
        return Math.Max(Linear(device+epsilon)-A2Back,A2Back-Linear(device-epsilon))/(A2Back-A2Front);
    }

    private static int GlslTranslucentA2Probe(string root,string shaders,string output)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        try
        {
            const int extent=TranslucentExtent;
            const int center=(64*extent+64)*4;
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            using var session=job.CreateSession(TranslucentPaths(shaders),TranslucentSettings,effects);
            var profile=RenderTargetProfile.WindowsLight;
            var background=A2Background();
            var cases=new List<JsonObject>();
            var rejections=new List<(string Label,RenderingAuthoringDiagnostic Diagnostic)>();
            int reclaimed=0;
            void Reclaimed(ForwardNativeResources resources)
            {
                A2Reclaimed(resources);
                RequireTranslucent(resources.Created==resources.Destroyed,"GPU create/destroy counts differ");
                reclaimed++;
            }

            RenderColor Compose(RenderAuthoringComposer composer,RenderShaderDefinition? plate)
            {
                composer.Material("backgroundProgram",background);
                if(plate is not null)composer.Material(PlateProgram,plate);
                return composer.Forward("geometry","world","view").Color;
            }
            RenderAuthoringBuildResult Apply(RenderShaderDefinition? material,RenderSceneFrame scene)
            {
                var applied=job.TryApply(session,session.Revision,scene,"world",TranslucentSettings,effects,
                    composer=>Compose(composer,material),profile);
                RequireTranslucent(applied.Applied,"A2 candidate failed: "+string.Join(", ",applied.Diagnostics));
                if(applied.Application?.PreviousTeardown is {} old)Reclaimed(old);
                return applied.Build!;
            }
            (PipelineFrameCapture Frame,float[] Hdr) Capture(RenderSceneFrame scene,string? image=null)
            {
                var frame=session.Capture(scene.ToForwardFrameInput());
                var hdr=session.ReadPipelineTensor("extracted");
                if(image is not null)
                {
                    PngCapture.Write(Path.Combine(output,image+".png"),frame.ColorRgba,extent,extent);
                    File.WriteAllBytes(Path.Combine(output,image+".f32"),MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
                }
                return (frame,hdr);
            }
            static void AssertInputs(ShaderProgram program,string[] resources,string[] inputs)
            {
                RequireTranslucent(program.Resources.Select(r=>r.Name).SequenceEqual(resources),"Unexpected scene resource declarations");
                RequireTranslucent(program.Parameters.Where(p=>p.Name is "screenUv" or "fragmentViewDepth")
                    .Select(p=>p.Name).Order(StringComparer.Ordinal).SequenceEqual(inputs),"Unexpected scene parameter declarations");
            }
            static void AssertCopies(PipelineFrameCapture frame,bool color,bool depth)
            {
                var ids=frame.Graph.Passes.Select(p=>p.Id).ToList();
                int opaque=ids.IndexOf("forward-pass"),alpha=ids.IndexOf("transparent-pass");
                foreach(var (expected,id,resource) in new[]{(color,"opaque-color-snapshot","opaque-color-copy"),(depth,"opaque-depth-snapshot","opaque-depth")})
                {
                    int copy=ids.IndexOf(id);
                    RequireTranslucent((copy>=0)==expected&&frame.Graph.Resources.Any(r=>r.Id==resource)==expected,
                        "Snapshot pass or graph resource demand: "+id);
                    if(expected)RequireTranslucent(opaque<copy&&copy<alpha,"Snapshot must run between opaque and transparent draws");
                }
                RequireTranslucent((alpha>=0)==(color||depth),"Unnecessary transparent pass");
            }
            static string[] Passes(PipelineFrameCapture frame)=>frame.Graph.Passes.Select(p=>p.Id).ToArray();
            static JsonArray PassList(PipelineFrameCapture frame)=>new(Passes(frame).Select(p=>(JsonNode?)JsonValue.Create(p)).ToArray());

            var opaqueScene=SceneReadProbeScene(null);
            Apply(null,opaqueScene);
            var reference=Capture(opaqueScene,"opaque-only");
            RequireTranslucent(reference.Hdr[center+2]==1.5f&&reference.Hdr[2]==.04f,
                "The opaque reference must contain unclamped HDR and the clear color");
            var device=session.DeviceInfo.ToString();
            AssertCopies(reference.Frame,false,false);

            var unused=TranslucentPlate("vec4(1.0)",declarations:A2ColorUniform+"\n"+A2DepthUniform);
            AssertInputs(unused.Program,[],[]);
            RequireTranslucent(unused.Program.IrSchemaVersion==42,"Unused GLSL names changed the stage a1 schema");
            var legacyBuilder=new ShaderGraphBuilder();
            var legacyGlsl=GlslInputs.Material(legacyBuilder,legacyBuilder.Constant(0f));
            legacyGlsl.Bind("opaqueColor",legacyBuilder.Constant(.5f));
            var legacyRgba=legacyGlsl.CompileMaterial("""
                uniform float opaqueColor;
                const float vViewDepth=0.25;
                void main(){gl_FragColor=vec4(opaqueColor,vViewDepth,0.0,1.0);}
                """);
            var legacyProgram=legacyBuilder.BuildSurface("legacyNames",GlslOutputs.Material(legacyBuilder,legacyRgba));
            AssertInputs(legacyProgram,[],[]);
            var postGraph=new ShaderGraphBuilder();
            _=GlslInputs.Post(postGraph).CompilePost("""
                const float vViewDepth=0.25;
                void mainImage(out vec4 c,in vec2 p){c=vec4(vViewDepth);}
                """);

            foreach(var (name,sample,offsetX,offsetY) in new[]{
                ("own-uv","texture2D(opaqueColor,vScreenUv)",0,0),
                ("offset-uv","texture(opaqueColor,vScreenUv+vec2(0.125,0.0625))",16,8),
                ("linear-clamp","textureLod(opaqueColor,vScreenUv+vec2(0.00390625,0.0),0.0)",0,0),
                ("outside-clamp","texture2D(opaqueColor,vScreenUv+vec2(-2.0,2.0))",0,0)})
            {
                var plate=TranslucentPlate("vec4("+sample+".rgb,1.0)",declarations:A2ColorUniform+"\n"+A2DepthUniform);
                AssertInputs(plate.Program,["opaqueColor"],["screenUv"]);
                var scene=SceneReadProbeScene(plate);
                Apply(plate,scene);
                var captured=Capture(scene,name);
                AssertCopies(captured.Frame,true,false);
                int pixels=0;
                float maxDifference=0;
                for(int y=0;y<extent;y++)
                for(int x=0;x<extent;x++)
                {
                    int sx=Math.Clamp(x+offsetX,0,extent-1),sy=Math.Clamp(y+offsetY,0,extent-1);
                    if(name=="outside-clamp"){sx=0;sy=extent-1;}
                    int take=(sy*extent+sx)*4;
                    int next=(sy*extent+Math.Min(sx+1,extent-1))*4;
                    int put=(y*extent+x)*4;
                    for(int ch=0;ch<3;ch++)
                    {
                        float expected=reference.Hdr[take+ch];
                        if(name=="linear-clamp")expected+=(reference.Hdr[next+ch]-expected)*.5f;
                        float actual=captured.Hdr[put+ch];
                        maxDifference=Math.Max(maxDifference,Math.Abs(actual-expected));
                        // The half-texel interpolation has one extra rounded add or FMA.
                        float tolerance=name=="linear-clamp"?MathF.BitIncrement(expected)-expected:0;
                        RequireTranslucent(Math.Abs(actual-expected)<=tolerance,$"{name} at {x},{y},{ch}: {actual:R} vs {expected:R}");
                    }
                    pixels++;
                }
                cases.Add(new(){["name"]=name,["pixels"]=pixels,["maxDifference"]=maxDifference,["passes"]=PassList(captured.Frame)});
                Console.WriteLine($"{name}: {pixels} RGB pixels, max difference {maxDifference:R}");

                if(name=="own-uv")
                {
                    var owner=captured.Frame.Resources;
                    var without=Capture(opaqueScene);
                    AssertCopies(without.Frame,false,false);
                    var culled=Capture(SceneReadProbeScene(plate,culled:true));
                    AssertCopies(culled.Frame,false,false);
                    RequireTranslucent(Passes(without.Frame).SequenceEqual(Passes(reference.Frame))&&
                        without.Frame.Graph.Resources.SequenceEqual(reference.Frame.Graph.Resources)&&
                        without.Frame.ColorRgba.SequenceEqual(reference.Frame.ColorRgba)&&without.Hdr.SequenceEqual(reference.Hdr)&&
                        culled.Frame.ColorRgba.SequenceEqual(reference.Frame.ColorRgba)&&culled.Hdr.SequenceEqual(reference.Hdr)&&
                        owner.AllocationBytes>without.Frame.Resources.AllocationBytes,"Removing or culling the reader retained a snapshot or changed output");
                    var back=Capture(scene);
                    AssertCopies(back.Frame,true,false);
                    RequireTranslucent(back.Hdr.SequenceEqual(captured.Hdr)&&back.Frame.ColorRgba.SequenceEqual(captured.Frame.ColorRgba),
                        "Reacquired color snapshot changed output");
                    cases.Add(new(){["name"]="color-reader-switch",["withBytes"]=owner.AllocationBytes,["withoutBytes"]=without.Frame.Resources.AllocationBytes,
                        ["culledBytes"]=culled.Frame.Resources.AllocationBytes,["againBytes"]=back.Frame.Resources.AllocationBytes,
                        ["graphResourcesPassesHdrAndImageIdentical"]=true});
                }
            }

            var depthPlate=TranslucentPlate("vec4(textureLod(opaqueViewDepth,vScreenUv,0.0).r-vViewDepth,vViewDepth,texture2D(opaqueViewDepth,vScreenUv).r,1.0)",
                declarations:A2DepthUniform);
            AssertInputs(depthPlate.Program,["opaqueViewDepth"],["fragmentViewDepth","screenUv"]);
            Apply(depthPlate,SceneReadProbeScene(depthPlate));
            string depthFormat="";
            foreach(bool perspective in new[]{false,true})
            {
                string name=perspective?"perspective-depth":"orthographic-depth";
                var scene=SceneReadProbeScene(depthPlate,perspective);
                var capture=Capture(scene,name);
                AssertCopies(capture.Frame,false,true);
                var package=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
                using var renderer=package.CreateRenderer();
                var input=scene.ToForwardFrameInput();
                var full=renderer.CapturePipelineDevelopment(input);
                depthFormat=full.DepthFormat;
                double tolerance=A2DepthTolerance(depthFormat,perspective);
                float maxRelativeError=0,maxFragmentError=0;
                int solid=0,empty=0;
                for(int i=0;i<full.ObjectIds.Length;i++)
                {
                    if(full.ObjectIds[i]==1)
                    {
                        float error=Math.Abs(capture.Hdr[i*4]-(A2Back-A2Front))/(A2Back-A2Front);
                        maxRelativeError=Math.Max(maxRelativeError,error);
                        maxFragmentError=Math.Max(maxFragmentError,Math.Abs(capture.Hdr[i*4+1]-A2Front)/A2Front);
                        RequireTranslucent(error<=tolerance&&maxFragmentError<=tolerance,
                            $"{name}: thickness {capture.Hdr[i*4]:R}, fragment {capture.Hdr[i*4+1]:R}, relative tolerance {tolerance:R}");
                        solid++;
                    }
                    else
                    {
                        RequireTranslucent(full.ObjectIds[i]==0&&capture.Hdr[i*4+2]==1e6f,
                            $"{name}: uncovered depth {capture.Hdr[i*4+2]:R} at {i}");
                        empty++;
                    }
                }
                RequireTranslucent(solid>=16&&empty>=16,"Depth test did not exercise both opaque and clear depth");
                RequireTranslucent(full.ColorRgba.SequenceEqual(capture.Frame.ColorRgba),"Restored depth program changed the image");
                var sourceDepth=full.NativeBindings.Single(b=>b.AssetId=="opaque-depth");
                var noReader=renderer.CapturePipelineDevelopment(input with
                {Scene=input.Scene with{Instances=input.Scene.Instances.Where(i=>i.ObjectId!=2).ToArray()}});
                RequireTranslucent(!noReader.NativeBindings.Any(b=>b.AssetId=="opaque-depth")&&
                    full.Resources.AllocationBytes>noReader.Resources.AllocationBytes,"View depth copy stayed allocated after the reader disappeared");
                renderer.Dispose();Reclaimed(renderer.Resources());
                cases.Add(new(){["name"]=name,["format"]=depthFormat,["solid"]=solid,["empty"]=empty,["relativeTolerance"]=tolerance,
                    ["maxRelativeError"]=maxRelativeError,["maxFragmentError"]=maxFragmentError,["emptyValue"]=1e6,
                    ["expectedThickness"]=A2Back-A2Front,["centerThickness"]=capture.Hdr[center],
                    ["snapshotLogicalBytes"]=sourceDepth.LogicalBytes,["passes"]=PassList(capture.Frame)});
                Console.WriteLine($"{name}: {solid} thickness pixels, relative error {maxRelativeError:R} / {tolerance:R}; {empty} empty pixels at 1e6");
            }

            var nearestPlate=TranslucentPlate("vec4(texture2D(opaqueViewDepth,vScreenUv+vec2(0.1298828125,0.0625)).rrr,1.0)",declarations:A2DepthUniform);
            var nearestScene=SceneReadProbeScene(nearestPlate);
            Apply(nearestPlate,nearestScene);
            var nearest=Capture(nearestScene);
            double nearestTolerance=A2DepthTolerance(depthFormat,false);
            RequireTranslucent(Math.Abs(nearest.Hdr[(56*extent+86)*4]-A2Back)<=nearestTolerance&&nearest.Hdr[(56*extent+87)*4]==1e6f,
                "An offset nearest sample interpolated or used the wrong opaque texel");
            cases.Add(new(){["name"]="nearest-offset",["inside"]=nearest.Hdr[(56*extent+86)*4],["outside"]=nearest.Hdr[(56*extent+87)*4]});

            var typed=A2TypedPlate();
            var accepted=SceneReadProbeScene(typed);
            var build=Apply(typed,accepted);
            var active=Capture(accepted,"typed-color-and-depth");
            AssertCopies(active.Frame,true,true);
            RequireTranslucent(active.Hdr[center]==reference.Hdr[center]&&
                Math.Abs(active.Hdr[center+1]-reference.Hdr[center+1]-(A2Back-A2Front))<=A2DepthTolerance(depthFormat,false)&&
                Math.Abs(active.Hdr[center+2]-reference.Hdr[center+2]-A2Back)<=A2DepthTolerance(depthFormat,false),
                "Public C# sampling did not match the opaque reference");
            byte[] saved=job.SaveCurrent(session);
            File.WriteAllBytes(Path.Combine(output,"scene-read.dpv"),saved);
            var packageA2=build.MaterialPrograms!.Programs[PlateProgram];
            RequireTranslucent(packageA2.Manifest.SchemaVersion==14&&packageA2.Fragment.IrSchemaVersion==43&&
                depthPlate.Program.IrSchemaVersion==43,"Missing scene resource schema markers");
            ExportTranslucentPackage(packageA2,Path.Combine(output,"material"));
            var restored=DevelopmentPipelinePackage.Load(saved);
            RequireTranslucent(restored.MaterialPrograms!.Programs[PlateProgram].ExportFiles().All(file=>
                packageA2.ExportFiles()[file.Key].AsSpan().SequenceEqual(file.Value)),"Portable package changed cooked outputs");
            using(var renderer=restored.CreateRenderer())
            {
                var replay=renderer.CapturePipelineDevelopment(accepted.ToForwardFrameInput());
                RequireTranslucent(replay.ColorRgba.SequenceEqual(active.Frame.ColorRgba)&&renderer.ReadPipelineTensor("extracted").SequenceEqual(active.Hdr),
                    "Restored scene read changed HDR or PNG");
                var nativeCopies=replay.NativeBindings.Where(b=>b.AssetId is "opaque-depth" or "opaque-color-copy").ToArray();
                RequireTranslucent(nativeCopies.Length==2,"Missing snapshot ownership");
                var bytes=new JsonObject();
                foreach(var copy in nativeCopies)bytes[copy.AssetId]=copy.LogicalBytes;
                cases.Add(new(){["name"]="typed-color-and-depth",["resourceBytes"]=bytes,
                    ["passes"]=PassList(active.Frame),["exactPortableRestore"]=true});
                renderer.Dispose();Reclaimed(renderer.Resources());
            }

            long revision=session.Revision;
            void Reject(string label,string code,string hint,Func<RenderAuthoringComposer,RenderColor> candidate,RenderSceneFrame? scene=null)
            {
                var rejected=job.TryApply(session,revision,scene??accepted,"world",TranslucentSettings,effects,candidate,profile);
                var diagnostic=rejected.Diagnostics.FirstOrDefault(d=>d.Code==code);
                RequireTranslucent(!rejected.Applied&&diagnostic is not null&&diagnostic.Message.Contains(hint,StringComparison.Ordinal),
                    $"{label}: expected {code} with {hint}, got {string.Join(", ",rejected.Diagnostics)}");
                var retained=Capture(accepted);
                RequireTranslucent(session.Revision==revision&&retained.Frame.ColorRgba.SequenceEqual(active.Frame.ColorRgba)&&
                    retained.Hdr.SequenceEqual(active.Hdr)&&Passes(retained.Frame).SequenceEqual(Passes(active.Frame))&&
                    job.SaveCurrent(session).SequenceEqual(saved)&&retained.Frame.Resources.Created==active.Frame.Resources.Created&&
                    retained.Frame.Resources.Live==active.Frame.Resources.Live&&retained.Frame.Resources.AllocationBytes==active.Frame.Resources.AllocationBytes,
                    label+" changed the accepted scene-read version");
                if(rejected.Application?.CandidateTeardown is {} resources)Reclaimed(resources);
                rejections.Add((label,diagnostic!));
            }
            foreach(string resource in new[]{"opaqueColor","opaqueViewDepth"})
            {
                Reject("opaque-glsl-"+resource,"MATERIAL_SCENE_READ_TRANSLUCENT_REQUIRED","TranslucentMaterial",composer=>{
                    var graph=new ShaderGraphBuilder();
                    _=GlslInputs.Material(graph,graph.Constant(0f)).CompileMaterial(
                        $"uniform sampler2D {resource}; void main(){{gl_FragColor=texture2D({resource},vScreenUv);}}","a2-opaque.glsl");
                    throw new InvalidOperationException("Opaque GLSL read was accepted");
                });
                Reject("vertex-"+resource,"SHADER_GLSL_VERTEX_RESOURCE","cannot read resources",composer=>{
                    var graph=new ShaderGraphBuilder();
                    _=GlslInputs.Vertex(graph,graph.Constant(0f)).CompileVertex(
                        $"uniform sampler2D {resource}; void main(){{transformed=position+texture2D({resource},uv).xyz;}}",0,"a2-vertex.glsl");
                    throw new InvalidOperationException("Vertex scene read was accepted");
                });
            }
            Reject("opaque-csharp","MATERIAL_SCENE_READ_TRANSLUCENT_REQUIRED","TranslucentMaterial",c=>Compose(c,A2TypedPlate(opaque:true)));
            Reject("opaque-instance","MATERIAL_PREMULTIPLIED_PROGRAM_BLEND_REQUIRED","TranslucentMaterial",c=>Compose(c,typed),
                SceneReadProbeScene(typed,blend:ForwardMaterialBlend.Opaque));
            Reject("gbuffer","GBUFFER_PREMULTIPLIED_SURFACE_UNSUPPORTED","TranslucentMaterial",composer=>{
                MaterialShaderAuthoring.ValidateGBuffer(typed.Program,MaterialShaderAuthoring.Vertex(),RenderGBufferLayout.Standard);
                throw new InvalidOperationException("GBuffer accepted a scene reader");
            });
            Reject("deferred-csharp","PREMULTIPLIED_LAYER_TEMPORAL_OR_OPAQUE_SAMPLE_UNSUPPORTED","TranslucentMaterial",c=>{
                c.Material(PlateProgram,typed);
                var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
                var deferred=c.Deferred("geometry","world","view",lighting.BuildRadiance("lighting",lighting.Surface.Emission,false));
                return c.PremultipliedLayer("layer",deferred.Color,deferred.Depth,RenderSceneSelection.Include(2u));
            });
            Reject("deferred-glsl","MATERIAL_GLSL_TRANSLUCENT_DEFERRED_UNSUPPORTED","TranslucentMaterial",c=>{
                c.Material(PlateProgram,depthPlate);
                var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
                return c.Deferred("geometry","world","view",lighting.BuildRadiance("lighting",lighting.Surface.Emission,false)).Color;
            },SceneReadProbeScene(depthPlate));
            Reject("webgpu","TARGET_MATERIAL_SURFACE_UNSUPPORTED","TranslucentMaterial",_=>throw new RenderingAuthoringFailure(
                new RenderAuthoringMaterialProgram(PlateProgram,depthPlate.Program,MaterialShaderAuthoring.Vertex()).CheckWebGpu()
                    .Single(d=>d.Code=="TARGET_MATERIAL_SURFACE_UNSUPPORTED")));
            Reject("post","SHADER_GLSL_POST_SCENE_INPUT","iChannel0",composer=>{
                var graph=new ShaderGraphBuilder();
                _=GlslInputs.Post(graph).CompilePost(A2ColorUniform+"\nvoid mainImage(out vec4 c,in vec2 p){c=vec4(1.0);}","a2-post.glsl");
                throw new InvalidOperationException("Post accepted the opaqueColor declaration");
            });
            session.Dispose();var retired=session.Resources();Reclaimed(retired);
            using var stream=File.Create(Path.Combine(output,"summary.json"));
            using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
            writer.WriteStartObject();
            writer.WriteString("device",device);
            writer.WriteNumber("fragmentSchema",packageA2.Fragment.IrSchemaVersion);
            writer.WriteNumber("materialSchema",packageA2.Manifest.SchemaVersion);
            writer.WriteNumber("unchangedUnusedGlslSchema",unused.Program.IrSchemaVersion);
            writer.WriteBoolean("legacyGlslNamesRetained",true);
            writer.WriteStartArray("cases");
            foreach(var measurement in cases)measurement.WriteTo(writer);
            writer.WriteEndArray();
            writer.WriteStartArray("rejections");
            foreach(var (label,diagnostic) in rejections)
            {
                writer.WriteStartObject();writer.WriteString("case",label);writer.WritePropertyName("diagnostic");
                RenderingAuthoringDiagnostics.WriteTo(writer,diagnostic);
                writer.WriteBoolean("oldVersionKept",true);writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteNumber("ownersReclaimed",reclaimed);
            writer.WriteNumber("live",retired.Live);
            writer.WriteNumber("allocationBytes",retired.AllocationBytes);
            writer.WriteEndObject();writer.Flush();
            Console.WriteLine($"Passed scene reads, {rejections.Count} retained-version rejections, and {reclaimed} fully reclaimed owners.");
            return 0;
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(output,"failure.txt"),error.ToString());
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
