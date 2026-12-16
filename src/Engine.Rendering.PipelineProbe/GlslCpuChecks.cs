using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Three;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslCpuRun()
    {
        try
        {
            GraphFunctionCpuChecks();
            ShaderProgram Vertex(string source)
            {
                var g=new ShaderGraphBuilder();var compiler=GlslInputs.Vertex(g,g.Uniform<ShaderFloat>("clock"));
                return g.BuildVertex(compiler.CompileVertex(source,3,"vertex.glsl"));
            }
            var vertex=Vertex("void main(){transformed=position+vec3(time,uv.x,0.0);objectNormal=normal;}");
            var unusedVertex=Vertex("void main(){}");
            Check("glsl-vertex-deferred-unused",unusedVertex.Parameters.All(p=>p.Name is "position" or "normal"),"unused UV and supplied clock are not declared");
            var replacedVertex=Vertex("void main(){transformed=vec3(1.0);objectNormal=vec3(0.0,1.0,0.0);}");
            Check("glsl-vertex-fully-replaced-inputs",replacedVertex.Parameters.Length==0,"fully replaced outputs do not materialize unused mesh inputs");
            var componentGraph=new ShaderGraphBuilder();var componentClock=componentGraph.Uniform<ShaderFloat>("clock");var componentCompiler=GlslInputs.Vertex(componentGraph,componentClock);
            var component=new ShaderComponent<ShaderExpr<ShaderFloat3>,ShaderExpr<ShaderFloat3>>(
                new ShaderComponentContract("vertexOffset",[ShaderComponentPort.Value<ShaderFloat3>("input")],[ShaderComponentPort.Value<ShaderFloat3>("output")]),
                v=>new ShaderComponentBindings([ShaderComponentValue.From("input",v)]),v=>new ShaderComponentBindings([ShaderComponentValue.From("output",v)]),
                (g,v)=>g.Add(v,g.Constant(Vector3.Zero)));
            var componentInput=componentGraph.Input<ShaderFloat3>("componentInput");var componentValue=component.Compose(componentGraph,componentInput);
            componentCompiler.Bind("offset",componentValue);var componentProgram=componentGraph.BuildVertex(componentCompiler.CompileVertex("void main(){transformed=offset;}",3));
            var componentReceipt=ShaderAuthoringInspection.InspectComponents(componentProgram).Single();
            Check("glsl-vertex-deferred-component",!componentProgram.Parameters.Any(p=>p.Name=="clock")&&componentReceipt.Inputs[0].NodeId==componentProgram.Nodes.Single(n=>n.Name=="componentInput").Id&&componentReceipt.Outputs[0].NodeId<componentProgram.Nodes.Length,"unused clock is removed while component receipts retain their node IDs");
            var vertexValue=ShaderEvaluator.EvaluateVertex(vertex,new Dictionary<string,Vector4>{{"clock",new(2,0,0,0)},{"position",new(1,2,3,0)},{"normal",new(0,1,0,0)},{"uv",new(.5f,0,0,0)}});
            Check("glsl-vertex-cpu",vertexValue.Position==new Vector3(3,2.5f,3)&&vertexValue.Normal==Vector3.UnitY,"position and normal outputs");
            Check("glsl-vertex-ir",ShaderProgram.ParseJson(vertex.CanonicalJson).IrSha256==vertex.IrSha256&&ShaderCompiler.Generate(vertex,bindingAbi:MaterialShaderAuthoring.SurfaceBindingAbi).Success,"vertex output roundtrip and generation");
            var positionForm=Vertex("void main(){gl_Position=projectionMatrix*modelViewMatrix*vec4(position+vec3(time,uv.x,0.0),1.0);objectNormal=normal;}");
            var positionValue=ShaderEvaluator.EvaluateVertex(positionForm,new Dictionary<string,Vector4>{{"clock",new(2,0,0,0)},{"position",new(1,2,3,0)},{"normal",new(0,1,0,0)},{"uv",new(.5f,0,0,0)}});
            Check("glsl-vertex-position-form",positionValue==vertexValue,"clip form and transformed agree");
            foreach(var invalidVertex in new[]{"void main(){gl_Position=vec4(position,1.0);}","void main(){transformed=modelMatrix*position;}","uniform mat4 projectionMatrix;void main(){}","void main(){gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);}"})
            {
                try{_ = Vertex(invalidVertex);throw new Exception("bad vertex position accepted");}catch(ShaderBuildException e){Check("glsl-vertex-position-rejection",e.Diagnostic.Code=="SHADER_GLSL_VERTEX_POSITION_FORM",e.Diagnostic.Code);}
            }
            var fixedForward=File.ReadAllText("assets/shaders/w66-forward/forward.slang");var surfaceVertex=MaterialShaderAuthoring.SurfaceFragment();
            MaterialShaderAuthoring.Validate(surfaceVertex,vertex);
            var vertexBinding=new MaterialProgramBinding("vertexTest",new Dictionary<string,float[]>{{"clock",[2f]}});
            MaterialShaderAuthoring.ValidateBinding(surfaceVertex,vertex,vertexBinding);
            Check("glsl-vertex-uniform-binding",BitConverter.ToSingle(MaterialShaderAuthoring.UniformData(surfaceVertex,vertex,vertexBinding),0)==2f,"vertex-only uniform uses the material value block");
            var mismatchGraph=new ShaderGraphBuilder();var mismatchUv=mismatchGraph.Uniform<ShaderFloat2>("clock");
            var mismatchColor=mismatchGraph.Constant(Vector4.One,ShaderSemantic.LinearColor);var mismatchZero=mismatchGraph.Constant(0f);
            var mismatchFragment=mismatchGraph.BuildSurface("mismatchSurface",new ShaderMaterialSurface(mismatchColor,mismatchZero,mismatchZero,mismatchGraph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),mismatchGraph.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));
            try{MaterialShaderAuthoring.Validate(mismatchFragment,vertex);throw new Exception("different vertex and fragment uniform types accepted");}
            catch(RenderContractException e){Check("glsl-vertex-uniform-mismatch",e.Code=="MATERIAL_VERTEX_PARAMETER",e.Code);}
            var wrapped=MaterialShaderAuthoring.Wrap(surfaceVertex,vertex,fixedForward);
            Check("glsl-vertex-wrapper",wrapped.Split("_engineVertexResult _engineVertex=engineVertex(").Length==3&&wrapped.Contains("_engineVertex.normal.x*i.n0.xyz")&&wrapped.Contains("[[vk::binding(0,2)]] ConstantBuffer<_engineMaterialParameterBlock>"),"forward and shadow call vertex; local normal and vertex-only uniform are connected");
            ShaderProgram Material(string source,out ShaderGlslCompiler compiler,int runtimeLoopLimit=256)
            {
                var graph=new ShaderGraphBuilder();compiler=new(graph){RuntimeLoopIterationLimit=runtimeLoopLimit};compiler.Bind("vUv",graph.Input<ShaderFloat2>("uv"));
                return graph.Build("glslCpu",compiler.CompileMaterial(source,"test.glsl"));
            }
            Vector4 Eval(ShaderProgram p,float x,float y)=>ShaderEvaluator.Evaluate(p,new Dictionary<string,Vector4>{{"uv",new(x,y,0,0)}});
            var weighted = Material("""
                varying vec2 vUv;
                void main() {
                    mat2 a = mat2(1.,2.,3.,4.);
                    mat2 b = mat2(5.,6.,7.,8.);
                    mat2 c = a * vUv.x + (1. - vUv.x) * b;
                    gl_FragColor = vec4(c * vec2(2.,3.), (b - a)[1] / 2.);
                }
                """, out _);
            Check("glsl-weighted-matrix", Eval(ShaderJson.Read(weighted.CanonicalJson), .25f, 0) == new Vector4(26,31,2,2),
                "Scalar products on either side and matrix sums preserve column order after IR round-trip.");
            var quotient = Material("""
                void main() {
                    mat3 a = mat3(1.,2.,3.,4.,5.,6.,7.,8.,9.);
                    mat3 b = 10. - a;
                    mat3 c = (a + b) / (2. + a);
                    mat4 m = mat4(3.) * 2. - mat4(1.);
                    gl_FragColor = vec4((c / 2.)[0][2], (10. / a)[1][1], (m * vec4(1.,2.,3.,4.)).zw);
                }
                """, out _);
            Check("glsl-component-matrix", Eval(quotient, 0, 0) == new Vector4(1,2,15,20),
                "Division is component-wise, scalar subtraction preserves order and mat4 multiplication still transforms a vector.");
            foreach (var expression in new[] { "mat2(1.) + mat3(1.)", "mat2(1.) + vec2(1.)", "mat3(1.) * vec2(1.)", "mat2(1.) * true" })
            {
                try { Material("void main(){mat2 bad=" + expression + ";gl_FragColor=vec4(1.);}", out _); throw new Exception("invalid matrix arithmetic accepted"); }
                catch (ShaderBuildException error) { Check("glsl-invalid-" + expression, error.Diagnostic.Code == "SHADER_GLSL_TYPE", error.Diagnostic.Message); }
            }
            const string branch="varying vec2 vUv; float f(float x){ if(x<0.0) return -x; return x; } void main(){ gl_FragColor=vec4(f(vUv.x),vUv.y,0.5,1.0); }";
            var branchProgram=Material(branch,out _);Check("glsl-early-return-negative",Eval(branchProgram,-2,.25f)==new Vector4(2,.25f,.5f,1),"masked early return");
            Check("glsl-early-return-positive",Eval(branchProgram,3,.25f)==new Vector4(3,.25f,.5f,1),"remaining return path");
            ShaderProgram Surface(string source, bool preferBranches = false)
            {
                var graph = new ShaderGraphBuilder();
                var glsl = GlslInputs.Material(graph, graph.Constant(0f));
                glsl.PreferRuntimeBranches = preferBranches;
                return graph.BuildSurface("glslSurface", GlslOutputs.Material(graph, glsl.CompileMaterial(source, "surface.glsl")));
            }
            const string smallBranch = "if (vUv.x > 0.5) { x = sqrt(vUv.x); }";
            const string branchMain = "void main() { float x = 0.25; BODY gl_FragColor = vec4(x, x, x, 1.0); }";
            var eager = Surface(branchMain.Replace("BODY", smallBranch));
            var runtime = Surface(branchMain.Replace("BODY", smallBranch), preferBranches: true);
            var wrappedBranch = Surface(branchMain.Replace("BODY", "do { " + smallBranch + " } while (false);"));
            MaterialSurfaceValue BranchValue(ShaderProgram program, float u) => ShaderEvaluator.EvaluateSurface(program,
                new Dictionary<string, Vector4> { ["uv"] = new(u, 0, 0, 0), ["worldNormal"] = new(0, 1, 0, 0) });
            Check("glsl-prefer-runtime-branch", !eager.UsesGlslRuntimeControl && runtime.UsesGlslRuntimeControl &&
                ShaderAuthoringInspection.InspectGlslControl(runtime) is { Branches: 1, Loops: 0 } &&
                ShaderAuthoringInspection.InspectGlslControl(wrappedBranch) is { Branches: 1, Loops: 1 } &&
                BranchValue(runtime, -1) == BranchValue(wrappedBranch, -1) && BranchValue(runtime, 1) == BranchValue(wrappedBranch, 1),
                "the opt-in evaluates the small arithmetic arm only when taken, like the do-while wrapper");

            foreach (bool isPass in new[] { false, true })
            {
                ShaderProgram Fullscreen(bool preferBranches, bool wrap)
                {
                    var graph = new ShaderGraphBuilder();
                    var glsl = isPass ? GlslInputs.Pass(graph) : GlslInputs.Post(graph);
                    glsl.PreferRuntimeBranches = preferBranches;
                    string body = "float x = 0.25; " + (wrap ? "do { " + smallBranch + " } while (false);" : smallBranch) +
                        " color = vec4(x, x, x, 1.0);";
                    return isPass
                        ? graph.Build("fullscreen", glsl.CompilePass("layout(location=0) out vec4 color; void main() {" + body + "}"))
                        : graph.Build("fullscreen", GlslOutputs.Color(graph, glsl.CompilePost("void mainImage(out vec4 color, in vec2 pixel) {" + body + "}")));
                }
                var plain = Fullscreen(false, false);
                var enabled = Fullscreen(true, false);
                var wrappedFullscreen = Fullscreen(false, true);
                var unowned = ShaderProgram.ParseJson(enabled.CanonicalJson);
                var emitted = isPass ? ComputeShaderAuthoring.Generate(enabled) : ColorShaderAuthoring.Generate(enabled);
                Check(isPass ? "glsl-pass-runtime-opt-in" : "glsl-post-runtime-opt-in", emitted.Success &&
                    ShaderAuthoringInspection.InspectGlslControl(plain) is { Branches: 0, Eager: 1, PreferRuntimeBranches: false } &&
                    ShaderAuthoringInspection.InspectGlslControl(enabled) is { Branches: 1, Loops: 0, Eager: 0, PreferRuntimeBranches: true } &&
                    ShaderAuthoringInspection.InspectGlslControl(wrappedFullscreen) is { Branches: 1, Loops: 1 } &&
                    unowned.IrSha256 == enabled.IrSha256 && ShaderAuthoringInspection.InspectGlslControl(unowned)?.PreferRuntimeBranches is null,
                    "the opt-in emits the wrapped branch without adding a loop or serializing the authoring preference");
            }

            var derivative = Surface("""
                void main() {
                    vec3 p = vWorldPosition;
                    vec3 local = dFdx(p);
                    vec3 expression = dFdy(vUv.x > 0.5 ? p : vWorldPosition);
                    vec2 swizzle = fwidth(p.zy);
                    gl_FragColor = vec4(local.x, expression.y, swizzle.x, 1.0);
                }
                """);
            var derivativeSource = ShaderCompiler.Generate(derivative, bindingAbi: MaterialShaderAuthoring.AbiFor(derivative));
            Check("glsl-derivative-semantic", derivativeSource.Success && ShaderProgram.ParseJson(derivative.CanonicalJson).IrSha256 == derivative.IrSha256,
                "local, expression and swizzle derivatives survive material validation, emission and IR round trip");

            var typedDerivativeGraph = new ShaderGraphBuilder();
            var taggedPosition = typedDerivativeGraph.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
            var typedDerivativeSite = new ShaderSourceSpan("typed-derivative.glsl", 4, 12);
            try
            {
                var invalid = typedDerivativeGraph.FragmentDerivativeX(taggedPosition, typedDerivativeSite);
                var rgba = typedDerivativeGraph.Compose(invalid, typedDerivativeGraph.Constant(1f));
                var typedSurface = typedDerivativeGraph.BuildSurface("typedDerivative", GlslOutputs.Material(typedDerivativeGraph, rgba));
                var generated = ShaderCompiler.Generate(typedSurface, bindingAbi: MaterialShaderAuthoring.AbiFor(typedSurface));
                Check("typed-derivative-hint", generated.Diagnostics.Any(d => d is { Code: "SHADER_FRAGMENT_DERIVATIVE_TYPE", Hint: not null } && d.Source == typedDerivativeSite),
                    "a typed graph derivative of a tagged position gives a location and rewrite");
            }
            catch (ShaderBuildException error) when (error.Diagnostic.Code == "SHADER_FRAGMENT_DERIVATIVE_TYPE")
            {
                Check("typed-derivative-hint", error.Diagnostic.Hint is not null && error.Diagnostic.Source == typedDerivativeSite,
                    "a typed graph derivative of a tagged position gives a location and rewrite");
            }

            var hoisted = Surface(branchMain.Replace("BODY", "vec3 p = vWorldPosition; if (vUv.x > 0.5) x = dFdx(p).x;"), preferBranches: true);
            var fallback = Surface(branchMain.Replace("BODY", "if (vUv.x > 0.5) { vec3 p = vWorldPosition; x = dFdx(p).x; }"), preferBranches: true);
            var optInCutout = Surface("void main() { if (vUv.x > 0.5) discard; gl_FragColor = vec4(1.0, 1.0, 1.0, 1.0); }", preferBranches: true);
            Check("glsl-prefer-runtime-branch-fallback", hoisted.UsesGlslRuntimeControl &&
                !fallback.UsesGlslRuntimeControl && !optInCutout.UsesGlslRuntimeControl &&
                fallback.AuthoringWarnings.Any(d => d is { Code: "SHADER_GLSL_CONTROL_EAGER", Severity: "warning", Source.Line: > 0, Hint: not null } && d.Actual!.Contains("derivative")) &&
                optInCutout.AuthoringWarnings.Any(d => d is { Code: "SHADER_GLSL_CONTROL_EAGER", Severity: "warning", Hint: not null } && d.Actual!.Contains("discard")),
                "a prior operand can be hoisted, and derivative and cutout fallbacks warn with a source and a hint");

            const string helper = "bool cut(float u){if(u<0.5) discard; return true;} bool outer(float u){return cut(u);}";
            const string maskedCall = "bool b = vUv.x > 0.25 && outer(vUv.x);";
            var helperSurface = Surface(helper + "void main(){" + maskedCall + "gl_FragColor=vec4(1.0);}");
            var litGraph = new ShaderGraphBuilder();
            var litHelper = litGraph.BuildSurface("litHelper", GlslInputs.Material(litGraph, litGraph.Constant(0f))
                .CompileLitMaterial(helper + "void main(){" + maskedCall + "}"));
            foreach (var program in new[] { helperSurface, litHelper })
            {
                var restored = ShaderProgram.ParseJson(program.CanonicalJson);
                Check("glsl-helper-discard-" + program.EntryPoint, MaterialShaderAuthoring.CastsMaskedShadow(restored) &&
                    BranchValue(restored, .125f).BaseColor.W == 1 && BranchValue(restored, .375f).BaseColor.W == 0 &&
                    BranchValue(restored, .75f).BaseColor.W == 1, "nested discard respects short circuit and survives serialization");
            }
            void RejectHelper(string label, string code, Action compile)
            {
                try { compile(); throw new Exception(label + " unexpectedly compiled"); }
                catch (ShaderBuildException error) { Check(label, error.Diagnostic.Code == code, error.Diagnostic.ToString()); }
            }
            const string stage = "SHADER_GLSL_DISCARD_STAGE";
            const string helperOutside = "void kill(){discard;} void main(){kill();}";
            RejectHelper("helper-vertex", stage, () => Vertex(helperOutside));
            RejectHelper("helper-post", stage, () => GlslInputs.Post(new ShaderGraphBuilder())
                .CompilePost("void kill(){discard;} void mainImage(out vec4 c,in vec2 p){kill();}"));
            RejectHelper("helper-compute", stage, () => GlslInputs.Pass(new ShaderGraphBuilder()).CompilePass(helperOutside));
            RejectHelper("helper-transparent", stage, () =>
            {
                var g = new ShaderGraphBuilder();
                GlslInputs.Material(g, g.Constant(0f)).CompileTranslucentMaterial(helperOutside);
            });
            RejectHelper("helper-recursion", "SHADER_GLSL_UNSUPPORTED", () =>
                Surface("void kill(){kill(); discard;} void main(){kill();}"));
            RejectHelper("helper-shadow", "SHADER_GLSL_DISCARD_SHADOW", () =>
                Surface(helper + "void main(){outer(dFdx(vUv.x));gl_FragColor=vec4(1.0);}"));
            ShaderProgram TextureCutout(string sample)
            {
                var g = new ShaderGraphBuilder();
                var compiler = GlslInputs.Material(g, g.Constant(0f));
                compiler.BindResource("leaf", g.Texture2D("leaf"));
                var color = compiler.CompileMaterial("uniform sampler2D leaf; void cut(vec2 p){if(" + sample +
                    ".a < 0.5)discard;} void main(){cut(vUv);gl_FragColor=vec4(1.0);}");
                return g.BuildSurface("leafCutout", GlslOutputs.Material(g, color));
            }
            RejectHelper("helper-shadow-mip", "SHADER_GLSL_DISCARD_SHADOW", () => TextureCutout("texture(leaf,p)"));
            Check("helper-shadow-lod", MaterialShaderAuthoring.CastsMaskedShadow(TextureCutout("textureLod(leaf,p,0.0)")),
                "explicit level is available in both projections");

            THREE.ThreeMaterialProgram Cutout(string body, string helpers = "") => new THREE.ThreeMaterialRecipe("cutout",
                new THREE.ShaderMaterial(new()
                {
                    vertexShader = "varying vec2 tex; void main() { tex = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }",
                    fragmentShader = "varying vec2 tex; " + helpers + "void main() { " + body + " }"
                })).Cook();
            THREE.ThreeMaterialProgram SamplePoint(string prefix) => new THREE.ThreeMaterialRecipe("samplePoint",
                new THREE.ShaderMaterial(new()
                {
                    vertexShader = "centroid varying vec2 coord; void main(){coord=uv;gl_Position=vec4(position,1.);}",
                    fragmentShader = prefix + "varying vec2 coord; void main(){gl_FragColor=vec4(coord,0.,1.);}"
                })).Cook();
            var samplePoint = SamplePoint("centroid ");
            var sampleFragment = ShaderProgram.ParseJson(samplePoint.Fragment.CanonicalJson);
            var sampleVertex = ShaderProgram.ParseJson(samplePoint.Vertex!.CanonicalJson);
            Check("three-centroid", sampleFragment.GlslVaryings.Single().Centroid &&
                sampleVertex.GlslVaryings.Single(v => v.Name == "coord").Centroid &&
                ShaderCompiler.GenerateMaterialFragment(sampleFragment, sampleVertex,
                    MaterialShaderAuthoring.AbiFor(sampleFragment, sampleVertex)).Success,
                "Centroid survives IR round-trip and links both stages.");
            try { SamplePoint(""); throw new Exception("centroid mismatch unexpectedly compiled"); }
            catch (RenderContractException error)
            {
                Check("three-centroid-mismatch", error.Code == "THREE_SHADER_GLSL" &&
                    error.Message.Contains("SHADER_GLSL_VARYING_MISMATCH", StringComparison.Ordinal) &&
                    error.Message.Contains("vertex centroid vec2", StringComparison.Ordinal), error.Message);
            }
            var nestedCutout = Cutout("float d=widthOf(tex.x); outer(tex.x); float x=d; if(tex.y>0.5)x=0.0; gl_FragColor=vec4(x,x,x,1.0);",
                helper + "float widthOf(float x){return abs(dFdx(x));}");
            Check("three-helper-discard-order", nestedCutout.Fragment.ThreeShadowCoverage is not null &&
                ShaderAuthoringInspection.InspectGlslControl(nestedCutout.Fragment) is { Branches: >= 2, Eager: 0 } &&
                !nestedCutout.Fragment.AuthoringWarnings.Any(d => d.Code == "SHADER_GLSL_DISCARD_DEFERRED"),
                "uniform derivative before nested discard preserves runtime color control and shadow coverage");
            var colorCutout = Cutout("if (tex.x < 0.25) discard; float x = 0.0; if (tex.y > 0.5) x = dFdx(tex.x); gl_FragColor = vec4(x, x, x, 1.0);");
            var restoredCutout = ShaderProgram.ParseJson(colorCutout.Fragment.CanonicalJson);
            var colorSlang = ShaderCompiler.GenerateMaterialFragment(restoredCutout, colorCutout.Vertex,
                MaterialShaderAuthoring.AbiFor(restoredCutout, colorCutout.Vertex)).GeneratedSource;
            int kill = colorSlang.IndexOf(") discard;", StringComparison.Ordinal);
            int footprint = colorSlang.IndexOf("ddx(", StringComparison.Ordinal);
            Check("three-glsl-cutout-color-and-shadow", restoredCutout.IrSha256 == colorCutout.Fragment.IrSha256 &&
                restoredCutout.ThreeShadowCoverage is { UsesGlslRuntimeControl: false } eagerCoverage &&
                eagerCoverage.IrSha256 == colorCutout.Fragment.ThreeShadowCoverage!.IrSha256 &&
                ShaderAuthoringInspection.InspectGlslControl(colorCutout.Fragment) is { Branches: >= 2, Eager: 0 } &&
                footprint >= 0 && footprint < kill,
                "the color and eager shadow survive round trip and the quad footprint precedes the early cutout");
            var deferredCutout = Cutout("if (tex.x < 0.25) discard; float x = 0.0; if (tex.y > 0.5) { float t = tex.x * 2.0; x = dFdx(t); } gl_FragColor = vec4(x, x, x, 1.0);");
            Check("three-glsl-cutout-defers-unsafe-derivative", !deferredCutout.Fragment.UsesGlslRuntimeControl &&
                deferredCutout.Fragment.AuthoringWarnings.Any(d => d is { Code: "SHADER_GLSL_DISCARD_DEFERRED", Source.Line: > 0, Hint: not null }),
                "a branch-local derivative keeps the color cutoff at the end and reports its source");
            // Each pass evaluates the cutout as a real fragment shader: derivatives and gl_FragCoord
            // take that pass's raster values, and a loop after the last discard keeps runtime control.
            var derivativeCutout = Cutout("if (fwidth(tex.x) + abs(dFdy(tex.y)) > 0.5) discard; gl_FragColor = vec4(1.0);");
            var fragCoordCutout = Cutout("if (mod(floor(gl_FragCoord.x / 8.0), 2.0) < 0.5) discard; gl_FragColor = vec4(gl_FragCoord.xy * 0.001, 0.0, 1.0);");
            var loopCutout = Cutout("if (tex.x < 0.25) discard; float s = 0.0; for (int i = -1; i <= 1; i++) s += tex.y * float(i + 2); gl_FragColor = vec4(s, s, s, 1.0);");
            Check("three-glsl-cutout-pass-local-inputs",
                MaterialShaderAuthoring.IsGlslDiscard(derivativeCutout.Fragment) && MaterialShaderAuthoring.IsGlslDiscard(fragCoordCutout.Fragment) &&
                loopCutout.Fragment.ThreeShadowCoverage is { UsesGlslRuntimeControl: true } &&
                ShaderProgram.ParseJson(loopCutout.Fragment.CanonicalJson).IrSha256 == loopCutout.Fragment.IrSha256,
                "derivatives and gl_FragCoord in cutout coverage, and a loop after the last discard, cook for color and shadow");

            var nestedCalls=Material("varying vec2 vUv;float inner(float x){if(x<0.0)return -x;return x+1.0;}float outer(float x){return inner(x)+inner(x-2.0);}void main(){gl_FragColor=vec4(outer(vUv.x),outer(vUv.y),0.0,1.0);}",out _);
            Check("glsl-nested-calls-values",Eval(nestedCalls,-1,3)==new Vector4(4,6,0,1),"multiple nested calls keep their own arguments and masked returns");
            Check("glsl-nested-calls-graph",nestedCalls.GraphFunctions.Length==2&&nestedCalls.GraphFunctions.Any(f=>f.Nodes.Any(n=>n.Operation=="Call"))&&ShaderProgram.ParseJson(nestedCalls.CanonicalJson).GraphFunctions.Length==2,"each helper has one graph body and nested calls survive serialization");
            var resourceFunction=Material("varying vec2 vUv;float f(float x){return x+vUv.x;}void main(){gl_FragColor=vec4(f(1.0),0.0,0.0,1.0);}",out var resourceCost);
            Check("glsl-function-global-inline",resourceFunction.GraphFunctions.Length==0&&Eval(resourceFunction,2,0).X==3&&resourceCost.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_COST"&&d.Message.Contains("f: resource-read",StringComparison.Ordinal)),"bound global is still evaluated inline and reason is reported");
            foreach (var checks in new[] { ShaderNumericChecks.PerNode, ShaderNumericChecks.FinalOutput })
            {
                var capturedGraph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, checks);
                var capturedGlsl = new ShaderGlslCompiler(capturedGraph);
                capturedGlsl.Bind("gain", capturedGraph.Uniform<ShaderFloat>("gain"));
                var captured = capturedGraph.BuildSurface("capturedUniform", GlslOutputs.Material(capturedGraph, capturedGlsl.CompileMaterial("""
                    uniform float gain;
                    float inner(float x) { return gain*x; }
                    float outer(float gain) { return inner(gain)+inner(2.0); }
                    void main() { gl_FragColor=vec4(outer(3.0),outer(4.0),0.0,1.0); }
                    """, "uniform-capture.glsl")));
                var restored = ShaderProgram.ParseJson(captured.CanonicalJson);
                var value = ShaderEvaluator.EvaluateSurface(restored, new Dictionary<string,Vector4>
                {
                    ["gain"] = new(.125f,0,0,0),
                    ["worldNormal"] = new(0,1,0,0)
                }).Emission;
                var generated = ShaderCompiler.Generate(restored, bindingAbi: MaterialShaderAuthoring.AbiFor(restored, MaterialShaderAuthoring.Vertex()));
                Check("glsl-function-uniform-capture", value == new Vector3(.625f,.75f,0)
                    && restored.CanonicalJson == captured.CanonicalJson && restored.GraphFunctions.Length == 2
                    && restored.GraphFunctions.All(f => f.Parameters.Length == 2 && f.Parameters[1].Name == "glslCapture0")
                    && generated.Success && generated.GeneratedSource.Contains("float glslFunction0(float glslArgument0, float glslCapture0)", StringComparison.Ordinal),
                    checks + " preserves module lookup, nested arguments, typed Slang function and saved IR");
            }
            string manyParameters=string.Join(",",Enumerable.Range(0,17).Select(i=>"float p"+i));
            string manyArguments=string.Join(",",Enumerable.Repeat("1.0",17));
            var many=Material($"float f({manyParameters}){{return p16;}}void main(){{gl_FragColor=vec4(f({manyArguments}),0.0,0.0,1.0);}}",out var manyCost);
            Check("glsl-function-17-inline",many.GraphFunctions.Length==0&&Eval(many,0,0).X==1&&manyCost.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_COST"&&d.Message.Contains("f: parameter-count",StringComparison.Ordinal)),"17 parameters keep the previous inline behavior and limit");
            var functionConstant=Material("const float A=0.25*2.0;float f(float x){return x+A;}void main(){gl_FragColor=vec4(f(1.0),0.0,0.0,1.0);}",out _);
            Check("glsl-function-global-const",functionConstant.GraphFunctions.Length==1&&Eval(functionConstant,0,0).X==1.5f,"constant expressions are available inside graph functions");
            var define=Material("#define GAIN 0.5\nvarying vec2 vUv; void main(){gl_FragColor=vec4(vUv * GAIN,0.0,1.0);}",out _);
            Check("glsl-object-macro",Eval(define,1,.5f)==new Vector4(.5f,.25f,0,1),"object macro expands to typed nodes");
            var constants=Material("const float A=0.25*2.0;const vec2 B=vec2(A,1.0-A);void main(){gl_FragColor=vec4(B,A,1.0);}",out _);
            Check("glsl-global-const",Eval(constants,0,0)==new Vector4(.5f,.5f,.5f,1),"global constant expressions and references");
            try{Material("varying vec2 vUv;const float A=vUv.x;void main(){gl_FragColor=vec4(A);}",out _);throw new Exception("nonconstant initializer accepted");}catch(ShaderBuildException e){Check("glsl-global-const-nonconstant",e.Diagnostic.Code=="SHADER_GLSL_TYPE",e.Diagnostic.Code);}
            try{Material("const float A=1.0;void main(){A=2.0;gl_FragColor=vec4(A);}",out _);throw new Exception("constant assignment accepted");}catch(ShaderBuildException e){Check("glsl-global-const-immutable",e.Diagnostic.Code.StartsWith("SHADER_GLSL_",StringComparison.Ordinal),e.Diagnostic.Code);}
            var reflect=Material("void main(){vec3 r=reflect(vec3(0.0,-1.0,0.0),vec3(0.0,1.0,0.0));gl_FragColor=vec4(r,1.0);}",out _);
            Check("glsl-reflect-value",Eval(reflect,0,0)==new Vector4(0,1,0,1),"reflection expression");
            var refract=Material("varying vec2 vUv;void main(){vec3 r=refract(vec3(vUv.x,-vUv.y,0.0),vec3(0.0,1.0,0.0),2.0);gl_FragColor=vec4(r,1.0);}",out _);
            Check("glsl-refract-normal",Eval(refract,0,1)==new Vector4(0,-1,0,1),"normal incidence");
            var oblique=Eval(refract,.3f,.9539392f);
            Check("glsl-refract-oblique",MathF.Abs(oblique.X-.6f)<.000001f&&MathF.Abs(oblique.Y+.8f)<.000001f,"oblique incidence follows the GLSL formula");
            Check("glsl-refract-total-internal",Eval(refract,1,0)==new Vector4(0,0,0,1),"total internal reflection returns zero without invalid sqrt");
            var matrix=Material("varying vec2 vUv; void main(){vec2 a=mat2(1.0,2.0,3.0,4.0)*vUv;gl_FragColor=vec4(a,0.0,1.0);}",out _);
            Check("glsl-mat2-column-major",Eval(matrix,2,3)==new Vector4(11,16,0,1),"GLSL matrix columns");
            var vectorMatrix=Material("varying vec2 vUv; void main(){vec2 a=vUv*mat2(1.0,2.0,3.0,4.0);gl_FragColor=vec4(a,0.0,1.0);}",out _);
            Check("glsl-vector-mat2",Eval(vectorMatrix,2,3)==new Vector4(8,18,0,1),"vector times GLSL matrix");
            var unrolled=Material("varying vec2 vUv; void main(){float a=0.0;for(int i=0;i<4;i++){if(float(i)>vUv.x) break;a+=1.0;}gl_FragColor=vec4(a,0.0,0.0,1.0);}",out var unrolledCompiler);
            Check("glsl-runtime-break",Eval(unrolled,1,.5f)==new Vector4(2,0,0,1)&&unrolledCompiler.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_RUNTIME"),"runtime break skips subsequent iterations");
            Check("glsl-cost-success",unrolledCompiler.LastCost.Nodes>0&&unrolledCompiler.LastCost.Loops.Any(x=>!x.Folded&&x.Reason=="bounded runtime loop")&&unrolledCompiler.Diagnostics.Count(d=>d.Code=="SHADER_GLSL_COST")==1,"successful lowering reports material loop and cost");
            var limited=new ShaderGraphBuilder();for(int i=0;i<4090;i++)limited.Constant((float)i);
            var limitedCompiler=new ShaderGlslCompiler(limited);
            try{limitedCompiler.CompileMaterial("float f(float x){return x+1.0;}void main(){gl_FragColor=vec4(f(1.0));}","limit.glsl");throw new Exception("node limit accepted");}
            catch(ShaderBuildException error){Check("glsl-cost-limit",error.Diagnostic.Code=="SHADER_NODE_BOUNDS"&&error.Diagnostic.Expected=="4096"&&error.Diagnostic.Actual=="4096"&&error.Diagnostic.Hint!.Contains("ShaderCapacity.DeviceBudget")&&limitedCompiler.LastCost.Nodes>0,"limit reports capacity and partial cost");}
            var smallBudget=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget,1024);var smallCompiler=new ShaderGlslCompiler(smallBudget);
            try{smallCompiler.CompileMaterial("void main(){gl_FragColor=vec4(1.0,2.0,3.0,1.0);}","budget.glsl");throw new Exception("budget accepted");}
            catch(ShaderBuildException error){Check("glsl-cost-budget",error.Diagnostic.Code=="DEVICE_BUDGET_INPUT"&&error.Diagnostic.Expected=="1024"&&long.Parse(error.Diagnostic.Actual!)>1024&&error.Diagnostic.Hint!.Contains("textures")&&smallCompiler.LastCost.Nodes>0,"budget reports bytes and partial cost");}
            var truncate=Material("void main(){vec3 a=vec3(vec4(1.0,2.0,3.0,4.0));gl_FragColor=vec4(a,1.0);}",out _);
            Check("glsl-vector-constructor-truncate",Eval(truncate,0,0)==new Vector4(1,2,3,1),"vector constructor selects the needed components");
            var matrixCast=Material("varying vec2 vUv;void main(){vec2 a=mat2(mat3(2.0))*vUv;gl_FragColor=vec4(a,0.0,1.0);}",out _);
            Check("glsl-matrix-constructor-cast",Eval(matrixCast,2,3)==new Vector4(4,6,0,1),"matrix constructor keeps upper-left components");
            var graph=new ShaderGraphBuilder();var post=new ShaderGlslCompiler(graph){KeepLegacyControlForTest=true};post.Bind("fragCoord",graph.Input<ShaderFloat2>("uv"));
            var fold=post.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<64;i++){if(a>p.x) break;a+=1.0;}c=vec4(a,0.0,0.0,1.0);}","fold.glsl");
            var foldProgram=graph.Build("foldProbe",fold);Check("glsl-fold-selected",foldProgram.UsesFoldRanges&&post.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_FOLD")&&ShaderProgram.ParseJson(foldProgram.CanonicalJson).IrSha256==foldProgram.IrSha256&&ComputeShaderAuthoring.Generate(foldProgram).Success,"fold owns mask and state");
            Check("glsl-numeric-check-cost",post.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_COST"&&d.Message.Contains("numeric check calls",StringComparison.Ordinal)&&d.Message.Contains("ShaderNumericChecks.FinalOutput",StringComparison.Ordinal)),"PerNode diagnostic reports the Color snapshot and opt-in policy");
            var renderDefault=new RenderShaderBuilder(RenderShaderKind.Color,ShaderCapacity.DeviceBudget);
            var renderCompiler=new ShaderGlslCompiler(renderDefault.Graph);renderCompiler.Bind("fragCoord",renderDefault.Graph.Input<ShaderFloat2>("uv"));
            _=renderCompiler.CompilePost("void mainImage(out vec4 c,in vec2 p){c=vec4(p,0.0,1.0);}");
            Check("glsl-render-cost-syntax",renderDefault.Graph.NumericChecks==ShaderNumericChecks.PerNode&&renderCompiler.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_COST"&&d.Message.Contains("new RenderShaderBuilder(kind, capacity, ShaderNumericChecks.FinalOutput)",StringComparison.Ordinal)),"RenderShaderBuilder cost names its usable overload");
            var renderFinal=new RenderShaderBuilder(RenderShaderKind.Color,ShaderCapacity.DeviceBudget,ShaderNumericChecks.FinalOutput);
            var renderOther=new RenderShaderBuilder(RenderShaderKind.Color,ShaderCapacity.DeviceBudget,1024,ShaderNumericChecks.FinalOutput);
            var renderOther2=new RenderShaderBuilder(RenderShaderKind.Color,ShaderCapacity.DeviceBudget,ShaderNumericChecks.FinalOutput,1024);
            Check("glsl-render-overloads",renderFinal.Graph.NumericChecks==ShaderNumericChecks.FinalOutput&&renderOther.Graph.InputBudgetBytes==1024&&renderOther2.Graph.InputBudgetBytes==1024,"all numeric check overloads preserve budget and policy");
            try{renderFinal.Build("outside",renderFinal.Graph.Constant(Vector4.One));throw new Exception("non-GLSL render output accepted");}catch(ShaderBuildException error){Check("glsl-render-scope",error.Diagnostic.Code=="SHADER_NUMERIC_CHECKS_SCOPE",error.Diagnostic.Code);}
            try{_=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard,ShaderNumericChecks.FinalOutput);throw new Exception("G-buffer FinalOutput accepted");}catch(RenderContractException error){Check("glsl-gbuffer-scope",error.Code=="SHADER_NUMERIC_CHECKS_SCOPE",error.Code);}
            var finalGraph=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget,ShaderNumericChecks.FinalOutput);
            var finalCompiler=new ShaderGlslCompiler(finalGraph);finalCompiler.Bind("fragCoord",finalGraph.Input<ShaderFloat2>("uv"));
            var finalValue=finalCompiler.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<4;i++){a+=p.x;}c=vec4(a,0.0,0.0,1.0);}");
            var finalProgram=finalGraph.Build("finalProbe",GlslOutputs.Color(finalGraph,finalValue));
            try{_=RenderGBufferLightingDefinition.FromProgram(finalProgram,RenderGBufferLayout.Standard);throw new Exception("G-buffer FinalOutput program accepted");}catch(RenderContractException error){Check("glsl-gbuffer-program-scope",error.Code=="SHADER_NUMERIC_CHECKS_SCOPE",error.Code);}
            var finalRead=ShaderProgram.ParseJson(finalProgram.CanonicalJson);
            var finalSource=ColorShaderAuthoring.Generate(finalProgram).GeneratedSource;
            Check("glsl-final-output-roundtrip",finalProgram.IrSchemaVersion==38&&finalRead.NumericChecks==ShaderNumericChecks.FinalOutput&&finalRead.CanonicalJson==finalProgram.CanonicalJson,"explicit policy survives canonical IR");
            Check("glsl-final-output-emission",finalSource.Contains("asuint(_engineN",StringComparison.Ordinal)&&!finalSource.Contains("= _engineComputeCheck(",StringComparison.Ordinal)&&!finalSource.Contains("= _engineWhenCheck(",StringComparison.Ordinal),"only the final value has the generated numeric guard");
            foreach (var (kind, cutout) in new[] { ("opaque", false), ("unlit-cutout", true), ("lit", false), ("physical", false), ("physical-cutout", true) })
            {
                var materialGraph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
                var glsl = GlslInputs.Material(materialGraph, materialGraph.Constant(0f));
                string predicate = cutout ? "bool hidden(float x){return 1.0 / x < 0.4;}" : "";
                string discard = cutout ? "if(hidden(vUv.x)) discard;" : "";
                ShaderMaterialSurface materialSurface = kind.StartsWith("physical", StringComparison.Ordinal)
                    ? glsl.CompileLitPhysicalMaterial(predicate + "void main(){" + discard + "materialClearcoat=0.3;}")
                    : kind == "lit" ? glsl.CompileLitMaterial("void main(){materialRoughness=0.3;}")
                    : GlslOutputs.Material(materialGraph, glsl.CompileMaterial(predicate + "void main(){" + discard + "gl_FragColor=vec4(0.1,0.2,0.3,1.0);}"));
                var shader = materialGraph.BuildSurface("surface", materialSurface);
                var restored = ShaderProgram.ParseJson(shader.CanonicalJson);
                var generated = ShaderCompiler.Generate(restored, bindingAbi: MaterialShaderAuthoring.AbiFor(restored));
                Check("glsl-final-material-" + kind, generated.Success && restored.NumericChecks == ShaderNumericChecks.FinalOutput &&
                    restored.Capacity == ShaderCapacity.DeviceBudget && restored.CanonicalJson == shader.CanonicalJson &&
                    MaterialShaderAuthoring.IsMasked(restored) == cutout &&
                    (!cutout || generated.GeneratedSource.Contains("0x7f800000u", StringComparison.Ordinal)),
                    "GLSL material retains its explicit budget, numeric policy and coverage through saved IR");
            }
            var nonGlslSurface = new ShaderGraphBuilder(ShaderCapacity.Standard, ShaderNumericChecks.FinalOutput);
            try
            {
                _ = nonGlslSurface.BuildSurface("outsideSurface", GlslOutputs.Material(nonGlslSurface, nonGlslSurface.Constant(Vector4.One)));
                throw new Exception("non-GLSL surface accepted");
            }
            catch (ShaderBuildException error)
            {
                Check("glsl-final-material-scope", error.Diagnostic.Code == "SHADER_NUMERIC_CHECKS_SCOPE", error.Diagnostic.Code);
            }
            var outside=new ShaderGraphBuilder(ShaderCapacity.Standard,ShaderNumericChecks.FinalOutput);
            try{outside.Build("outside",outside.Constant(Vector4.One));throw new Exception("non-GLSL output accepted");}catch(ShaderBuildException error){Check("glsl-final-output-scope",error.Diagnostic.Code=="SHADER_NUMERIC_CHECKS_SCOPE"&&error.Diagnostic.Hint!.Contains("PerNode"),error.Diagnostic.Code);}
            var shadowGraph=new ShaderGraphBuilder(ShaderCapacity.Standard,ShaderNumericChecks.FinalOutput);
            var shadow=shadowGraph.ShadowMap2D("shadow");_=shadowGraph.ShadowVisibility(shadow,shadowGraph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
            var shadowCompiler=new ShaderGlslCompiler(shadowGraph);shadowCompiler.Bind("fragCoord",shadowGraph.Input<ShaderFloat2>("uv"));var shadowRgba=shadowCompiler.CompilePost("void mainImage(out vec4 c,in vec2 p){c=vec4(1.0);}");
            var shadowProgram=shadowGraph.Build("finalShadow",GlslOutputs.Color(shadowGraph,shadowRgba));
            var shadowSource=ColorShaderAuthoring.Wrap(shadowProgram,ColorShaderAuthoring.Generate(shadowProgram));
            Check("glsl-final-shadow-nonfinite",shadowSource.Contains("if(!_engineSampleFinite(position))return asfloat(2143289344);",StringComparison.Ordinal)&&shadowSource.Contains("if(depth<0||depth>1){_engineSampleInvalid=true;return 0;}",StringComparison.Ordinal),"nonfinite intermediate propagates while finite depth bounds remain checked");
            var unrolledFold=Material("varying vec2 vUv;void main(){float a=0.0;for(int i=0;i<64;i++){if(a>vUv.x) break;a+=1.0;}gl_FragColor=vec4(a,0.0,0.0,1.0);}",out _);
            Check("glsl-fold-cpu-reference",new[]{0f,2.5f,100f}.All(x=>ShaderEvaluator.EvaluateFoldForTest(foldProgram,new Dictionary<string,Vector4>{{"uv",new(x,0,0,0)}})==Eval(unrolledFold,x,0)),"folded break matches expanded CPU reference");
            var forcedGraph=new ShaderGraphBuilder();var forcedCompiler=new ShaderGlslCompiler(forcedGraph){ForceUnrollForTest=true};forcedCompiler.Bind("fragCoord",forcedGraph.Input<ShaderFloat2>("uv"));
            var forcedValue=forcedCompiler.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<64;i++){if(a>p.x) break;a+=1.0;}c=vec4(a,0.0,0.0,1.0);}","fold.glsl");
            var forcedProgram=forcedGraph.Build("forcedProbe",forcedValue);
            Check("glsl-fold-forced-cpu",!forcedProgram.UsesFoldRanges&&new[]{0f,2.5f,100f}.All(x=>ShaderEvaluator.EvaluateFoldForTest(foldProgram,new Dictionary<string,Vector4>{{"uv",new(x,0,0,0)}})==Eval(forcedProgram,x,0)),"same GLSL folded and forced-unrolled");
            try{_ = ShaderEvaluator.Evaluate(foldProgram,new Dictionary<string,Vector4>{{"uv",Vector4.Zero}});throw new Exception("public fold evaluation accepted");}catch(ShaderBuildException error){Check("glsl-fold-public-reference-refused",error.Diagnostic.Code=="SHADER_REFERENCE_FOLD",error.Diagnostic.Code);}
            var ug=new ShaderGraphBuilder();var uc=new ShaderGlslCompiler(ug);uc.Bind("fragCoord",ug.Input<ShaderFloat2>("uv"));
            var uv=uc.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0,b=0.0,d=0.0,e=0.0,f=0.0;for(int i=0;i<2;i++){a+=1.0;b+=1.0;d+=1.0;e+=1.0;f+=1.0;}c=vec4(a+b+d+e+f,0.0,0.0,1.0);}","unroll.glsl");
            var up=ug.Build("unrollProbe",uv);Check("glsl-wide-state-unrolled",!up.UsesFoldRanges&&uc.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_UNROLLED")&&ShaderEvaluator.Evaluate(up,new Dictionary<string,Vector4>{{"uv",Vector4.Zero}}).X==10,"five carried values expand");
            var maxg=new ShaderGraphBuilder();var maxc=new ShaderGlslCompiler(maxg);maxc.Bind("fragCoord",maxg.Input<ShaderFloat2>("uv"));
            var maxv=maxc.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<256;i++){a+=1.0;}c=vec4(a,0.0,0.0,1.0);}","max.glsl");
            Check("glsl-loop-256",maxg.Build("maxLoop",maxv).UsesFoldRanges,"256 iterations remain within the stated limit");
            var fg=new ShaderGraphBuilder();var fc=new ShaderGlslCompiler(fg);fc.Bind("fragCoord",fg.Input<ShaderFloat2>("uv"));
            var fv=fc.CompilePost("float twice(float x){return x*2.0;}void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<4;i++){a+=twice(p.x);}c=vec4(a,0.0,0.0,1.0);}","fold-function.glsl");
            var fp=fg.Build("foldFunction",fv);Check("glsl-fold-pure-function",fp.UsesFoldRanges&&fc.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_FOLD")&&ComputeShaderAuthoring.Generate(fp).Success,"inlined pure helper fits carried state");
            var rg=new ShaderGraphBuilder();var rc=new ShaderGlslCompiler(rg){KeepLegacyControlForTest=true};rc.Bind("fragCoord",rg.Input<ShaderFloat2>("uv"));
            var rv=rc.CompilePost("float f(float x){float a=0.0;for(int i=0;i<8;i++){if(a>x)return a;a+=1.0;}return a;}void mainImage(out vec4 c,in vec2 p){c=vec4(f(p.x),0.0,0.0,1.0);}","fold-return.glsl");
            var rp=rg.Build("foldReturn",rv);Check("glsl-fold-return-mask",(rp.UsesFoldRanges||rp.GraphFunctions.Any(f=>f.Nodes.Any(n=>n.Operation=="FoldRange")))&&rc.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_FOLD")&&ComputeShaderAuthoring.Generate(rp).Success,"fold carries return value and mask");
            var mg=new ShaderGraphBuilder();var mc=GlslInputs.Material(mg,mg.Constant(0f));
            var materialRgba=mc.CompileMaterial("varying vec2 vUv; void main(){gl_FragColor=vec4(vUv,0.5,1.0);}","material.glsl");
            var surface=mg.BuildSurface("glslSurface",GlslOutputs.Material(mg,materialRgba));MaterialShaderAuthoring.Validate(surface,MaterialShaderAuthoring.Vertex());
            var materialValue=ShaderEvaluator.EvaluateSurface(surface,new Dictionary<string,Vector4>{{"uv",new(.25f,.75f,0,0)},{"worldNormal",new(0,0,1,0)}});
            Check("glsl-material-emission",materialValue.BaseColor==new Vector4(0,0,0,1)&&materialValue.Emission==new Vector3(.25f,.75f,.5f),"opaque unlit emission boundary");
            Check("glsl-material-extra-inputs-unused",!surface.Parameters.Any(p=>p.Name is "worldPosition" or "worldViewDirection"),"unused world inputs are deferred");
            foreach(var input in new[]{(Glsl:"vWorldPosition",Parameter:"worldPosition"),(Glsl:"vViewDirection",Parameter:"worldViewDirection")})
            {
                var g=new ShaderGraphBuilder();var c=GlslInputs.Material(g,g.Constant(0f));
                var rgba=c.CompileMaterial($"varying vec3 {input.Glsl};void main(){{gl_FragColor=vec4({input.Glsl}.x,0.0,0.0,1.0);}}");
                var program=g.BuildSurface("glslSurface",GlslOutputs.Material(g,rgba));
                MaterialShaderAuthoring.Validate(program,MaterialShaderAuthoring.Vertex());
                var generated=ShaderCompiler.Generate(program,bindingAbi:MaterialShaderAuthoring.AbiFor(program));
                Check("glsl-material-"+input.Glsl,program.Parameters.Any(p=>p.Name==input.Parameter)&&generated.Success,string.Join("; ",generated.Diagnostics.Select(d=>d.Code+": "+d.Message)));
            }
            var pg=new ShaderGraphBuilder();var pc=GlslInputs.Post(pg,pg.Constant(0f),pg.Constant(new Vector2(100,200)));
            var postColor=GlslOutputs.Color(pg,pc.CompilePost("uniform vec3 iResolution;void mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.5,1.0);}","post.glsl"));
            var postProgram=pg.Build("glslPost",postColor);ColorShaderAuthoring.Validate(postProgram);
            Check("glsl-post-lower-left",ShaderEvaluator.Evaluate(postProgram,new Dictionary<string,Vector4>{{"uv",new(.25f,.75f,0,0)}})==new Vector4(.25f,.25f,.5f,1),"pixel coordinate flips Y");
            ShaderProgram Display(ColorOutputEncoding encoding)
            {
                var g=new ShaderGraphBuilder();var c=GlslInputs.Post(g);
                var value=c.CompilePost("void mainImage(out vec4 c,in vec2 p){c=vec4(0.5,1.0,2.0,1.0);}","display.glsl");
                return g.Build("displayProbe",GlslOutputs.Color(g,value,encoding));
            }
            var linear=Display(ColorOutputEncoding.SceneLinear);var display=Display(ColorOutputEncoding.DisplaySrgb);
            Check("glsl-display-contract-ir",linear.ColorOutputEncoding==ColorOutputEncoding.SceneLinear&&!linear.CanonicalJson.Contains("colorOutputEncoding")&&display.ColorOutputEncoding==ColorOutputEncoding.DisplaySrgb&&ShaderProgram.ParseJson(display.CanonicalJson).IrSha256==display.IrSha256&&ColorShaderAuthoring.Generate(display).Success,"opt-in encoding survives IR, default omits it");
            var builder=new RenderAuthoringBuilder();var output=builder.Shader("display",builder.SceneColor,display);var plan=builder.Build(output);
            Check("glsl-display-plan-roundtrip",RenderAuthoringPlanJson.Parse(plan.CanonicalJson).OutputResource==plan.OutputResource,"common plan retains display output");
            try{builder.ToneMap("illegal",output);throw new Exception("display consumed");}catch(RenderContractException e){Check("glsl-display-consumer-rejected",e.Code=="COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL",e.Code);}
            try{GlslOutputs.Material(mg,materialRgba,ColorOutputEncoding.DisplaySrgb);throw new Exception("display material accepted");}catch(RenderContractException e){Check("glsl-display-material-rejected",e.Code=="COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED",e.Code);}
            ShaderProgram Warn(ColorOutputEncoding encoding)
            {
                var g=new ShaderGraphBuilder();var c=GlslInputs.Post(g);
                var value=c.CompilePost("vec3 LinearToSrgb(vec3 x){return x;}void mainImage(out vec4 c,in vec2 p){c=vec4(LinearToSrgb(vec3(0.5)),1.0);}","warning.glsl");
                return g.Build("warningProbe",GlslOutputs.Color(g,value,encoding));
            }
            Check("glsl-double-encoding-warning",ColorShaderAuthoring.Generate(Warn(ColorOutputEncoding.SceneLinear)).Diagnostics.Any(d=>d.Code=="GLSL_POST_DOUBLE_SRGB"&&d.Severity=="warning")&&!Warn(ColorOutputEncoding.DisplaySrgb).AuthoringWarnings.Any(),"warning only, display output is explicit");
            var genericGraph=new ShaderGraphBuilder();var genericCompiler=GlslInputs.Post(genericGraph);
            var genericRgba=genericCompiler.CompilePost("vec3 LinearToSrgb(vec3 x){return x;}void mainImage(out vec4 c,in vec2 p){c=vec4(LinearToSrgb(vec3(0.5)),1.0);}");
            var genericOutput=GlslOutputs.Color(genericGraph,genericRgba);
            Check("glsl-generic-display-no-warning",genericGraph.Build("genericDisplay",genericOutput,ColorOutputEncoding.DisplaySrgb).AuthoringWarnings.Length==0,"generic Color output selection suppresses the warning");
            RenderColor ComposeDisplay(RenderAuthoringComposer composer)
            {
                var forward=composer.Forward("geometry","scene","view");var shader=new RenderShaderBuilder();
                return composer.Color("display",forward.Color,shader.Build("commonDisplay",shader.Graph.Constant(Vector4.One,ShaderSemantic.LinearColor),ColorOutputEncoding.DisplaySrgb));
            }
            var common=RenderAuthoringComposer.CaptureCommon(ComposeDisplay,RenderTargetProfile.WindowsLight);
            Check("glsl-display-common-export",common.Plan.InspectPasses().Last().Program!.ColorOutputEncoding==ColorOutputEncoding.DisplaySrgb,"common capture retains final encoding without automatic tone");
            var webCheck=RenderTargetSupport.Check(common.Plan,"webgpu");
            Check("glsl-display-other-target-rejected",!webCheck.CanExecute&&webCheck.Diagnostics.Any(d=>d.Code=="COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED"),"unsupported target diagnosed before execution");
            try{RenderAuthoringComposer.CaptureCommon(ComposeDisplay,RenderTargetProfile.WindowsStandard);throw new Exception("effects after display accepted");}
            catch(RenderContractException e){Check("glsl-display-profile-effects-rejected",e.Code=="COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL",e.Code);}
            var lazyGraph=new ShaderGraphBuilder();var lazyCompiler=GlslInputs.Post(lazyGraph);
            var lazyOutput=lazyCompiler.CompilePost("uniform float iTime;uniform vec3 iResolution;uniform sampler2D iChannel0;void mainImage(out vec4 c,in vec2 p){c=vec4(1.0);}","unused.glsl");
            var lazyProgram=lazyGraph.Build("glslUnused",GlslOutputs.Color(lazyGraph,lazyOutput));
            Check("glsl-runtime-inputs-unused",lazyProgram.Resources.Length==0&&!lazyProgram.Parameters.Any(p=>p.Kind=="uniform"),"unused declarations do not allocate host inputs");
            var ownedGraph=new ShaderGraphBuilder();var ownedCompiler=GlslInputs.Post(ownedGraph);
            var ownedOutput=ownedCompiler.CompilePost("uniform float iTime;uniform vec3 iResolution;uniform sampler2D iChannel0;void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy)+vec4(iTime,0.0,0.0,0.0);}","inputs.glsl");
            var ownedProgram=ownedGraph.Build("glslRuntimeInputs",GlslOutputs.Color(ownedGraph,ownedOutput));
            Check("glsl-runtime-inputs-used",ownedProgram.Resources is [{Name:"glslSceneColor",Kind:"colorBuffer"}]&&ownedProgram.Parameters.Count(p=>p.Kind=="uniform")==2&&ownedProgram.Parameters.Any(p=>p.Name=="glslTime")&&ownedProgram.Parameters.Any(p=>p.Name=="glslResolution")&&ColorShaderAuthoring.Generate(ownedProgram).Success,"used SceneColor, clock and extent are explicit");
            var ng=new ShaderGraphBuilder();var bad=ng.Sqrt(ng.Constant(-1f));var hidden=ng.Select(ng.Constant(false),bad,ng.Constant(1f));
            var hiddenProgram=ng.Build("hidden",ng.Vector4(hidden,ng.Constant(0f),ng.Constant(0f),ng.Constant(1f)));
            try{_ = ShaderEvaluator.Evaluate(hiddenProgram,new Dictionary<string,Vector4>());throw new Exception("hidden nonfinite accepted");}catch(ShaderBuildException error){Check("glsl-cpu-hidden-nonfinite",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE",error.Diagnostic.Code);}
            var functionNan=Material("varying vec2 vUv;\nfloat f(float x){\n return sqrt(x);\n}\nvoid main(){float a=f(vUv.x);float b=f(vUv.y);if(vUv.x<0.0)a=0.0;gl_FragColor=vec4(a,b,0.0,1.0);}",out _);
            try{_ = Eval(functionNan,-1,1);throw new Exception("function nonfinite accepted");}
            catch(ShaderBuildException error){Check("glsl-cpu-function-nonfinite-location",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE"&&error.Diagnostic.Source is {File:"test.glsl",Line:3},error.Diagnostic.ToString());}
            var branchNan=Material("varying vec2 vUv;\nfloat f(float x){\n if(x<0.0)return sqrt(-x);\n return 1.0;\n}\nvoid main(){gl_FragColor=vec4(f(vUv.x),0.0,0.0,1.0);}",out _);
            try{_ = Eval(branchNan,1,0);throw new Exception("function branch nonfinite accepted");}
            catch(ShaderBuildException error){Check("glsl-cpu-function-branch-nonfinite",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE"&&error.Diagnostic.Source is {File:"test.glsl",Line:3},error.Diagnostic.ToString());}
            void Rejected(string id,string source,string code)
            {
                try{_ = Material(source,out _);throw new Exception("accepted "+id);}catch(ShaderBuildException error){Check(id,error.Diagnostic.Code==code&&error.Diagnostic.Source is {File:"test.glsl",Line:>0,Column:>0},error.Diagnostic.Code);}
            }
            Rejected("glsl-reject-alpha","void main(){gl_FragColor=vec4(0.5);}","SHADER_GLSL_TYPE");
            var boundedWhile = Material("void main(){while(true){} }", out var boundedWhileCompiler);
            Check("glsl-accept-while", Eval(boundedWhile, 0, 0) == Vector4.Zero
                && boundedWhileCompiler.Diagnostics.Any(d => d.Code == "SHADER_GLSL_LOOP_RUNTIME" && d.Actual == "256"), "the original while terminates at the cap");
            Rejected("glsl-reject-while-nonboolean", "void main(){\nwhile(1){} }", "SHADER_GLSL_TYPE");
            var runtimeLoops = Material("varying vec2 vUv; float f(float n){float total=0.0; for(int i=int(n);i>=0;i-=1){if(i==3)continue;if(i==1)return total;total+=float(i);}return -1.0;} void main(){ int i=0; do{++i;if(i==1)continue;if(i==3)break;}while(i<10); gl_FragColor=vec4(f(vUv.x),float(i),engineLoopLimitReached?1.0:0.0,1.0); }", out _);
            Check("glsl-runtime-return-continue-break", Eval(runtimeLoops, 5, 0) == new Vector4(11, 3, 0, 1)
                && Eval(runtimeLoops, 0, 0) == new Vector4(-1, 3, 0, 1), "decreasing dynamic for, continue update, early function return, do break");
            var runtimeSlang = ShaderCompiler.Generate(runtimeLoops);
            Check("glsl-runtime-loop-ir", runtimeLoops.IrSchemaVersion == 54 && runtimeSlang.Success
                && runtimeSlang.GeneratedSource.Contains("[loop]", StringComparison.Ordinal)
                && runtimeSlang.GeneratedSource.Contains("[branch]", StringComparison.Ordinal)
                && Eval(ShaderProgram.ParseJson(runtimeLoops.CanonicalJson), 5, 0) == new Vector4(11, 3, 0, 1), "typed loop and nested call survive IR roundtrip");
            var cap = Material("varying vec2 vUv;void main(){float x=0.0;while(x<vUv.x){if(x<0.0)x=sqrt(x);else{x+=1.0;}}gl_FragColor=vec4(x,engineLoopLimitReached?1.0:0.0,0.0,1.0);}", out _, 4);
            Check("glsl-runtime-loop-cap-witness", Eval(cap, 8, 0) == new Vector4(4, 1, 0, 1)
                && Eval(cap, 4, 0) == new Vector4(4, 0, 0, 1), "cap only reports a missing iteration, and untaken math does not execute");
            var postRuntimeGraph = new ShaderGraphBuilder();
            var postRuntimeCompiler = GlslInputs.Post(postRuntimeGraph);
            var postRuntimeRgba = postRuntimeCompiler.CompilePost("""
                void mainImage(out vec4 result, in vec2 pixel) {
                    mat4 basis = mat4(1.0);
                    float total = 0.0;
                    int tick = 0;
                    while (tick < 2) { total += pixel.x + iResolution.y; tick++; }
                    result = basis * vec4(total, pixel.y, iResolution.x, 1.0);
                }
                """);
            var postRuntime = postRuntimeGraph.Build("runtimePost", GlslOutputs.Color(postRuntimeGraph, postRuntimeRgba));
            Check("glsl-runtime-post-shared-bindings", ShaderCompiler.Generate(postRuntime).Success &&
                ShaderEvaluator.Evaluate(postRuntime, new Dictionary<string, Vector4> { ["uv"] = new(.25f, .75f, 0, 0), ["glslResolution"] = new(16, 8, 0, 0) }) == new Vector4(24, 2, 16, 1),
                "deferred compound post inputs are valid inside the loop and afterwards");
            const string entryHelper = "vec4 adjust(vec4 value){mat4 basis=mat4(1.0);int count=0;while(count<2){value.x+=0.125;count++;}return basis*value;}";
            var vertexRangeGraph = new ShaderGraphBuilder();
            var vertexRange = vertexRangeGraph.BuildVertex(GlslInputs.Vertex(vertexRangeGraph, vertexRangeGraph.Constant(0f))
                .CompileVertex(entryHelper + "void main(){transformed=adjust(vec4(position,1.0)).xyz;}", 0.25f));
            var litRange = new RenderShaderBuilder(RenderShaderKind.Material);
            var litDefinition = litRange.BuildSurface("litRange", GlslInputs.Material(litRange.Graph, litRange.Graph.Constant(0f))
                .CompileLitMaterial(entryHelper + "void main(){materialEmission=adjust(vec4(0.0,0.0,0.0,1.0)).rgb;}"));
            var transparentRange = new RenderShaderBuilder(RenderShaderKind.Material);
            var transparentRgba = GlslInputs.Material(transparentRange.Graph, transparentRange.Graph.Constant(0f))
                .CompileTranslucentMaterial(entryHelper + "void main(){gl_FragColor=adjust(vec4(0.0,0.0,0.0,0.5));}");
            var transparentDefinition = transparentRange.BuildPremultipliedSurface("translucentRange", GlslOutputs.TranslucentMaterial(transparentRange.Graph, transparentRgba));
            var passRangeGraph = new ShaderGraphBuilder();
            var passRange = passRangeGraph.Build("passRange", GlslInputs.Pass(passRangeGraph)
                .CompilePass(entryHelper + "void main(){gl_FragColor=adjust(vec4(1.0));}"));
            foreach (var program in new[] { vertexRange, litDefinition.Program, transparentDefinition.Program, passRange, postRuntime })
            {
                var generated = program == passRange ? ComputeShaderAuthoring.Generate(program) : program == postRuntime ? ColorShaderAuthoring.Generate(program)
                    : ShaderCompiler.Generate(program, bindingAbi: program == vertexRange ? "engine-shader-function-v1" : MaterialShaderAuthoring.AbiFor(program));
                if (!program.UsesGlslRuntimeControl || !generated.Success)
                    throw new InvalidOperationException($"{program.EntryPoint}: runtime={program.UsesGlslRuntimeControl}; {generated.DiagnosticsJson}");
                Check("glsl-range-entry-" + program.EntryPoint, true, "while and mat4 generate source for this entry");
            }
            var unusedArrayGraph = new ShaderGraphBuilder();
            var unusedArray = unusedArrayGraph.Build("unusedArray", GlslInputs.Pass(unusedArrayGraph).CompilePass("void main(){float a[2];}", "test.glsl"));
            Check("glsl-accept-array", Eval(unusedArray, 0, 0) == Vector4.Zero, "the original array source has the default Compute output");
            Rejected("glsl-reject-array-index", "void main(){float a[2];gl_FragColor=vec4(a[2]);}", "SHADER_GLSL_INDEX_BOUND");
            Rejected("glsl-reject-array-size", "void main(){float a[17];}", "SHADER_GLSL_ARRAY_BOUND");
            var aggregates = Material("""
                struct IncidentLight { vec3 color; vec3 direction; bool visible; };
                struct ReflectedLight { vec3 directDiffuse; vec3 directSpecular; vec3 indirectDiffuse; vec3 indirectSpecular; };
                const float weights[3] = float[3](1.0, 2.0, 3.0);
                IncidentLight adjust(IncidentLight light, float weight) {
                    light.color = light.color * weight;
                    return light;
                }
                void main() {
                    IncidentLight lights[3];
                    lights[0] = IncidentLight(vec3(2.0, 0.0, 0.0), vec3(1.0), true);
                    lights[1] = IncidentLight(vec3(0.0, 2.0, 0.0), vec3(1.0), false);
                    lights[2] = IncidentLight(vec3(0.0, 0.0, 2.0), vec3(1.0), true);
                    ReflectedLight reflected = ReflectedLight(vec3(0.0), vec3(0.0), vec3(0.0), vec3(0.0));
                    int item = -1;
                    while (item < 4) {
                        lights[item].direction[2] = 1.0;
                        IncidentLight light = adjust(lights[item], weights[item]);
                        if (light.visible) reflected.directDiffuse += light.color * light.direction.z;
                        item++;
                    }
                    gl_FragColor = vec4(reflected.directDiffuse, 1.0);
                }
                """, out _);
            Check("glsl-cpu-aggregates", Eval(aggregates, 0, 0) == new Vector4(4, 0, 12, 1), "struct calls, aggregate loop state and clamped read/write");
            Rejected("glsl-reject-struct-field", "struct Lamp { float watt; }; void main(){Lamp sample = Lamp(1.0);gl_FragColor=vec4(sample.lumen);}", "SHADER_GLSL_STRUCT_FIELD");
            Rejected("glsl-reject-recursion","float f(float x){return f(x);} void main(){gl_FragColor=vec4(1.0);}","SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-indirect-recursion","float f(float x){return g(x);}float g(float x){return f(x);}void main(){gl_FragColor=vec4(1.0);}","SHADER_GLSL_UNSUPPORTED");
            var unusedOut = Material("void f(out float x){} void main(){gl_FragColor=vec4(1.0);}", out _);
            Check("glsl-accept-out-parameter", Eval(unusedOut, 0, 0) == Vector4.One, "the original shader still outputs white");
            var unusedInOut = Material("void f(inout float x){} void main(){gl_FragColor=vec4(1.0);}", out var inOutDeclaration);
            Check("glsl-accept-inout-declaration", Eval(unusedInOut, 0, 0) == Vector4.One
                && inOutDeclaration.Diagnostics.Any(d => d.Code == "SHADER_GLSL_COST" && d.Message.Contains("f: parameter-writeback", StringComparison.Ordinal))
                && inOutDeclaration.LastCost.Functions.All(f => f.Name != "f"), "the unused helper emits no graph calls and reports why writeback helpers are inlined");
            var inOut = Material("varying vec2 vUv; void f(inout float x){x+=0.25;} void g(out float x){x=0.5;} void main(){vec2 a=vUv;if(vUv.x>0.0)f(a.x);g(a.y);gl_FragColor=vec4(a,0.0,1.0);}", out var inOutCall);
            Check("glsl-accept-inout-cost", Eval(inOut, 0.25f, 0) == new Vector4(0.5f, 0.5f, 0, 1)
                && Eval(inOut, 0, 0) == new Vector4(0, 0.5f, 0, 1)
                && inOutCall.LastCost.Functions.Any(f => f is { Name: "f", Calls: 1, Nodes: > 0 })
                && inOutCall.Diagnostics.Any(d => d.Code == "SHADER_GLSL_COST" && d.Message.Contains("f: parameter-writeback", StringComparison.Ordinal)),
                "masked writeback updates the caller's swizzle and reports calls and nodes");
            Rejected("glsl-reject-out-recursion", "void f(out float x){f(x);}\nvoid main(){gl_FragColor=vec4(1.0);}", "SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-inout-rvalue", "void f(inout float x){x+=1.0;}\nvoid main(){f(1.0);gl_FragColor=vec4(1.0);}", "SHADER_GLSL_TYPE");
            var longLoop = Material("void main(){for(int i=0;i<257;i++){}gl_FragColor=vec4(1.0);}", out _);
            Check("glsl-accept-loop-bound", Eval(longLoop, 0, 0) == Vector4.One && longLoop.UsesGlslRuntimeControl, "formerly rejected constant for uses a bounded runtime loop");
            try { _ = Material("void main(){\nfor(int i=0;i<257;i++){}gl_FragColor=vec4(1.0);}", out _, 2049); throw new Exception("invalid runtime loop limit accepted"); }
            catch (ShaderBuildException error) { Check("glsl-reject-runtime-loop-limit", error.Diagnostic.Code == "SHADER_GLSL_LOOP_BOUND" && error.Diagnostic.Source is { Line: 2, Column: 1 }, error.Diagnostic.Code); }
            Rejected("glsl-reject-unknown","void main(){gl_FragColor=vec4(vUvv,0.0,1.0);}","SHADER_GLSL_SYMBOL");
            var nestedRuntime = Material("void main(){for(int i=0;i<1;i++){for(int j=0;j<1;j++){for(int k=0;k<1;k++){}}}gl_FragColor=vec4(1.0);}", out _);
            Check("glsl-accept-three-loops", Eval(nestedRuntime, 0, 0) == Vector4.One && nestedRuntime.UsesGlslRuntimeControl, "three legacy-shaped loops use real control flow");
            Rejected("glsl-reject-runtime-loop-depth", "void main(){\n" + string.Concat(Enumerable.Repeat("while(true){", 17)) + new string('}', 17) + "}", "SHADER_GLSL_LOOP_BOUND");
            var unusedProduct = Material("void main(){mat2 a=mat2(1.0);mat2 b=a*a;gl_FragColor=vec4(1.0);}", out _);
            Check("glsl-accept-matrix-product", Eval(unusedProduct, 0, 0) == Vector4.One, "the original product shader remains white");
            Rejected("glsl-reject-mismatched-matrix-product", "void main(){mat2 first=mat2(1.0); mat3 second=mat3(1.0); mat2 result=first*second;}", "SHADER_GLSL_TYPE");
            var matrices = Material("""
                const mat4 scale = mat4(2.0);
                void main() {
                    mat4 transform = mat4(1.0);
                    transform[3][0] = 3.0;
                    mat4 identity = inverse(transform) * transform;
                    mat4 product = transpose(outerProduct(vec4(1.0,2.0,3.0,4.0), vec4(2.0,3.0,4.0,5.0)));
                    gl_FragColor = vec4(determinant(identity), determinant(scale), matrixCompMult(product, mat4(1.0))[2][2], 1.0);
                }
                """, out _);
            Check("glsl-cpu-matrices", Eval(matrices, 0, 0) == new Vector4(1, 16, 12, 1), "mat4 indexing, inverse and matrix helpers");
            var aggregateGraph = new ShaderGraphBuilder();
            var aggregateCompiler = GlslInputs.Pass(aggregateGraph);
            aggregateCompiler.BindArray("weights", aggregateGraph.Uniform<ShaderFloat>("firstWeight"), aggregateGraph.Uniform<ShaderFloat>("secondWeight"));
            aggregateCompiler.BindMatrix("basis", aggregateGraph.Constant(Vector4.UnitX), aggregateGraph.Constant(Vector4.UnitY),
                aggregateGraph.Uniform<ShaderFloat4>("thirdColumn"), aggregateGraph.Constant(Vector4.UnitW));
            var aggregatePass = aggregateGraph.Build("aggregateBindings", aggregateCompiler.CompilePass("uniform float weights[2]; uniform mat4 basis; void main(){gl_FragColor=vec4(weights[0]+weights[1],basis[2][1],0.0,1.0);}"));
            var aggregateValues = ShaderEvaluator.Evaluate(aggregatePass, new Dictionary<string, Vector4>
            {
                ["firstWeight"] = Vector4.One, ["secondWeight"] = new(2, 0, 0, 0), ["thirdColumn"] = new(0, 4, 0, 0)
            });
            Check("glsl-cpu-aggregate-bindings", aggregateValues == new Vector4(3, 4, 0, 1) && ComputeShaderAuthoring.Generate(aggregatePass).Success,
                "owned uniform expressions bind vectors and scalars in array/column order");
            var targetTexture = new THREE.WebGLRenderTarget(32, 16, new()
            {
                minFilter = THREE.NearestFilter, magFilter = THREE.LinearFilter,
                wrapS = THREE.RepeatWrapping, wrapT = THREE.MirroredRepeatWrapping
            }).texture;
            targetTexture.CheckSampler("target");
            var targetSampler = ThreeImageSampler.For(targetTexture).Sampler;
            Check("three-target-filter", targetSampler.MinFilter == TextureFilter.Nearest &&
                targetSampler.MagFilter == TextureFilter.Linear && targetSampler.MipFilter == TextureMipFilter.None,
                "Independent minification and magnification without mips.");
            var postTarget = new THREE.WebGLRenderTarget(32, 16, new() { type = THREE.FloatType });
            var postGraph = ThreeGlslMath.Graph();
            var postCompiler = GlslInputs.ThreeQuad(postGraph, false, 0, new());
            foreach (var name in new[] { "simple", "retained", "sized", "raw", "gradient" })
            {
                var sample = postGraph.ThreeTargetImage(name, postTarget.texture, color: true);
                sample.ThreeTarget = true;
                postCompiler.BindResource(name, sample);
            }
            var postResult = postCompiler.CompilePass("""
                uniform sampler2D simple, retained, sized, raw, gradient;
                void main() {
                    vec2 uv = vec2(0.25);
                    gl_FragColor = texture2D(simple, uv) + texture2D(retained, uv)
                        + vec4(vec2(textureSize(sized, 0)), 0., 0.) + texelFetch(raw, ivec2(0), 0)
                        + textureGrad(gradient, uv, vec2(0.1), vec2(0.2));
                }
                """);
            var quad = postGraph.Build("postBuffer", GlslOutputs.Color(postGraph, postResult));
            var quadShader = ColorShaderAuthoring.Generate(quad);
            Check("three-post-attachment", quad.Resources.Length == 5 &&
                quad.Resources.All(r => r.ThreeSampler is { Storage: ThreeImageStorage.ColorTarget }) &&
                quadShader.Success && ColorShaderAuthoring.Wrap(quad, quadShader)
                    .Contains(ColorShaderAuthoring.ColorAttachmentEntry, StringComparison.Ordinal),
                "Ordinary, explicit and gradient samples share the fragment color attachment.");
            ShaderProgram DisplayFilter(string offset, string extraColor = "")
            {
                var graph = ThreeGlslMath.Graph();
                var compiler = GlslInputs.ThreeQuad(graph, false, 0, new());
                var image = graph.ThreeTargetImage("sceneMap", postTarget.texture, color: true);
                image.ThreeTarget = true;
                compiler.BindResource("sceneMap", image);
                compiler.BindResource("depthMap", graph.Depth2D("depthMap"));
                var result = compiler.CompilePass($$"""
                    uniform sampler2D sceneMap, depthMap;
                    varying vec2 vUv;
                    void main() {
                        float a = texture(depthMap, vUv).x;
                        float b = texture(depthMap, vUv + vec2({{offset}}, 0.)).x;
                        gl_FragColor = texture(sceneMap, vUv) * (a + b) {{extraColor}};
                    }
                    """);
                return graph.Build("displayFilter", GlslOutputs.Color(graph, result, ColorOutputEncoding.DisplaySrgb));
            }
            var filter = DisplayFilter("0.01");
            var restoredFilter = ShaderProgram.ParseJson(filter.CanonicalJson);
            var generatedFilter = ColorShaderAuthoring.Generate(restoredFilter);
            Check("three-display-depth-filter", restoredFilter.FullscreenFragment &&
                restoredFilter.IrSha256 == filter.IrSha256 &&
                ColorShaderAuthoring.Wrap(restoredFilter, generatedFilter).Contains("SV_DispatchThreadID", StringComparison.Ordinal) &&
                ColorShaderAuthoring.Wrap(restoredFilter, generatedFilter, false, legacyDisplayFragment: true)
                    .Contains(ColorShaderAuthoring.FragmentEntry, StringComparison.Ordinal),
                "A depth filter can dispatch without changing the saved fullscreen program or losing the old wrapper.");
            var rasterFilter = DisplayFilter("dFdx(vUv.x)");
            Check("three-display-depth-derivative", ColorShaderAuthoring.Wrap(rasterFilter, ColorShaderAuthoring.Generate(rasterFilter))
                .Contains(ColorShaderAuthoring.FragmentEntry, StringComparison.Ordinal),
                "A depth filter with a screen derivative still rasterizes.");
            var colorFilter = DisplayFilter("0.01", "+ texture(sceneMap, vUv * 0.5) + texture(sceneMap, vUv * 0.25)");
            Check("three-display-color-filter", !ColorShaderAuthoring.DispatchDisplayFilter(colorFilter),
                "Color-dominated composites retain the fullscreen fragment path.");
            foreach (bool generate in new[] { false, true })
            {
                targetTexture.generateMipmaps = generate;
                targetTexture.minFilter = generate ? THREE.LinearFilter : THREE.LinearMipmapLinearFilter;
                try { targetTexture.CheckSampler("target"); throw new Exception("Inconsistent mip sampler accepted"); }
                catch (RenderContractException e) { Check("three-target-invalid-mips-" + generate, e.Code == "THREE_UNSUPPORTED", e.Code); }
            }
            var indexedMaterial = new THREE.ShaderMaterial(new()
            {
                uniforms = new()
                {
                    ["slot"] = new(1f), ["weights"] = new(new float[] { 1, 2, 3 }),
                    ["lights"] = new(new THREE.Vector3[] { new(), new(), new() }),
                    ["poses"] = new(new THREE.Matrix4[] { new(), new(), new() })
                },
                fragmentShader = """
                    uniform float slot, weights[3];
                    uniform vec3 lights[3];
                    uniform mat4 poses[3];
                    void main() {
                        int i = int(slot);
                        gl_FragColor = poses[i] * vec4(lights[uint(slot)], weights[i]);
                    }
                    """
            });
            var indexedGraph = ThreeGlslMath.Graph();
            var indexedCompiler = GlslInputs.ThreeQuad(indexedGraph, true, 0, indexedMaterial.uniforms);
            indexedMaterial.BindValues(indexedGraph, indexedCompiler);
            var indexedPass = indexedGraph.Build("indexedPass", indexedCompiler.CompilePass(indexedMaterial.FragmentSource()));
            var indexedSource = ComputeShaderAuthoring.Wrap(indexedPass, ComputeShaderAuthoring.Generate(indexedPass));
            Check("three-uniform-index", indexedPass.NodeData.ToArray().Count(n => n.Operation == ShaderOperation.UniformIndex) == 6 &&
                indexedSource.Contains("i*16u", StringComparison.Ordinal) && indexedSource.Contains("i*3u", StringComparison.Ordinal) &&
                indexedSource.Contains("uint(clamp(", StringComparison.Ordinal) && indexedSource.Contains("min(_engineN", StringComparison.Ordinal),
                "Read four matrix columns, a light and a weight with bounded signed and unsigned indices.");
            var switchMaterial = new THREE.ShaderMaterial(new()
            {
                uniforms = new() { ["enabled"] = new(true) },
                fragmentShader = "uniform bool enabled; void main(){gl_FragColor=enabled?vec4(1.):vec4(0.);}"
            });
            var switchGraph = new ShaderGraphBuilder();
            var switchCompiler = GlslInputs.ThreeQuad(switchGraph, true, 0, switchMaterial.uniforms);
            switchMaterial.BindValues(switchGraph, switchCompiler);
            var switchPass = switchGraph.Build("switchPass", switchCompiler.CompilePass(switchMaterial.FragmentSource()));
            var switchName = switchPass.Parameters.Single(p => p.Kind == "uniform").Name;
            Vector4 EvaluateSwitch(bool value)
            {
                switchMaterial.uniforms["enabled"].value = value;
                var input = switchMaterial.InitialValues(switchPass)[switchName].Single();
                return ShaderEvaluator.Evaluate(switchPass, new Dictionary<string,Vector4> { [switchName] = new(input, 0, 0, 0) });
            }
            Check("three-compute-bool", ComputeShaderAuthoring.Generate(switchPass).Success &&
                EvaluateSwitch(true) == Vector4.One && EvaluateSwitch(false) == Vector4.Zero,
                "Compute quads retain bool GLSL semantics over the numeric parameter ABI.");
            var unusedMacro = Material("#define F(x) x\nvoid main(){gl_FragColor=vec4(1.0);}", out _);
            Check("glsl-accept-function-macro", Eval(unusedMacro, 0, 0) == Vector4.One, "the original shader still outputs white");
            Rejected("glsl-reject-function-macro-arity", "#define F(x) x\nvoid main(){gl_FragColor=vec4(F(1.0,1.0));}", "SHADER_GLSL_SYNTAX");
            string macroNest = string.Concat(Enumerable.Repeat("F(", 129)) + "1.0" + new string(')', 129);
            Rejected("glsl-reject-function-macro-nesting", "#define F(x) x\nvoid main(){gl_FragColor=vec4(" + macroNest + ");}", "SHADER_GLSL_SYNTAX");
            var configured = Material("""
                #define ENABLED
                #define SUM(x,y) ((x)+(y))
                #define F SUM
                #if defined(ENABLED) && (3 * 2 == 6 || 1 / 0)
                #ifndef REMOVED
                #ifdef ENABLED
                void main(){const float a=F(0.25,0.5);gl_FragColor=vec4(a,0.0,0.0,1.0);}
                #endif
                #endif
                #else
                while (false) {}
                #endif
                #undef ENABLED
                #ifdef ENABLED
                struct Unavailable {};
                #endif
                """, out _);
            Check("glsl-preprocessor-conditional-macro", Eval(configured, 0, 0) == new Vector4(0.75f, 0, 0, 1), "only the active branch and its expanded function macro contribute");
            var effects = Material("""
                varying vec2 vUv;
                float n=0.25;
                bool step(){++n;return true;}
                void main(){
                    const float half=0.5;
                    const float quarter=half*half;
                    bool use=vUv.x>0.0;
                    bool ran=use&&step();
                    float previous=ran?n++:n;
                    float current=--n;
                    gl_FragColor=vec4(previous,current,quarter,1.0);
                }
                """, out _);
            Check("glsl-global-and-expression-increment",
                Eval(effects, 1, 0) == new Vector4(1.25f, 1.25f, 0.25f, 1)
                && Eval(effects, 0, 0) == new Vector4(0.25f, -0.75f, 0.25f, 1),
                "private global effects follow short-circuit and ternary masks, with prefix and postfix values");
            Rejected("glsl-reject-missing-return","float f(float x){if(x>0.0)return x;}void main(){gl_FragColor=vec4(f(1.0));}","SHADER_GLSL_TYPE");
            Rejected("glsl-reject-caller-scope","float f(float x){return hidden;} void main(){float hidden=1.0;gl_FragColor=vec4(f(1.0));}","SHADER_GLSL_SYMBOL");
            foreach(var check in Checks)Console.WriteLine(check.Name+": "+check.Passed+" "+check.Detail);
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
