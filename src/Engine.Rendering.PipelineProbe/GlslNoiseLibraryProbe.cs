using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string NoiseInclude = "#include \"llmge/noise-v1.glsl\"\n";

    private static int RunNoiseProbe(Func<int> run)
    {
        try { return run(); }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static int GlslNoiseContracts(string output)
    {
        Directory.CreateDirectory(output);
        void Reject(Action action, string code)
        {
            try { action(); }
            catch (ShaderBuildException error) when (error.Diagnostic.Code == code && error.Diagnostic.Source is not null) { return; }
            throw new InvalidOperationException("Expected a positioned " + code);
        }

        const string sampler = "uniform sampler2D detail;\n";
        foreach (string value in new[] { "dFdx(0.0)", "dFdy(vec2(0.0)).x", "fwidth(vec4(0.0)).x",
            "textureGrad(detail,vec2(0.0),vec2(0.0),vec2(0.0)).x", "textureNoTile(detail,vec2(0.0)).x", "aastep(0.5,0.5)" })
        {
            bool library = value.StartsWith("aastep", StringComparison.Ordinal)
                || value.StartsWith("textureNoTile", StringComparison.Ordinal);
            string prefix = (library ? NoiseInclude : "") + (value.StartsWith("texture",StringComparison.Ordinal) ? sampler : "");
            ShaderGlslCompiler Compiler(string stage = "")
            {
                var g = new ShaderGraphBuilder();
                var c = stage switch {
                    "vertex" => GlslInputs.Vertex(g, g.Constant(0f)),
                    "post" => GlslInputs.Post(g),
                    _ => new ShaderGlslCompiler(g)
                };
                c.BindResource("detail",g.StorageBuffer("detail"));
                return c;
            }
            Reject(() => Compiler("vertex").CompileVertex(prefix + "void main(){transformed=vec3("+value+");}",0),
                "SHADER_GLSL_DERIVATIVE_STAGE");
            Reject(() => Compiler().CompilePass(prefix + "void main(){gl_FragColor=vec4("+value+");}"),
                "SHADER_GLSL_DERIVATIVE_STAGE");
            Reject(() => Compiler("post").CompilePost(prefix + "void mainImage(out vec4 c,in vec2 p){c=vec4("+value+");}"),
                "SHADER_GLSL_DERIVATIVE_STAGE");
        }

        ShaderProgram Color(string expression, string header = NoiseInclude)
        {
            var g = new ShaderGraphBuilder();
            var c = GlslInputs.Post(g);
            var rgba = c.CompilePost(header+"void mainImage(out vec4 color,in vec2 p){color=vec4("+expression+",1.0);}", "probe.glsl");
            return g.Build("testNoise",GlslOutputs.Color(g,rgba));
        }

        Reject(() => Color("vec3(0.0)","#include \"elsewhere.glsl\"\n"),"SHADER_GLSL_INCLUDE");
        Reject(() => Color("vec3(0.0)",NoiseInclude+"float snoise(vec2 p){return 0.0;}\n"),"SHADER_GLSL_INCLUDE_SYMBOL");
        RequireTranslucent(Color("vec3(0.0)",NoiseInclude+"// unused\n").TotalNodeCount
            == Color("vec3(0.0)","\n// unused\n").TotalNodeCount,"Unused include changed node count");
        var single = Color("vec3(snoise(vec2(0.1)))",NoiseInclude+"\n");
        var repeated = Color("vec3(snoise(vec2(0.1)))",NoiseInclude+NoiseInclude);
        RequireTranslucent(single.CanonicalJson == repeated.CanonicalJson,"Duplicate include changed saved graph");
        RequireTranslucent(ShaderProgram.ParseJson(single.CanonicalJson).CanonicalJson == single.CanonicalJson,"Noise IR round trip");
        RequireTranslucent(RenderTargetSupport.Check(new RenderTargetCheckRequest([new("noise","shader",[],single)]),"webgpu")
            .Diagnostics.Any(d=>d.Code=="TARGET_WEBGPU_GLSL_NOISE_UNSUPPORTED"),"Missing WebGPU noise diagnostic");

        var costs = new JsonArray();
        foreach ((string name,string expression) in new[] {
            ("hash12","hash12(vec2(1.25))"),("hash13","hash13(vec3(1.25))"),
            ("hash22","hash22(vec2(1.25)).y"),("hash32","hash32(vec2(1.25)).z"),("hash33","hash33(vec3(1.25)).z"),
            ("valueNoise2","valueNoise2(vec2(1.25))"),("valueNoise3","valueNoise3(vec3(1.25))"),
            ("gradientNoise2","gradientNoise2(vec2(1.25))"),("gradientNoise3","gradientNoise3(vec3(1.25))"),
            ("snoise2","snoise(vec2(1.25))"),("snoise3","snoise(vec3(1.25))"),
            ("fbm4_2","fbm4(vec2(1.25))"),("fbm4_3","fbm4(vec3(1.25))"),
            ("fbm6_2","fbm6(vec2(1.25))"),("fbm6_3","fbm6(vec3(1.25))"),
            ("worley","worley(vec2(1.25)).y"),("domainWarp2","domainWarp2(vec2(1.25),1.0).x"),
            ("domainWarp3","domainWarp3(vec3(1.25),1.0).x") })
        {
            var program = Color("vec3("+expression+")");
            int calls = program.Nodes.Count(node=>node.Operation=="Call");
            RequireTranslucent(calls==1,name+" should produce a single call node");
            float evaluated = ShaderEvaluator.Evaluate(program,program.Parameters.ToDictionary(p=>p.Name,_=>Vector4.One)).X;
            RequireTranslucent(float.IsFinite(evaluated),name+" CPU value");
            var functions = program.GraphFunctions;
            costs.Add((JsonNode)new JsonObject { ["name"]=name,["callNodes"]=calls,["bodyNodes"]=functions[^1].Nodes.Length,
                ["totalNodes"]=program.TotalNodeCount,["cpuValue"]=evaluated });
        }
        string tenCalls = string.Join(" + ",Enumerable.Range(0,10).Select(i=>"fbm6(vec2("+i+".25))"));
        var ten = Color("vec3(("+tenCalls+")*0.1)");
        RequireTranslucent(ten.Nodes.Count(node=>node.Operation=="Call")==10 && ten.TotalNodeCount<ShaderGraphBuilder.MaximumNodes/2,
            "Combined fbm calls should stay far below 4096");
        var ag = new ShaderGraphBuilder();
        var ac = GlslInputs.Material(ag,ag.Constant(0f));
        var aastep = ac.CompileMaterial(NoiseInclude+"void main(){gl_FragColor=vec4(vec3(aastep(0.5,vUv.x)),1.0);}");
        var aa = ag.BuildSurface("testAa",GlslOutputs.Material(ag,aastep));
        RequireTranslucent(aa.IrSchemaVersion==51 && aa.Nodes.Count(node=>node.Operation=="Call")==1 && aa.GraphFunctions.Length==1,"aastep graph body and schema");
        RequireTranslucent(ShaderProgram.ParseJson(aa.CanonicalJson).CanonicalJson==aa.CanonicalJson,"aastep cold IR");
        costs.Add((JsonNode)new JsonObject { ["name"]="aastep",["callNodes"]=1,["bodyNodes"]=aa.GraphFunctions[0].Nodes.Length,["totalNodes"]=aa.TotalNodeCount });

        foreach (bool rgba8 in new[] { false, true })
        {
            var lg = new ShaderGraphBuilder();
            var lc = GlslInputs.Material(lg,lg.Constant(0f));
            lc.BindResource("detail",rgba8 ? lg.Texture2D("detail") : lg.StorageBuffer("detail"));
            var lv = lc.CompileMaterial(sampler+"void main(){gl_FragColor=vec4(textureGrad(detail,vUv,vec2(100.0),vec2(100.0)).rgb,1.0);}");
            var lp = lg.BuildSurface("testLod0",GlslOutputs.Material(lg,lv));
            float? observedLod = null;
            try
            {
                _ = ShaderEvaluator.EvaluateSurface(lp,lp.Parameters.ToDictionary(p=>p.Name,_=>Vector4.One),(_,_,lod)=>
                {
                    observedLod = lod;
                    return Vector4.One;
                });
            }
            catch (ShaderBuildException error) when (error.Diagnostic.Code=="SHADER_REFERENCE_NATIVE" && observedLod.HasValue)
            {
                // The GLSL surface output applies a native color identity after sampling.
            }
            RequireTranslucent(observedLod==0,"No-mip textureGrad must sample LOD zero");
        }
        File.WriteAllText(Path.Combine(output,"contracts.json"),new JsonObject
        {
            ["stageRejections"]=18,["tenFbm6Nodes"]=ten.TotalNodeCount,["nodeLimit"]=ShaderGraphBuilder.MaximumNodes,["functions"]=costs
        }.ToJsonString());
        return 0;
    }

    private static int GlslNoiseGpu(string root,string shaders,string output)
    {
        Directory.CreateDirectory(output);
        var fallback = MaterialShaderPackage.Load(Path.Combine(shaders,"material-default","package.json"));
        var paths = TranslucentPaths(shaders);
        string effects = Path.Combine(shaders,"effects.comp.spv");
        using var cooker = new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
        var results = new JsonObject();
        foreach (string name in new[] { "derivatives","derivatives-alpha","texture","no-tile","noise-2d","noise-3d","noise-fbm2","noise-fbm3","noise-worley","noise-warp" })
        {
            bool translucent = name=="derivatives-alpha";
            bool ground = name is "texture" or "no-tile";
            var settings = ground ? MipSettings : TranslucentSettings;
            int width = settings.RenderWidth, height = settings.RenderHeight;
            ColorPipelineBuilder builder = new();
            var g = new ShaderGraphBuilder();
            var c = GlslInputs.Material(g,g.Constant(0f));
            string body;
            if (ground || name.StartsWith("derivatives",StringComparison.Ordinal))
            {
                const int side = 64;
                var pixels = new float[side*side*4];
                for (int y=0;y<side;y++)
                for (int x=0;x<side;x++)
                {
                    float grain = ((x^y)&1)==0 ? 1 : 0;
                    float lobe = x>=16 && x<42 && y>=20 && y<44 ? 0.7f : .12f;
                    int index = (y*side+x)*4;
                    pixels[index]=ground ? lobe+.08f*grain : grain;
                    pixels[index+1]=ground ? lobe*.8f+.08f*grain : grain;
                    pixels[index+2]=ground ? lobe*.55f+.08f*grain : grain;
                    pixels[index+3]=1;
                }
                var field = builder.DataTexture("detail",side,side,pixels,TextureMipFilter.Linear,TextureFilter.Nearest,TextureAddress.Repeat);
                c.BindResource("detail",field.Sampler(g,"detail"));
                builder.MaterialField(MipProgram,"detail",field,TextureFilter.Nearest,TextureAddress.Repeat);
                if (ground)
                {
                    string sample = name=="texture" ? "texture(detail,p)" : "textureNoTile(detail,p)";
                    body=NoiseInclude+"uniform sampler2D detail;\nvoid main(){vec2 p=vWorldPosition.xz*0.75; gl_FragColor=vec4("+sample+".rgb,1.0);}";
                }
                else
                    body = """
                        uniform sampler2D detail;
                        float band(vec2 uv){return fwidth(uv.x+uv.y);}
                        void main() {
                            vec2 dx=dFdx(vUv);
                            vec3 dy=dFdy(vec3(vUv,0.0));
                            vec4 wide=fwidth(vec4(vUv,0.0,0.0));
                            float lod = textureGrad(detail,vec2(0.0078125),vec2(0.03125,0.0),vec2(0.0)).r;
                            gl_FragColor=vec4(dx.x*32.0,abs(dy.y)*64.0,band(vUv)*8.0+wide.x*16.0+lod*0.5,1.0);
                        }
                        """;
            }
            else
            {
                string source = name switch {
                    "noise-2d" => "vec4(valueNoise2(p), gradientNoise2(p), snoise(p), hash12(floor(p)))",
                    "noise-3d" => "vec4(valueNoise3(vec3(p,z)), gradientNoise3(vec3(p,z)), snoise(vec3(p,z)), hash13(floor(vec3(p,z))))",
                    "noise-fbm2" => "vec4(fbm4(p),fbm6(p),hash12(floor(p)),0.0)",
                    "noise-fbm3" => "vec4(fbm4(vec3(p,z)),fbm6(vec3(p,z)),hash13(floor(vec3(p,z))),0.0)",
                    "noise-worley" => "vec4(worley(p),worley(p).y-worley(p).x,0.0)",
                    _ => "vec4(snoise(domainWarp2(p,3.0)),snoise(domainWarp3(vec3(p,z),3.0)),0.0,0.0)"
                };
                body = NoiseInclude + """
                    void main() {
                        vec2 uv = vUv;
                        float offset = (floor(uv.x*3.0)-1.0)*10000.0;
                        float scale = uv.y < 0.5 ? 6.0 : 25.0;
                        vec2 p = vec2(fract(uv.x*3.0),fract(uv.y*2.0))*scale + offset + vec2(0.123,0.357);
                        float z = offset + 0.617;
                        vec4 value =
                    """ + source + """
                    ;
                    // Pack three independent fields into linear RGB for numeric readback.
                    gl_FragColor=vec4(value.rgb*0.35+0.5,1.0);
                    }
                    """;
            }

            var rgba = translucent ? c.CompileTranslucentMaterial(body,name+".glsl") : c.CompileMaterial(body,name+".glsl");
            var fragment = g.BuildSurface("noiseProbe",translucent?GlslOutputs.TranslucentMaterial(g,rgba):GlslOutputs.Material(g,rgba));
            RequireTranslucent(ShaderProgram.ParseJson(fragment.CanonicalJson).CanonicalJson == fragment.CanonicalJson,name+" shader save bytes");
            var package = cooker.CookMaterial(fragment).Package;
            if (name=="derivatives")
            {
                File.WriteAllText(Path.Combine(output,"schema51.json"),fragment.CanonicalJson);
                var parameters = fragment.Parameters.ToDictionary(p=>p.Name,_=>Vector4.One);
                try { _ = ShaderEvaluator.EvaluateSurface(fragment, parameters); throw new InvalidOperationException("CPU derivative unexpectedly evaluated"); }
                catch (ShaderBuildException error) when (error.Diagnostic.Code=="SHADER_REFERENCE_FRAGMENT_DERIVATIVE") { }
                RequireTranslucent(RenderTargetSupport.Check(new RenderTargetCheckRequest([new("derivative","shader",[],fragment)]),"webgpu")
                    .Diagnostics.Any(d=>d.Code=="TARGET_WEBGPU_GLSL_DERIVATIVE_UNSUPPORTED"),"Missing WebGPU derivative diagnostic");
            }
            var plan = builder.Build(builder.ToneMap("finish",builder.SceneColor));
            var library = AuthorShaderComposition.BuildNamedMaterialLibrary([new(MipProgram,package)],plan);
            byte[] bytes = DevelopmentPipelinePackage.Create(fallback,null,settings,paths,effects,plan,library);
            var restored = DevelopmentPipelinePackage.Load(bytes);
            using var renderer = restored.CreateRenderer();
            var material = Input(new string('a',64)).Scene.Materials[0] with
            {
                Id = "noiseMat", ProgramBinding = library.Defaults[MipProgram],
                Blend = translucent ? ForwardMaterialBlend.Premultiplied : ForwardMaterialBlend.Opaque
            };
            var mesh = TranslucentQuad("screen",.25f);
            var screen = new RenderSceneBuilder().AddCamera("view",ForwardCamera.Patch with { Ambient=0,LightIntensity=0 })
                .AddMesh(mesh).AddMaterial(material).AddInstance("screen",mesh.Id,material.Id,Matrix4x4.Identity,1,false)
                .BuildFrame(Input(new string('a',64)).Binding,"view",shadowEnabled:false).ToForwardFrameInput();
            var frame = renderer.CapturePipeline(ground ? MipScene(library) : screen);
            var hdr = renderer.ReadPipelineTensor("extracted");
            RequireTranslucent(hdr.All(float.IsFinite),name+" finite");
            PngCapture.Write(Path.Combine(output,name+".png"),frame.ColorRgba,width,height);
            File.WriteAllBytes(Path.Combine(output,name+".f32"),MemoryMarshal.AsBytes(hdr.AsSpan()).ToArray());
            if(ground)
            {
                var moved=renderer.CapturePipeline(MipScene(library,.025f));
                PngCapture.Write(Path.Combine(output,name+"-moved.png"),moved.ColorRgba,width,height);
            }
            if (name.StartsWith("derivatives",StringComparison.Ordinal))
            {
                int mid=(width*(height/2+4)+width/2)*4;
                var expected = new Vector3(.25f,.5f,.5f);
                var actual = new Vector3(hdr[mid],hdr[mid+1],hdr[mid+2]);
                RequireTranslucent(Vector3.Distance(actual,expected)<1e-5f,$"{name} expected {expected}, read {actual}");
            }
            renderer.Dispose();
            var released=renderer.Resources();
            RequireTranslucent(released.Live==0 && released.AllocationBytes==0,"Noise teardown");
            var costs = new JsonArray();
            foreach(var f in c.LastCost.Functions)
                costs.Add((JsonNode)new JsonObject{ ["name"]=f.Name,["calls"]=f.Calls,["inclusiveNodes"]=f.Nodes });
            results[name]=new JsonObject{ ["device"]=renderer.DeviceInfo.Name,["schema"]=fragment.IrSchemaVersion,
                ["nodes"]=fragment.TotalNodeCount,["created"]=released.Created,["destroyed"]=released.Destroyed,["costs"]=costs };
            File.WriteAllText(Path.Combine(output,"gpu.json"),results.ToJsonString());
        }
        return 0;
    }
}
