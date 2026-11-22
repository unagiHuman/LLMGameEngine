using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int MipImageWidth = 256, MipImageHeight = 160;
    private const string MipProgram = "mipGround";
    private static readonly RenderPipelineSettings MipSettings = new(MipImageWidth,MipImageHeight,MipImageWidth,MipImageHeight);

    private static ForwardFrameInput MipScene(MaterialProgramLibrary library, float move = 0)
    {
        Vector3 eye = new(move, 1.4f, 3);
        Vector3 focus = new(move, .3f, -7);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.88f, MipImageWidth/(float)MipImageHeight, .1f, 120);
        projection.M22 = -projection.M22;
        var camera = ForwardCamera.Create(eye,focus,new(5,9,4),Vector3.Zero) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye,focus,Vector3.UnitY)*projection
        };
        string hash = new('a',64);
        ForwardVertex[] vertices =
        [
            new(new(-60,0,2.95f),Vector3.UnitY,new(-60,2.95f)), new(new(60,0,2.95f),Vector3.UnitY,new(60,2.95f)),
            new(new(-60,0,-95),Vector3.UnitY,new(-60,-95)), new(new(60,0,-95),Vector3.UnitY,new(60,-95))
        ];
        var ground = new ForwardMesh("mip-ground",vertices,[0,1,2,2,1,3],hash,"GlslNumericTextureProbe");
        var material = Input(hash).Scene.Materials[0] with { Id = "mip-material", ProgramBinding = library.Defaults[MipProgram] };
        return new RenderSceneBuilder().AddCamera("view",camera).AddMesh(ground).AddMaterial(material)
            .AddInstance("ground",ground.Id,material.Id,Matrix4x4.Identity,1,false)
            .BuildFrame(Input(hash).Binding,"view",shadowEnabled:false).ToForwardFrameInput();
    }

    private static int GlslNumericTextureProbe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        try
        {
            var basePaths = TranslucentPaths(shaders);
            var fallback = MaterialShaderPackage.Load(Path.Combine(shaders,"material-default","package.json"));
            var effects = Path.Combine(shaders,"effects.comp.spv");
            using var cooker = new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var results = new JsonObject();
            foreach (string name in new[] { "base", "mip", "implicit" })
            {
                var targets = new ColorPipelineBuilder();
                bool mips = name != "base", implicitLod = name == "implicit";
                const int textureWidth = 128, textureHeight = 128;
                var pixels = new float[textureWidth*textureHeight*4];
                for (int i = 0; i < pixels.Length/4; i++)
                {
                    int x = i%textureWidth, y = i/textureWidth;
                    float wave = .125f + .75f * ((x/2+y/2)%2);
                    pixels[4*i] = wave; pixels[4*i+1] = wave*.72f; pixels[4*i+2] = wave*.46f; pixels[4*i+3] = 1;
                }
                pixels[0] = .1234567f;
                var detail = targets.DataTexture("detail",textureWidth,textureHeight,pixels,
                    mips?TextureMipFilter.Linear:TextureMipFilter.None,TextureFilter.Linear,TextureAddress.Repeat,
                    mips?RenderBufferFormat.Rgba16Float:RenderBufferFormat.Rgba32Float);
                var sky = targets.GlslTarget("sky",5,3,TextureFilter.Nearest,TextureAddress.Clamp,
                    mips?TextureMipFilter.Linear:TextureMipFilter.None,mips?RenderBufferFormat.Rgba16Float:RenderBufferFormat.Rgba32Float);
                var sg = new ShaderGraphBuilder();
                var skyCompiler = GlslInputs.Pass(sg);
                if (mips) skyCompiler.BindResource("detail",detail.Sampler(sg,"detail"));
                var rawSky = skyCompiler.CompilePass((mips ? "uniform sampler2D detail;\n" : "") + """
                    void main(){
                        vec2 p=floor(gl_FragCoord.xy);
                        gl_FragColor=vec4((p.x+p.y*5.0)*0.0625,
                    """ + (mips ? "texture(detail,vUv).a*0.125" : "0.125") + """
                        ,0.25,1.0);
                    }
                    """, "mip-sky.glsl");
                if (mips) RequireImplicitLodWarning(skyCompiler);
                var skyShader = cooker.Cook(sky.BuildGlslPass(sg,"skyBake",rawSky),RenderShaderKind.Compute).Package;
                targets.Compute("sky",skyShader,sky,RenderComputeUpdateMode.WhenInputsChange,samples:mips
                    ? new Dictionary<string,ColorSampleBinding> { ["detail"] = ColorSampleBinding.DataTexture(detail) } : null);

                var state = targets.GlslTarget("state",1,1,format:mips?RenderBufferFormat.Rgba16Float:RenderBufferFormat.Rgba32Float,
                    previousFrame:"previous",initial:new(.1234567f,.25f,.5f,1));
                var hg = new ShaderGraphBuilder();
                var ping = GlslInputs.Pass(hg);
                ping.BindResource("previous",state.PreviousFrame!.Sampler(hg,"previous"));
                var next = ping.CompilePass("""
                    uniform sampler2D previous;
                    void main(){gl_FragColor=textureLod(previous,vec2(0.5),0.0)+vec4(0.125,0.0,0.0,0.0);}
                    ""","mip-history.glsl");
                targets.Compute("state",cooker.Cook(state.BuildGlslPass(hg,"halfHistory",next),RenderShaderKind.Compute).Package,state);

                var vg = new ShaderGraphBuilder();
                var vertexCompiler = GlslInputs.Vertex(vg,vg.Constant(0f));
                vertexCompiler.BindResource("sky",sky.Sampler(vg,"sky"));
                string level = mips ? "2" : "0";
                string vertexSample = mips ? "+texture2D(sky,vec2(0.5)).g" : "";
                var vertex = vg.BuildVertex(vertexCompiler.CompileVertex(
                    "uniform sampler2D sky; void main(){transformed=position+vec3(0.0,(texelFetch(sky,ivec2(0),"+level+").r"+vertexSample+")*0.00001,0.0);}",
                    .001f,"mip-ground.vert"));
                if (mips) RequireImplicitLodWarning(vertexCompiler);
                var mg = new ShaderGraphBuilder();
                var materialCompiler = GlslInputs.Material(mg,mg.Constant(0f));
                materialCompiler.BindResource("detail",detail.Sampler(mg,"detail"));
                string sample = mips && !implicitLod
                    ? "textureLod(detail,sampleUv,clamp(log(max(length(vWorldPosition.xz)*0.4,1.0))*1.442695,0.0,7.0))"
                    : "texture(detail,sampleUv)";
                var color = materialCompiler.CompileMaterial("""
                    uniform sampler2D detail;
                    void main() {
                        vec2 sampleUv=vWorldPosition.xz*0.12;
                        gl_FragColor=vec4(
                    """ + sample + ".rgb,1.0);}", "mip-ground.frag",vertex);
                var material = cooker.CookMaterial(mg.BuildSurface("mipGroundFragment",GlslOutputs.Material(mg,color)),vertex).Package;
                RequireTranslucent((material.Fragment.IrSchemaVersion==50)==implicitLod,"Fragment derivative schema");
                targets.MaterialField(MipProgram,"detail",detail,TextureFilter.Linear,TextureAddress.Repeat);
                targets.MaterialField(MipProgram,"sky",sky,TextureFilter.Nearest);

                var pg = new ShaderGraphBuilder();
                var postCompiler = GlslInputs.Post(pg);
                postCompiler.BindResource("sky",sky.Sampler(pg,"sky"));
                var post = postCompiler.CompilePost("""
                    uniform sampler2D iChannel0;
                    uniform sampler2D sky;
                    void mainImage(out vec4 c,in vec2 p) {
                        vec4 scene=texture(iChannel0,vUv);
                        float lod=
                    """ + (mips ? "vUv.x*3.0;" : "0.0;") + """
                        vec4 blur=textureLod(sky,vec2(vUv.x,0.5),lod);
                        c=vUv.y<0.10 ? blur : scene;
                    """ + (mips ? "if(vUv.x<0.02)c=texture(sky,vUv);" : "") + """
                    }
                    ""","mip-reflection.frag");
                if (mips) RequireImplicitLodWarning(postCompiler);
                var postShader = cooker.Cook(pg.Build("mipReflection",GlslOutputs.Color(pg,post)),RenderShaderKind.Color).Package;
                var planOutput = targets.Shader("reflection",targets.SceneColor,postShader,samples:new Dictionary<string,ColorSampleBinding>
                {
                    ["glslSceneColor"] = ColorSampleBinding.Color(targets.SceneColor),
                    ["sky"] = ColorSampleBinding.Buffer(sky,TextureFilter.Nearest)
                });
                var plan = targets.Build(targets.ToneMap("finish",planOutput));
                var library = AuthorShaderComposition.BuildNamedMaterialLibrary([new(MipProgram,material)],plan);
                byte[] archive = DevelopmentPipelinePackage.Create(fallback,null,MipSettings,basePaths,effects,plan,library);
                File.WriteAllBytes(Path.Combine(output,name+".dpv"),archive);
                var package = DevelopmentPipelinePackage.Load(archive);
                using var renderer = package.CreateRenderer();
                var scene = MipScene(library);
                var frame = renderer.CapturePipeline(scene);
                renderer.ValidatePipelineFiniteOutputs(Path.Combine(shaders,"finite-validation.comp.spv"));
                var skyValues = renderer.ReadPipelineTensor(sky.ResourceId);
                var detailValues = renderer.ReadPipelineTensor(detail.ResourceId);
                if (mips)
                {
                    // Source rows are 0..14 in reverse y order. The last level covers all fifteen texels.
                    RequireTranslucent(skyValues.Length==18*4 && skyValues[^4]==.4375f,"Odd target mip footprint");
                    RequireTranslucent(BitConverter.SingleToInt32Bits(detailValues[0])==BitConverter.SingleToInt32Bits((float)(Half)pixels[0]),"Binary16 rounding");
                    RequireTranslucent(renderer.ReadColorHistory("state")[0]==(float)(Half)((float)(Half).1234567f+.125f),"Half history round trip");
                    RequireTranslucent(plan.CheckTarget("webgpu").Diagnostics.Any(d=>d.Code=="TARGET_WEBGPU_GLSL_NUMERIC_TEXTURE_UNSUPPORTED"),"WebGPU layout diagnostic");
                    Reject(65505, "DATA_TEXTURE_HALF_RANGE");
                    Reject(float.NaN, "DATA_TEXTURE_NONFINITE");
                }
                PngCapture.Write(Path.Combine(output,name+".png"),frame.ColorRgba,MipImageWidth,MipImageHeight);
                var moved = renderer.CapturePipeline(MipScene(library,.025f));
                PngCapture.Write(Path.Combine(output,name+"-moved.png"),moved.ColorRgba,MipImageWidth,MipImageHeight);
                RequireTranslucent(renderer.InspectComputeReuse().Single(r=>r.PassId=="user-sky").Reuses==1,"Sky dispatch/mip skipped on unchanged inputs");
                results[name] = new JsonObject
                {
                    ["device"] = renderer.DeviceInfo.Name, ["skyTexels"] = skyValues.Length/4,
                    ["detailTexels"] = detailValues.Length/4, ["firstDetail"] = detailValues[0],
                    ["planSchema"] = JsonNode.Parse(ColorPipelineJson.Write(plan, _=>"package.json", _=>"unused", dataTextureReferences:_=>[]))!["schemaVersion"]!.GetValue<int>(),
                    ["shaderSchema"] = skyShader.Program.IrSchemaVersion,
                    ["materialSchema"] = material.Fragment.IrSchemaVersion
                };
                renderer.Dispose();
                var released = renderer.Resources();
                RequireTranslucent(released.Live==0 && released.AllocationBytes==0,"Numeric texture teardown");
                results[name]!["created"] = released.Created;
                results[name]!["destroyed"] = released.Destroyed;
                void Reject(float value,string code)
                {
                    var bad = (float[])pixels.Clone();
                    bad[13] = value;
                    try { renderer.ReplaceDataTexture("detail",bad); }
                    catch (RenderContractException error) when (error.Code==code && error.Message.Contains("x=3, y=0, component=G",StringComparison.Ordinal)) { return; }
                    throw new InvalidOperationException("Missing positioned rejection "+code);
                }
            }
            File.WriteAllText(Path.Combine(output,"summary.json"),results.ToJsonString());
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void RequireImplicitLodWarning(ShaderGlslCompiler compiler)
        => RequireTranslucent(compiler.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_IMPLICIT_LOD_STAGE" && d.Severity=="warning"),
            "Expected explicit LOD guidance for a non-fragment shader");

    private static int RestoreGlslNumericTextures(string archive, string output)
    {
        Directory.CreateDirectory(output);
        var package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(archive));
        using var renderer = package.CreateRenderer();
        var frame = renderer.CapturePipeline(MipScene(package.MaterialPrograms!));
        PngCapture.Write(Path.Combine(output,"restored.png"),frame.ColorRgba,MipImageWidth,MipImageHeight);
        renderer.Dispose();
        return renderer.Resources() is { Live:0, AllocationBytes:0 } ? 0 : 1;
    }
}
