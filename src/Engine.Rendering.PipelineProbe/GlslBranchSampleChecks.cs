using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU checks for GLSL branches that read textures. An if/else, or a whole-statement ?: assignment, whose arms read a
/// texture is emitted as real runtime control flow, so only the chosen arm runs (as in GLSL). A ?: nested inside a larger
/// expression keeps the eager Select lowering, and the non-finite hint names its samples.</summary>
internal static class GlslBranchSampleChecks
{
    private static ShaderProgram Material(string source, string module, string? bindBool = null)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindCube("environment", graph.TextureCube("environment"));
        if (bindBool is not null) glsl.Bind(bindBool, graph.Uniform<ShaderBool>(bindBool));
        var color = glsl.CompileMaterial(source, module);
        return graph.BuildSurface("branchSample", GlslOutputs.Material(graph, color));
    }

    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("glsl-branch-sample-" + name, passed, detail)); if (!passed) throw new RenderContractException("GLSL_BRANCH_SAMPLE_VERIFY_" + name); }

        const string header = """
            varying vec3 vNormal;
            varying vec3 vViewDirection;
            uniform samplerCube environment;
            """;
        var statement = Material(header + "\n" + """
            void main() {
                vec3 n = normalize(vNormal);
                vec3 refracted = refract(-normalize(vViewDirection), n, 1.33);
                bool total = dot(refracted, refracted) == 0.0;
                vec3 seen = total ? vec3(0.02, 0.04, 0.04) : texture(environment, refracted).rgb;
                gl_FragColor = vec4(seen, 1.0);
            }
            """, "branch-sample.frag.glsl");
        Check("ternary-statement-runtime", statement.UsesGlslRuntimeControl && ShaderGlslBranchSamples.Sites(statement).Length == 0,
            "A whole-statement ?: whose arm reads the cube becomes a real branch; no sample is left in an eager selection.");

        var ifElse = Material(header + "\n" + """
            void main() {
                vec3 refracted = refract(-normalize(vViewDirection), normalize(vNormal), 1.33);
                vec3 seen = vec3(0.02, 0.04, 0.04);
                if (dot(refracted, refracted) > 0.0) { seen = texture(environment, refracted).rgb; }
                gl_FragColor = vec4(seen, 1.0);
            }
            """, "branch-if.frag.glsl");
        Check("if-runtime", ifElse.UsesGlslRuntimeControl && ShaderGlslBranchSamples.Sites(ifElse).Length == 0,
            "An if whose arm reads the cube becomes a real branch.");

        var nested = Material(header + "\n" + """
            void main() {
                vec3 refracted = refract(-normalize(vViewDirection), normalize(vNormal), 1.33);
                bool total = dot(refracted, refracted) == 0.0;
                gl_FragColor = vec4(0.5 * (total ? vec3(0.02, 0.04, 0.04) : texture(environment, refracted).rgb), 1.0);
            }
            """, "branch-nested.frag.glsl");
        string[] sites = ShaderGlslBranchSamples.Sites(nested);
        Check("nested-names-arm-sample", !nested.UsesGlslRuntimeControl && sites.Length == 1 && sites[0].Contains("'environment' at branch-nested.frag.glsl:7", StringComparison.Ordinal),
            "A ?: nested inside an expression keeps the eager selection, and its cube sample is named with the GLSL line: " + string.Join("; ", sites));
        string hint = ShaderGlslBranchSamples.Hint([nested]);
        Check("hint-fix", hint.Contains("refract()", StringComparison.Ordinal) && hint.Contains("both arms", StringComparison.Ordinal),
            "The hint explains that both arms run and how to give the unused arm a valid direction.");

        var arithmetic = Material(header + "\n" + """
            void main() {
                vec3 n = normalize(vNormal);
                vec3 c = n.y > 0.0 ? vec3(1.0, 0.5, 0.2) : vec3(0.2, 0.5, 1.0);
                gl_FragColor = vec4(c, 1.0);
            }
            """, "branch-arithmetic.frag.glsl");
        Check("arithmetic-unchanged", !arithmetic.UsesGlslRuntimeControl,
            "A branch without texture reads keeps the original lowering, so its IR does not change.");

        var early = Material(header + "\n" + """
            uniform bool uUseCube;
            void main() {
                vec3 n = normalize(vNormal);
                if (n.y > 0.0) {
                    vec3 seen = uUseCube ? texture(environment, n).rgb : vec3(0.1);
                    gl_FragColor = vec4(seen, 1.0);
                    return;
                }
                gl_FragColor = vec4(texture(environment, -n).rgb, 1.0);
            }
            """, "branch-return.frag.glsl", bindBool: "uUseCube");
        Check("return-arm", early.UsesGlslRuntimeControl,
            "The sampled return arm uses runtime control.");

        var plain = Material(header + "\n" + """
            void main() { gl_FragColor = vec4(texture(environment, normalize(vNormal)).rgb, 1.0); }
            """, "plain-sample.frag.glsl");
        Check("no-hint-without-branch", ShaderGlslBranchSamples.Hint([plain]).Length == 0,
            "A sample outside any selection adds no hint, so other non-finite messages stay unchanged.");

        var fallback = Material("""
            varying vec3 vNormal;
            uniform samplerCube environment;
            void main() {
                vec3 seen = vec3(0.1);
                if (vNormal.y > 0.0) {
                    vec3 direction = normalize(vNormal + vec3(0.0, 1.0, 0.0));
                    seen = texture(environment, direction).rgb;
                }
                gl_FragColor = vec4(seen, 1.0);
            }
            """, "branch-footprint-fallback.glsl");
        var inspection = ShaderAuthoringInspection.InspectGlslControl(fallback);
        Check("dependent-derivative-eager", inspection is { Branches: 0, EagerSites: [{ Reason: var reason }] }
            && reason.Contains("only available inside", StringComparison.Ordinal),
            "An arm-local direction retains eager sampling and reports the reason.");

        ShaderProgram LitBranch(bool legacy)
        {
            var graph = new ShaderGraphBuilder();
            var glsl = GlslInputs.Material(graph, graph.Constant(0f));
            glsl.KeepLegacyControlForTest = legacy;
            glsl.BindResource("noise", graph.StorageBuffer("noise", TextureMipFilter.Linear));
            var material = glsl.CompileLitMaterial("""
                uniform sampler2D noise;
                varying vec2 vUv;
                void main() {
                    if (vUv.x > 1.5) materialBaseColor = texture(noise, vUv * 3.0).rgb;
                    else materialBaseColor = texture(noise, vUv * 7.0).rgb;
                }
                """, "lit-branch-footprint.glsl");
            return graph.BuildSurface("litBranch", material);
        }
        var lit = LitBranch(false);
        Check("lit-derivative-compatibility", lit.CanonicalJson == LitBranch(true).CanonicalJson &&
            ShaderAuthoringInspection.InspectGlslControl(lit) is { LegacyDerivativeSites.Length: 1, EagerSites.Length: 0 },
            "A previously optimized lit branch retains its derivative placement and canonical IR.");

        const string helperSource = """
            uniform sampler2D image;
            varying vec2 vUv;
            void readPair(sampler2D tex, vec2 p, out vec4 color) {
                MUTATE
                vec2 dx = dFdx(p);
                vec2 dy = dFdy(p);
                color = 0.5 * (textureGrad(tex, p, dx, dy) + textureGrad(tex, p + 0.25, dx, dy));
            }
            void readLayer(sampler2D tex, vec2 p, out vec4 color) {
                if (p.y > 0.25) readPair(tex, p * 2.0, color);
                else color = vec4(0.0);
            }
            void main() {
                vec4 a = vec4(0.0), b = vec4(0.0);
                if (vUv.x > 0.25) {
                    readLayer(image, vUv, a);
                    readLayer(image, vUv * 3.0, b);
                }
                gl_FragColor = a + b;
            }
            """;
        ShaderProgram HelperBranch(string mutation)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.ThreeGpu);
            var glsl = GlslInputs.Material(graph, graph.Constant(0f));
            glsl.ThreeControlFlow = true;
            glsl.BindResource("image", graph.Texture2D("image"));
            var rgba = glsl.CompileMaterial(helperSource.Replace("MUTATE", mutation, StringComparison.Ordinal), "helper-branch.glsl");
            return graph.BuildSurface("helperBranch", GlslOutputs.Material(graph, rgba), deviceMaterialAbi: true);
        }
        var helperBranch = HelperBranch("");
        var derivatives = helperBranch.Nodes.Where(n => n.Operation is nameof(ShaderOperation.GlslDerivativeX) or nameof(ShaderOperation.GlslDerivativeY)).ToArray();
        var samples = helperBranch.Nodes.Where(n => n.Operation == nameof(ShaderOperation.SampleImageImplicit)).ToArray();
        int branchStart = helperBranch.Nodes.First(n => n.Name == "if").Id;
        var helperControl = ShaderAuthoringInspection.InspectGlslControl(helperBranch);
        Check("helper-footprints", helperControl is { Branches: 3, EagerSites.Length: 0 } &&
            derivatives.Length == 4 && derivatives.All(n => n.Id < branchStart) &&
            samples.Length == 4 && samples.All(n => n.Id > branchStart) &&
            samples.Select(n => (n.Arguments[1], n.Arguments[2])).Distinct().Count() >= 2,
            "Two nested invocations compute separate quad footprints before the branch and read textures inside it.");
        Check("helper-write-fallback", ShaderAuthoringInspection.InspectGlslControl(HelperBranch("p *= 2.0;")) is
            { Branches: 0, EagerSites.Length: > 0 },
            "A helper that writes to its coordinate still falls back to eager evaluation.");

        ShaderProgram ImplicitHelper(string preparation, string coordinate, string result)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.ThreeGpu);
            var glsl = GlslInputs.Material(graph, graph.Constant(0f));
            glsl.ThreeControlFlow = true;
            glsl.BindResource("image", graph.Texture2D("image"));
            var rgba = glsl.CompileMaterial($$"""
                uniform sampler2D image;
                varying vec2 vUv;
                vec4 readImage(vec2 p) { {{preparation}} return texture(image, {{coordinate}}); }
                vec4 readLayer(vec2 p) { return readImage(p * 2.0); }
                void main() {
                    vec4 color = vec4(0.0);
                    if (vUv.x > 0.25) color = {{result}};
                    gl_FragColor = color;
                }
                """, "implicit-helper-branch.glsl");
            return graph.BuildSurface("implicitHelper", GlslOutputs.Material(graph, rgba), deviceMaterialAbi: true);
        }
        var implicitHelper = ImplicitHelper("", "p", "readLayer(vUv)");
        int implicitBranch = implicitHelper.Nodes.First(n => n.Name == "if").Id;
        var implicitSample = implicitHelper.Nodes.Single(n => n.Operation == nameof(ShaderOperation.SampleImageImplicit));
        Check("implicit-helper-footprint", ShaderAuthoringInspection.InspectGlslControl(implicitHelper) is { Branches: 1, Eager: 0 } &&
            implicitSample.Id > implicitBranch && implicitSample.Arguments is [_, var dx, var dy] &&
            dx < implicitBranch && dy < implicitBranch &&
            implicitHelper.Nodes[dx].Operation == nameof(ShaderOperation.GlslDerivativeX) &&
            implicitHelper.Nodes[dy].Operation == nameof(ShaderOperation.GlslDerivativeY),
            "A nested image helper takes derivatives before the branch and reads the texture inside it.");
        Check("implicit-helper-fallback",
            ShaderAuthoringInspection.InspectGlslControl(ImplicitHelper("p *= 2.0;", "p", "readLayer(vUv)")) is { Branches: 0, Eager: > 0 } &&
            ShaderAuthoringInspection.InspectGlslControl(ImplicitHelper("vec2 q = p * p;", "q", "readLayer(vUv)")) is { Branches: 0, Eager: > 0 },
            "Modified parameters and helper-local coordinates keep eager evaluation.");
        Check("implicit-helper-multiple-reads",
            ShaderAuthoringInspection.InspectGlslControl(ImplicitHelper("", "p", "readLayer(vUv) + readLayer(vUv * 3.0)"))
                is { Branches: 0, Eager: > 0 },
            "A region with multiple implicit footprints keeps the original filtering.");
        ShaderProgram ParameterHelper(string body)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.ThreeGpu);
            var glsl = GlslInputs.Material(graph, graph.Constant(0f));
            glsl.ThreeControlFlow = true;
            glsl.BindResource("image", graph.Texture2D("image"));
            var rgba = glsl.CompileMaterial($$"""
                uniform sampler2D image;
                varying vec2 vUv;
                float average(sampler2D map, vec2 p, float step) {
                    {{body}}
                    return 0.5 * (texture2D(map, p).r + texture2D(map, p + vec2(step, 0.0)).r);
                }
                void main() {
                    float light = 1.0;
                    if (vUv.y > 0.5) light *= average(image, vUv * 2.0, 0.01);
                    gl_FragColor = vec4(vec3(light), 1.0);
                }
                """, "parameter-helper-branch.glsl");
            return graph.BuildSurface("parameterHelper", GlslOutputs.Material(graph, rgba), deviceMaterialAbi: true);
        }
        foreach (var (id, body) in new[] { ("helper-sampler-parameter", ""), ("helper-sampler-parameter-return", "if (p.x > 1.5) return 1.0;") })
        {
            var parameterHelper = ParameterHelper(body);
            int parameterBranch = parameterHelper.Nodes.First(n => n.Name == "if").Id;
            var parameterSamples = parameterHelper.Nodes.Where(n => n.Operation == nameof(ShaderOperation.SampleImageImplicit)).ToArray();
            Check(id, ShaderAuthoringInspection.InspectGlslControl(parameterHelper) is { Eager: 0, Branches: > 0 } &&
                parameterSamples.Length == 2 && parameterSamples.All(n => n.Id > parameterBranch),
                "A helper's sampler2D parameter is read inside the branch with implicit LOD, as in WebGL, instead of evaluating both arms.");
        }
        foreach (bool cutout in new[] { false, true })
        foreach (bool unitAlpha in new[] { true, false })
        {
            var shader = new Engine.Three.THREE.ThreeMaterialRecipe("rgbaTest",
                new Engine.Three.THREE.ShaderMaterial(new()
                {
                    vertexShader = "varying vec2 p; void main(){ p=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0); }",
                    fragmentShader = "varying vec2 p; void main(){ " + (cutout ? "if (p.y < 0.4) discard;" : "") +
                        "gl_FragColor=vec4(p,0.0," + (unitAlpha ? "1.0" : "3.5") + "); }"
                })).Cook();
            var fragment = ShaderJson.Read(shader.Fragment.CanonicalJson);
            var output = ShaderCompiler.GenerateMaterialFragment(fragment, shader.Vertex, MaterialShaderAuthoring.AbiFor(fragment, shader.Vertex));
            Check((cutout ? "rgba-cutout" : "rgba-opaque") + (unitAlpha ? "-unit" : ""),
                output.Success && MaterialShaderAuthoring.WritesThreeRgba(fragment) == !unitAlpha &&
                output.GeneratedSource.Contains(".threeAlpha=_engineN", StringComparison.Ordinal) == (cutout && !unitAlpha) &&
                fragment.IrSha256 == shader.Fragment.IrSha256,
                "An HDR fourth channel survives opaque output independently of discard coverage.");
        }

        ShaderProgram ThreeRead(string expression, bool target)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.ThreeGpu);
            var compiler = GlslInputs.Material(graph, graph.Constant(0f));
            compiler.ThreeControlFlow = true;
            var input = target ? graph.Texture2D("inputMap", ShaderSemantic.None)
                : graph.ThreeUploadedImage("inputMap", new Engine.Three.THREE.DataTexture(new byte[64], 4, 4)
                {
                    generateMipmaps = true, minFilter = Engine.Three.THREE.LinearMipmapLinearFilter
                });
            input.ThreeTarget = target;
            compiler.BindResource("inputMap", input);
            var result = compiler.CompileMaterial($$"""
                uniform sampler2D inputMap;
                varying vec2 vUv;
                void main() {
                    vec4 c = vec4(0.0);
                    if (vUv.x > 0.25) c = {{expression}};
                    gl_FragColor = c;
                }
                """, "material-read.glsl");
            return graph.BuildSurface("threeRead", GlslOutputs.Material(graph, result), deviceMaterialAbi: true);
        }
        var biased = ThreeRead("texture(inputMap, vUv, -1.0)", false);
        int start = biased.Nodes.First(n => n.Name == "if").Id;
        var read = biased.Nodes.Single(n => n.Operation == nameof(ShaderOperation.SampleImageImplicit));
        Check("bias-footprint", read.Id > start && read.Arguments.Length == 3 &&
            read.Arguments.Skip(1).All(i => biased.Nodes[i].Operation == nameof(ShaderOperation.Scale) &&
                biased.Nodes[i].Arguments[0] < start),
            "Bias scales the two UV derivatives prepared before the branch.");
        var fetched = ThreeRead("texelFetch(inputMap, ivec2(1, 2), 0)", true);
        Check("raster-texel", ShaderJson.Read(fetched.CanonicalJson).IrSha256 == fetched.IrSha256 && fetched.Nodes.Any(n => n.Operation == nameof(ShaderOperation.BufferExtent)) &&
            fetched.Nodes.Any(n => n.Operation == nameof(ShaderOperation.SampleBufferTexel)),
            "A raw raster depth read uses the target extent and an unfiltered texel.");
        foreach (var (expression, target, code) in new[] {
            ("texelFetch(inputMap, ivec2(0), 1)", true, "SHADER_GLSL_SAMPLE_LOD0"),
            ("texture(inputMap, vUv, vec2(1.0))", false, "SHADER_GLSL_TYPE") })
        {
            string? diagnostic = null;
            try { ThreeRead(expression, target); }
            catch (ShaderBuildException e) { diagnostic = e.Diagnostic.Code; }
            Check("reject-" + code, diagnostic == code, expression);
        }
        return checks.ToArray();
    }
}
