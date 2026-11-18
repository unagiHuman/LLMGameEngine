using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string A3Program = "sampledPlate";
    private static readonly RenderTargetProfile A3Profile = new("glsl-vertex-fields", 1, "windows", ["forward-v1"],
        requiredFeatures:[ColorPipelinePlan.ForwardMaterialFieldCapability]);
    private const string A3VertexSource = """
        uniform sampler2D waves;
        void main() {
            ivec2 size = textureSize(waves, 0);
            vec2 sampleUv = uv * 0.75 + vec2(0.125);
            ivec2 point = ivec2(sampleUv * vec2(size));
            float heights = texture(waves, sampleUv).r + texture2D(waves, sampleUv).r
                + textureLod(waves, sampleUv, 0.0).r + texelFetch(waves, point, 0).r;
            transformed = position + vec3(heights * 0.25, 0.0, 0.0);
        }
        """;

    private static ShaderProgram A3Vertex(string source, float bound = 1.5f, string[]? extra = null,
        string? asset = null, bool unused = false)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Vertex(graph, graph.Constant(0f));
        if (asset is not null) glsl.BindResource(asset, graph.Texture2D(asset, ShaderSemantic.None));
        else glsl.BindResource("waves", graph.StorageBuffer("waves"));
        if (unused) glsl.BindResource("unused", graph.StorageBuffer("unused"));
        foreach (string name in extra ?? []) glsl.BindResource(name, graph.StorageBuffer(name));
        return graph.BuildVertex(glsl.CompileVertex(source, bound, "a3-plate.vert.glsl"));
    }

    private static RenderShaderDefinition A3Fragment(bool translucent, ShaderProgram? vertex = null,
        RenderStorageBuffer? field = null, string[]? samplers = null)
    {
        var build = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = build.Graph;
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        string declarations = "", red = "0.625";
        foreach (string name in samplers ?? [])
        {
            glsl.BindResource(name, build.Buffer(name, field!, TextureFilter.Nearest));
            declarations += "uniform sampler2D " + name + ";\n";
            red += " + texelFetch(" + name + ", ivec2(0), 0).b";
        }
        if (translucent && samplers is { Length: > 0 })
        {
            declarations += "uniform sampler2D opaqueColor;\n";
            red += " + (texture(opaqueColor,vScreenUv).r - 0.25)";
        }
        string source = declarations + "void main(){gl_FragColor=vec4(" + red + ",0.125,0.375," + (translucent ? "0.5" : "1.0") + ");}";
        var rgba = translucent ? glsl.CompileTranslucentMaterial(source, "a3-plate.frag.glsl", vertex)
            : vertex is null ? glsl.CompileMaterial(source, "a3-plate.frag.glsl")
            : glsl.CompileMaterial(source, "a3-plate.frag.glsl", vertex);
        return build.BuildSurface("sampledPlateFragment",
            translucent ? GlslOutputs.TranslucentMaterial(graph, rgba) : GlslOutputs.Material(graph, rgba));
    }

    private static RenderSceneFrame A3Scene(MaterialProgramBinding? plate, ForwardMesh mesh, bool translucent, float instanceMove = 0)
    {
        var material = Input(new string('a', 64)).Scene.Materials[0];
        var scene = new RenderSceneBuilder().AddMesh(TranslucentQuad("background", .75f))
            .AddMaterial(material with { Id = "backgroundMat", ProgramBinding = new MaterialProgramBinding("backgroundProgram") })
            .AddInstance("back", "background", "backgroundMat", Matrix4x4.Identity, 1, false);
        if (plate is not null)
            scene.AddMesh(mesh).AddMaterial(material with
            {
                Id = "plateMat", ProgramBinding = plate,
                Blend = translucent ? ForwardMaterialBlend.Premultiplied : ForwardMaterialBlend.Opaque,
                AuthorOrderedPremultiplied = translucent
            }).AddInstance("front", mesh.Id, "plateMat", Matrix4x4.CreateTranslation(instanceMove, 0, 0), 2, false);
        return scene.AddCamera("view", ForwardCamera.Patch with { Ambient=0, LightIntensity=0 })
            .BuildFrame(Input(new string('a', 64)).Binding, "view", shadowEnabled:false);
    }

    private static int GlslRenderTargetA3Probe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        try
        {
            var paths = TranslucentPaths(shaders) with { MaterialPackage = MaterialShaderPackage.Load(Path.Combine(shaders, "material-default", "package.json")) };
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            using var session = job.CreateSession(paths, TranslucentSettings, effects);
            var cases = new JsonArray();
            var teardowns = new JsonArray();
            var rejections = new JsonObject();
            var plate = TranslucentQuad("plate", .25f, .75f, -1.5f);
            var fullVertex = A3Vertex(A3VertexSource);
            var unused = A3Vertex(A3VertexSource, unused:true);
            RequireTranslucent(fullVertex.IrSchemaVersion == 46 && fullVertex.CanonicalJson == unused.CanonicalJson,
                "Unused numeric binding changed the vertex IR or entered the resource layout");
            RequireTranslucent(ShaderProgram.ParseJson(fullVertex.CanonicalJson).CanonicalJson == fullVertex.CanonicalJson,
                "Vertex field IR round trip");
            var noReads = A3Vertex("void main(){}");
            var bare = new ShaderGraphBuilder();
            RequireTranslucent(noReads.IrSchemaVersion == 41 && noReads.CanonicalJson ==
                bare.BuildVertex(GlslInputs.Vertex(bare, bare.Constant(0f)).CompileVertex("void main(){}", 1.5f, "a3-plate.vert.glsl")).CanonicalJson,
                "Declared but unused sampler changed the legacy vertex program");
            File.WriteAllText(Path.Combine(output,"vertex.ir.json"), fullVertex.CanonicalJson);
            var varyingWriter = cooker.Cook(TargetProgram("""
                void main() {
                    vec2 ij=gl_FragCoord.xy-vec2(0.5);
                    gl_FragColor=vec4(1.0+ij.x*0.125+ij.y*0.25,0.25,0.0,1.0);
                }
                """), RenderShaderKind.Compute).Package;
            var constantWriter = cooker.Cook(TargetProgram("void main(){gl_FragColor=vec4(1.5,0.25,0.0,1.0);}"),
                RenderShaderKind.Compute).Package;
            var background = LegacyPlate("a3Background", PlateBackground);
            RenderStorageBuffer Source(ColorPipelineBuilder resources, bool target, bool constant)
            {
                if (target)
                {
                    var field = resources.GlslTarget("waves", 2, 2);
                    resources.Compute("a3-source", constant ? constantWriter : varyingWriter, field);
                    return field;
                }
                float[] rgba = new float[16];
                for (int i=0; i<4; i++)
                {
                    rgba[4*i] = constant ? 1.5f : 1f + (i%2)*.125f + (i/2)*.25f;
                    rgba[4*i+1] = .25f;
                    rgba[4*i+3] = 1f;
                }
                return resources.DataTexture("waves",2,2,rgba,TextureFilter.Nearest);
            }

            RenderAuthoringBuildResult Build(Func<RenderAuthoringComposer,RenderColor> compose)
            {
                var build = job.Build(compose, A3Profile, session.Capabilities);
                RequireTranslucent(build.Succeeded, "Compose: " + string.Join(", ", build.Diagnostics));
                return build;
            }

            (PipelineFrameCapture Capture, float[] Hdr) Capture(ForwardRenderer renderer, MaterialProgramBinding? binding,
                ForwardMesh mesh, bool translucent, float offset = 0)
            {
                var frame = renderer.CaptureComposition(A3Scene(binding,mesh,translucent,offset), "world");
                return (frame, renderer.ReadPipelineTensor("extracted"));
            }

            void Compare(string label, (PipelineFrameCapture Capture, float[] Hdr) actual,
                (PipelineFrameCapture Capture, float[] Hdr) expected)
            {
                RequireTranslucent(actual.Capture.ColorRgba.AsSpan().SequenceEqual(expected.Capture.ColorRgba), label + " RGBA8 mismatch");
                RequireTranslucent(MemoryMarshal.AsBytes(actual.Hdr.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.Hdr.AsSpan())),
                    label + " HDR mismatch");
            }

            foreach (bool target in new[]{false,true})
            foreach (bool translucent in new[]{false,true})
            foreach (bool constant in new[]{false,true})
            {
                string label = (target?"target":"data") + "-" + (translucent?"translucent":"opaque") + "-" + (constant?"instance":"mesh");
                ShaderProgram vertex = constant ? fullVertex : A3Vertex(A3VertexSource,1.375f);
                ShaderProgram? zeroBound = constant ? A3Vertex(A3VertexSource,0) : null;
                MaterialProgramBinding? binding = null, reference = null, unbounded = null, opaqueInstance = null;
                // The target/translucent mesh case exercises both stages and all four field slots.
                bool mixed = target && translucent && !constant;
                string[] fragmentFields = mixed ? ["waves","fragmentA","fragmentB"] : [];
                if (mixed) vertex = A3Vertex(A3VertexSource.Replace("void main()","uniform sampler2D vertexOnly;\nvoid main()",StringComparison.Ordinal)
                    .Replace("heights * 0.25","heights * 0.25 + texelFetch(vertexOnly,ivec2(0),0).b",StringComparison.Ordinal),
                    1.375f, ["vertexOnly"]);

                var build = Build(c =>
                {
                    c.Material("backgroundProgram", background);
                    var field = Source(c.Resources,target,constant);
                    var samples = new Dictionary<string,ColorSampleBinding> { ["waves"]=ColorSampleBinding.Buffer(field,TextureFilter.Nearest) };
                    if (mixed) samples.Add("vertexOnly",ColorSampleBinding.Buffer(field,TextureFilter.Nearest));
                    binding = c.Material(A3Program,A3Fragment(translucent,vertex,field,fragmentFields),vertex,null,samples);
                    reference = c.Material("cpuPlate",A3Fragment(translucent));
                    if (constant && translucent)
                    {
                        // Stage 2b premultiplied instances require an identity transform.
                        // Use the exact opaque composite as the separate instance-move reference.
                        var composite = new Vector3(.625f,.125f,.375f)*.5f + PlateBackground*.5f;
                        opaqueInstance = c.Material("cpuInstance",LegacyPlate("a3OpaqueInstance",composite));
                    }
                    if (zeroBound is not null)
                        unbounded = c.Material("unbounded",A3Fragment(translucent,zeroBound),zeroBound,null,samples);
                    return c.Forward("geometry","world","view").Color;
                });
                var plan = build.RequirePlan();
                RequireTranslucent(plan.InspectMaterialInputs().Count(i=>i.ProgramId==A3Program)==(mixed?4:1), label + " field slots");
                var moved = plate with { Vertices = plate.Vertices.Select(v => v with
                    { Position = v.Position + new Vector3(1f + (v.Uv.X>.5f?.125f:0) + (v.Uv.Y>.5f?.25f:0), 0, 0) }).ToArray() };
                using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPrograms=build.MaterialPrograms },
                    TranslucentSettings, effects with { ColorPipeline=plan });
                var displaced = Capture(renderer,binding,plate,translucent);
                var constantMesh = plate with { Vertices = plate.Vertices.Select(v => v with
                    { Position = v.Position + new Vector3(1.5f,0,0) }).ToArray() };
                var cpu = constant && translucent
                    ? Capture(renderer,opaqueInstance,plate,false,1.5f)
                    : Capture(renderer,reference,constant?plate:moved,translucent,constant?1.5f:0);
                if(constant && translucent)
                    Compare(label+" translucent CPU mesh",displaced,Capture(renderer,reference,constantMesh,true));
                var empty = Capture(renderer,null,plate,translucent);
                Compare(label,displaced,cpu);
                int visible = Enumerable.Range(0,TranslucentExtent*TranslucentExtent)
                    .Count(i=>!displaced.Capture.ColorRgba.AsSpan(i*4,4).SequenceEqual(empty.Capture.ColorRgba.AsSpan(i*4,4)));
                RequireTranslucent(visible>0 && (!constant||visible==48*48), label + " expected visible plate");
                if (constant) Compare(label+" bound=0",Capture(renderer,unbounded,plate,translucent),empty);
                string nextAccess = mixed ? "vertex-fragment-read" : "vertex-shader-read";
                if (mixed) RequireTranslucent(displaced.Capture.Graph.Passes.Any(p=>p.Id=="transparent-pass"),
                    "Scene-aware translucent vertex did not use the split Forward phase");
                var barrier = displaced.Capture.ExecutedBarriers.Single(b => b.Plan.BeforePass=="shadow-pass" &&
                    b.Plan.ResourceId=="user-buffer-waves" && b.Plan.NextAccess==nextAccess);
                RequireTranslucent(barrier.Plan.SourceMask==(target?"shader-write":"transfer-write") &&
                    barrier.Plan.DestinationMask=="shader-read" && barrier.BufferHandle!=0, label + " vertex visibility barrier");
                PngCapture.Write(Path.Combine(output,label+".png"),displaced.Capture.ColorRgba,TranslucentExtent,TranslucentExtent);
                PngCapture.Write(Path.Combine(output,label+"-cpu.png"),cpu.Capture.ColorRgba,TranslucentExtent,TranslucentExtent);
                cases.Add((JsonNode)new JsonObject { ["case"]=label, ["pixels"]=TranslucentExtent*TranslucentExtent,
                    ["hdrComponents"]=displaced.Hdr.Length, ["visiblePixels"]=visible, ["visibleWithoutBound"]=constant?0:null,
                    ["fieldSlots"]=mixed?4:1, ["access"]=nextAccess, ["producerMask"]=barrier.Plan.SourceMask,
                    ["renderAllocationBytes"]=displaced.Capture.Resources.AllocationBytes,
                    ["forwardGpuMs"]=displaced.Capture.PassTimings.Single(t=>t.PassId=="forward-pass").GpuMilliseconds,
                    ["forwardCpuRecordMs"]=displaced.Capture.PassTimings.Single(t=>t.PassId=="forward-pass").CpuRecordMilliseconds,
                    ["transparentGpuMs"]=displaced.Capture.PassTimings.SingleOrDefault(t=>t.PassId=="transparent-pass")?.GpuMilliseconds,
                    ["targetComputeGpuMs"]=displaced.Capture.PassTimings.SingleOrDefault(t=>t.PassId=="user-a3-source")?.GpuMilliseconds });
                if (!target && !translucent && !constant)
                {
                    var saved = DevelopmentPipelinePackage.Create(paths.MaterialPackage!, null, TranslucentSettings,
                        paths, effects.EffectsCompute, plan, build.MaterialPrograms);
                    File.WriteAllBytes(Path.Combine(output,"vertex.dpv"),saved);
                    File.WriteAllText(Path.Combine(output,"vertex-plan.json"),ColorPipelineJson.Write(plan));
                    using var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
                    Compare("cold restored vertex",Capture(restored,binding,plate,translucent),displaced);
                    restored.Dispose();
                    Reclaim("vertex-restored",restored.Resources());
                }
                renderer.Dispose();
                Reclaim(label,renderer.Resources());
            }

            MaterialProgramBinding? accepted = null;
            RenderColor Accept(RenderAuthoringComposer c)
            {
                c.Material("backgroundProgram",background);
                var field = Source(c.Resources,false,true);
                accepted = c.Material(A3Program,A3Fragment(false,fullVertex),fullVertex,null,
                    new Dictionary<string,ColorSampleBinding>{{"waves",ColorSampleBinding.DataTexture(field)}});
                return c.Forward("geometry","world","view").Color;
            }
            var acceptedBuild = Build(Accept);
            var scene = A3Scene(accepted,plate,false);
            var applied = session.TryApplyAuthoring(session.Revision,acceptedBuild.RequirePlan(),TranslucentSettings,effects,scene,"world",acceptedBuild.MaterialPrograms);
            RequireTranslucent(applied.Applied,"Accept test material: " + applied.Code);
            var before = session.Capture(scene.ToForwardFrameInput()).ColorRgba;
            long revision = session.Revision;
            byte[] savedBefore = job.SaveCurrent(session);

            void Reject(string label, string code, Func<RenderAuthoringComposer,RenderColor> compose, string hint)
            {
                var result = job.TryApply(session,revision,scene,"world",TranslucentSettings,effects,compose,A3Profile);
                var diagnostic = result.Diagnostics.FirstOrDefault(d=>d.Code==code);
                RequireTranslucent(!result.Applied&&diagnostic is not null&&diagnostic.Message.Contains(hint,StringComparison.Ordinal)
                    && session.Revision==revision && job.SaveCurrent(session).AsSpan().SequenceEqual(savedBefore)
                    && session.Capture(scene.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(before),
                    label + " failed to reject and retain the active renderer: " + string.Join(", ",result.Diagnostics));
                rejections[label]=code;
            }
            foreach (string sceneName in new[]{"opaqueColor","opaqueViewDepth","iChannel0"})
                Reject(sceneName,"SHADER_GLSL_VERTEX_RESOURCE",c=>
                {
                    _=A3Vertex("uniform sampler2D "+sceneName+";void main(){transformed=position+texture("+sceneName+",uv).xyz;}");
                    return Accept(c);
                },"data textures and GLSL targets");
            foreach (string sceneName in new[]{"vScreenUv","vViewDepth"})
                Reject(sceneName,"SHADER_GLSL_VERTEX_RESOURCE",c=>
                {
                    _=A3Vertex("void main(){transformed=position+vec3("+sceneName+");}");
                    return Accept(c);
                },"data textures and GLSL targets");
            var local = A3Vertex("void main(){float vViewDepth=0.0;transformed=position+vec3(vViewDepth);}");
            RequireTranslucent(local.IrSchemaVersion==41 && local.Resources.Length==0,
                "An authored vertex local was treated as a scene input");
            Reject("rgba8","SHADER_GLSL_VERTEX_RESOURCE",c=>
            {
                _=A3Vertex("uniform sampler2D map;void main(){transformed=position+texture2D(map,uv).xyz;}",asset:"map");
                return Accept(c);
            },"data textures and GLSL targets");
            Reject("nonzero-lod","SHADER_GLSL_SAMPLE_LOD0",c=>
            {
                _=A3Vertex(A3VertexSource.Replace("sampleUv, 0.0","sampleUv, 1.0",StringComparison.Ordinal));
                return Accept(c);
            },"LOD 0");
            Reject("five-slots","MATERIAL_FIELD_CAPACITY",c=>
            {
                var field=Source(c.Resources,false,true);
                var fs=A3Fragment(false,fullVertex,field,["fragmentA","fragmentB","fragmentC","fragmentD"]);
                MaterialShaderAuthoring.Validate(fs.Program,fullVertex);
                return Accept(c);
            },"4 field sampler names");
            Reject("ordinary-buffer","MATERIAL_GLSL_VERTEX_FIELD_SOURCE",c=>
            {
                var field=c.Resources.StorageBuffer("ordinary",new(2,2));
                c.Material(A3Program,A3Fragment(false,fullVertex),fullVertex,null,
                    new Dictionary<string,ColorSampleBinding>{{"waves",ColorSampleBinding.Buffer(field)}});
                return c.Forward("geometry","world","view").Color;
            },"CPU data texture or a GLSL target");

            var coordinates = A3Coordinates(job,cooker,session,paths,effects,Reclaim);
            var bilinear = A3Bilinear(shaders,paths,cooker,output,Reclaim);
            var device = session.DeviceInfo.Name;
            session.Dispose();
            Reclaim("candidate-session",session.Resources());
            File.WriteAllText(Path.Combine(output,"summary.json"),new JsonObject { ["device"]=device, ["vertexSchema"]=46,
                ["vertex"]=cases, ["coordinates"]=coordinates, ["skeleton"]=bilinear, ["rejections"]=rejections,
                ["teardowns"]=teardowns }.ToJsonString(new(){WriteIndented=true}));
            Console.WriteLine($"GLSL_TARGET_A3_OK vertex={cases.Count} coordinates={coordinates.Count} skeleton={bilinear.Count} rejected={rejections.Count} reclaimed={teardowns.Count}");
            return 0;

            void Reclaim(string owner,ForwardNativeResources stats)
            {
                A2Reclaimed(stats);
                RequireTranslucent(stats.Created==stats.Destroyed,owner+" leaked native GPU objects");
                teardowns.Add((JsonNode)new JsonObject { ["owner"]=owner, ["created"]=stats.Created, ["destroyed"]=stats.Destroyed,
                    ["live"]=stats.Live, ["allocationBytes"]=stats.AllocationBytes });
            }
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(output,"failure.txt"),error.ToString());
            Console.Error.WriteLine(error);
            return 1;
        }
    }


private static JsonArray A3Coordinates(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, PipelineDevelopmentSession session,
        ForwardShaderPaths paths, RenderPipelineShaderPaths effects, Action<string,ForwardNativeResources> reclaim)
    {
        var observations = new JsonArray();
        string[] modes = ["fetch","uv","coords"];
        string[] reads = ["texelFetch(tPrev,ivec2(gl_FragCoord.xy),0)", "texture(tPrev,vUv)",
            "texture(tPrev,gl_FragCoord.xy/glslResolution)"];
        foreach (var (width,height) in new[]{(13,17),(8,4)})
        {
            var build = job.Build(c =>
            {
                var colors = c.Resources;
                for (int i=0;i<modes.Length;i++)
                {
                    string id = modes[i];
                    var buffer = colors.GlslTarget(id,width,height,previousFrame:"tPrev");
                    var graph = new ShaderGraphBuilder();
                    var glsl = GlslInputs.Pass(graph);
                    glsl.BindResource("tPrev",graph.StorageBuffer("tPrev"));
                    string code = $$"""
                        uniform sampler2D tPrev;
                        void main() {
                            vec2 cell=gl_FragCoord.xy-vec2(0.5);
                            vec4 previous={{reads[i]}};
                            vec4 seed=vec4(cell.x*0.125,cell.y*0.25,0.25-(cell.x+cell.y)*0.125,1.0);
                            gl_FragColor=previous.a==0.0?seed:previous;
                        }
                        """;
                    colors.Compute("read-"+id,cooker.Cook(graph.Build("readHistory",glsl.CompilePass(code)),RenderShaderKind.Compute).Package,buffer);
                }
                var coords = colors.GlslTarget("normalized",width,height);
                colors.Compute("normalized",cooker.Cook(TargetProgram(
                    "void main(){gl_FragColor=vec4(vUv,gl_FragCoord.xy/glslResolution);}"),RenderShaderKind.Compute).Package,coords);
                return c.Forward("geometry","world","view").Color;
            },RenderTargetProfile.WindowsLight,session.Capabilities);
            RequireTranslucent(build.Succeeded,"Coordinate composition: "+string.Join(", ",build.Diagnostics));
            using var renderer = ForwardRenderer.CreatePipeline(paths, TargetSettings, effects with { ColorPipeline=build.RequirePlan() });
            var input = DataScene(null).ToForwardFrameInput();
            for (int frame=1;frame<=2;frame++)
            {
                renderer.CapturePipeline(input);
                var samples = modes.Select(id=>renderer.ReadPipelineTensor("user-buffer-"+id)).ToArray();
                var normalized = renderer.ReadPipelineTensor("user-buffer-normalized");
                RequireTranslucent(samples.All(a=>a.Length==width*height*4)&&normalized.Length==width*height*4,"Coordinate dimensions");
                for (int y=0;y<height;y++)
                for (int x=0;x<width;x++)
                {
                    int o=(y*width+x)*4;
                    var expected=new Vector4(x*.125f,y*.25f,0.25f-(x+y)*.125f,1);
                    for(int ch=0;ch<4;ch++)
                    foreach(var sample in samples)
                        EqualData(sample[o+ch],expected[ch],$"{width}x{height}, frame {frame}, ({x},{y},{ch})");
                    EqualData(normalized[o],normalized[o+2],$"{width}x{height} normalized x");
                    EqualData(normalized[o+1],normalized[o+3],$"{width}x{height} normalized row");
                }
            }
            observations.Add((JsonNode)new JsonObject { ["width"]=width, ["height"]=height, ["componentsPerRead"]=width*height*4,
                ["coordinateComponents"]=width*height*2, ["frames"]=2, ["historyReadsPerFrame"]=3 });
            renderer.Dispose();
            reclaim($"coordinates-{width}x{height}",renderer.Resources());
        }
        return observations;
    }

    private static JsonArray A3Bilinear(string shaders,ForwardShaderPaths paths,ShaderDevelopmentCooker cooker,string output,
        Action<string,ForwardNativeResources> reclaim)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Post(graph);
        glsl.BindResource("targetImage",graph.StorageBuffer("targetImage"));
        var shader = glsl.CompilePost("""
            uniform sampler2D targetImage;
            void mainImage(out vec4 c,in vec2 p) {
                vec2 size=vec2(textureSize(targetImage,0));
                vec2 pos=floor(vec2(fract(vUv.x*2.0),vUv.y)*size)+vec2(0.75,0.875);
                c=textureLod(targetImage,pos/size,0.0);
            }
            ""","a3-skeleton-post.glsl");
        var post = cooker.Cook(graph.Build("skeletonTarget",GlslOutputs.Color(graph,shader)),RenderShaderKind.Color).Package;
        var writer = cooker.Cook(TargetProgram("""
            void main() {
                vec2 p=gl_FragCoord.xy-vec2(0.5);
                gl_FragColor=vec4((p.x-31.0)*0.125,(p.y-15.0)*0.25,(p.x+p.y)*0.0625,0.375);
            }
            """),RenderShaderKind.Compute).Package;
        var observations = new JsonArray();
        foreach(var address in new[]{TextureAddress.Clamp,TextureAddress.Repeat})
        {
            var skeleton = AuthorShaderComposition.Create(shaders,paths,paths.MaterialPackage!,post,null,colors=>
            {
                var buffer = colors.GlslTarget("targetImage",DataWidth,DataHeight,TextureFilter.Linear,address);
                colors.Compute("a3-bilinear-source",writer,buffer);
            });
            string plan = ColorPipelineJson.Write(skeleton.Pipeline.ColorPipeline!);
            string planPath=Path.Combine(output,$"skeleton-{address}-plan.json");
            File.WriteAllText(planPath,plan);
            RequireTranslucent(ColorPipelineJson.Write(ColorPipelineJson.Load(planPath))==plan,"Skeleton sampler plan round trip");
            using var renderer = ForwardRenderer.CreatePipeline(skeleton.Forward,DataSettings,skeleton.Pipeline);
            var capture = renderer.CapturePipeline(DataScene(null).ToForwardFrameInput());
            var values = renderer.ReadPipelineTensor("user-color-post");
            var source = renderer.ReadPipelineTensor("user-buffer-targetImage");
            RequireTranslucent(values.Length==DataOutputWidth*DataHeight*4 && source.Length==DataWidth*DataHeight*4,"Post dimensions");
            double maxError=0,maxAllowance=0;
            for(int y=0;y<DataHeight;y++)
            for(int x=0;x<DataWidth;x++)
            for(int ch=0;ch<4;ch++)
            {
                float Value(int col,int row)=>ch switch
                {
                    0=>(col-31)*.125f,1=>(row-15)*.25f,2=>(col+row)*.0625f,_=>.375f
                };
                int Edge(int value,int size)=>address==TextureAddress.Repeat?value%size:Math.Min(value,size-1);
                double a=Value(x,y),b=Value(Edge(x+1,DataWidth),y),
                    c=Value(x,Edge(y+1,DataHeight)),d=Value(Edge(x+1,DataWidth),Edge(y+1,DataHeight));
                EqualData(source[(y*DataWidth+x)*4+ch],(float)a,$"Bilinear source ({x},{y},{ch})");
                double expected=(a*.75+b*.25)*.625+(c*.75+d*.25)*.375;
                // Same as stage a1: 3 lerps, 3 binary32 rounded operations per lerp.
                double allowance=9d/(1<<24)*Math.Max(Math.Max(Math.Abs(a),Math.Abs(b)),Math.Max(Math.Abs(c),Math.Abs(d)));
                for (int copy=0;copy<2;copy++)
                {
                    double error=Math.Abs(values[(y*DataOutputWidth+x+copy*DataWidth)*4+ch]-expected);
                    RequireTranslucent(error<=allowance,$"{address} bilinear ({x},{y},{ch}): {error:R} > {allowance:R}");
                    maxError=Math.Max(maxError,error);
                }
                maxAllowance=Math.Max(maxAllowance,allowance);
            }
            PngCapture.Write(Path.Combine(output,$"skeleton-{address}.png"),capture.ColorRgba,DataOutputWidth,DataHeight);
            observations.Add((JsonNode)new JsonObject { ["address"]=address.ToString(), ["filter"]="Linear", ["components"]=values.Length,
                ["maxAbsoluteError"]=maxError, ["maxAllowance"]=maxAllowance, ["allowance"]="9*2^-24*maxAbs(four taps)" });
            renderer.Dispose();
            reclaim("skeleton-"+address,renderer.Resources());
        }
        return observations;
    }
}

