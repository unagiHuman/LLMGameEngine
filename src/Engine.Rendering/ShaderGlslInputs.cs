using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit, neutral GLSL input bundles. Values and resources must belong to the supplied graph.</summary>
public static class GlslInputs
{
    /// <summary>Bind local mesh attributes on demand and the caller's material clock.</summary>
    public static ShaderGlslCompiler Vertex(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> time)
        => VertexCore(graph, time, bindClock: true);

    internal static ShaderGlslCompiler ThreeVertex(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> time,
        Three.THREE.Uniforms uniforms, bool pointQuad) => VertexCore(graph, time, bindClock: !uniforms.ContainsKey("time"), pointQuad);

    private static ShaderGlslCompiler VertexCore(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> time, bool bindClock, bool pointQuad = false)
    {
        ArgumentNullException.ThrowIfNull(graph);graph.DeferVertexClock(time);var compiler=new ShaderGlslCompiler(graph);
        compiler.BindDeferred("position",()=>graph.ReuseInput<ShaderFloat3>("position",ShaderSemantic.None));
        compiler.BindDeferred("normal",()=>graph.ReuseInput<ShaderFloat3>("normal",ShaderSemantic.None));
        compiler.BindDeferred("uv", () => pointQuad ? graph.VertexAttribute<ShaderFloat2>("enginePointUv") : graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
        if (bindClock) compiler.Bind("time", time);
        return compiler;
    }
    /// <summary>Bind the skeleton's runtime clock, output size and SceneColor on demand.
    /// Unused inputs are not declared in the resulting program.</summary>
    public static ShaderGlslCompiler Post(ShaderGraphBuilder graph) => PostCore(graph, false, false);

    /// <summary>Extend Post with sceneWorldNormal, sceneMotion and previousSceneColor on demand.
    /// With displayColor, iChannel0 samples encoded sRGB for an authored DisplaySrgb pass.</summary>
    public static ShaderGlslCompiler ScreenPost(ShaderGraphBuilder graph, bool displayColor = false)
        => PostCore(graph, true, displayColor);

    internal static ShaderGlslCompiler ThreeQuad(ShaderGraphBuilder graph, bool numerical, float depth, Three.THREE.Uniforms uniforms)
        => ThreeQuad(graph, numerical, depth, uniforms, null);

    internal static ShaderGlslCompiler ThreeQuad(ShaderGraphBuilder graph, bool numerical, float depth, Three.THREE.Uniforms uniforms, string? varying)
    {
        var compiler = numerical ? PassCore(graph, null, uniforms) : PostCore(graph, false, false, uniforms);
        // A screen-plane vertex shader may name its uv varying freely (varying vec2 U; U = uv;).
        if (varying is not null and not ("vUv" or "uv") && !uniforms.ContainsKey(varying))
        {
            compiler.BindDeferred(varying, graph.ThreeFullscreenUv);
            compiler.ThreeFullscreenVarying = varying;
        }
        compiler.ThreeComputeUniforms = numerical;
        graph.FullscreenFragment = true;
        BindThreeFullscreenFragCoord(graph, compiler, depth);
        return compiler;
    }

    internal static void BindThreeFullscreenFragCoord(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, float depth)
    {
        compiler.EnableThreeChunks = true;
        compiler.BindDeferred("gl_FrontFacing", () => graph.Constant(true));
        compiler.BindDeferred("gl_FragCoord", () =>
        {
            var coordinate = graph.ReuseInput<ShaderFloat4>(ShaderProgram.GlslPassFragCoordinate, ShaderSemantic.None);
            return depth == 0 ? coordinate : graph.Vector4(graph.Component(coordinate, 0), graph.Component(coordinate, 1),
                graph.Constant(depth), graph.Constant(1f));
        });
    }

    private static ShaderGlslCompiler PostCore(ShaderGraphBuilder graph, bool screenPost, bool displayColor, Three.THREE.Uniforms? uniforms = null)
    {
        ArgumentNullException.ThrowIfNull(graph);var compiler=new ShaderGlslCompiler(graph);
        ShaderExpr<ShaderFloat2>? uv=null,extent=null,coord=null,resolution=null;
        ShaderExpr<ShaderFloat3>? resolution3=null;ShaderExpr<ShaderFloat>? time=null;ShaderSampled2D? scene=null;
        ShaderExpr<ShaderFloat2> Uv()=>uv??=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        ShaderExpr<ShaderFloat2> Extent()=>extent??=graph.Uniform<ShaderFloat2>("glslResolution");
        ShaderExpr<ShaderFloat> Time()=>time??=graph.Uniform<ShaderFloat>("glslTime");
        ShaderExpr<ShaderFloat2> Coord()=>coord??=graph.Vector2(graph.Multiply(graph.Component(Uv(),0),graph.Component(Extent(),0)),graph.Multiply(graph.Subtract(graph.Constant(1f),graph.Component(Uv(),1)),graph.Component(Extent(),1)));
        ShaderExpr<ShaderFloat3> Resolution3()=>resolution3??=graph.Vector3(graph.Component(Extent(),0),graph.Component(Extent(),1),graph.Constant(1f));
        ShaderExpr<ShaderFloat2> Resolution()=>resolution??=Extent();
        Func<ShaderExpr<ShaderFloat2>> varying = uniforms is null ? Uv : graph.ThreeFullscreenUv;
        compiler.BindDeferred("uv", varying);
        if (uniforms?.ContainsKey("vUv") != true) compiler.BindDeferred("vUv", varying);
        if (uniforms?.ContainsKey("fragCoord") != true) compiler.BindDeferred("fragCoord", Coord);
        if (uniforms?.ContainsKey("resolution") != true) compiler.BindDeferred("resolution", Resolution);
        if (uniforms?.ContainsKey("iResolution") != true) compiler.BindDeferred("iResolution", Resolution3);
        if (uniforms?.ContainsKey("time") != true) compiler.BindDeferred("time", Time);
        if (uniforms?.ContainsKey("iTime") != true) compiler.BindDeferred("iTime", Time);
        if (uniforms?.ContainsKey("iChannel0") != true)
            compiler.BindResourceDeferred("iChannel0",()=>scene??=graph.ColorBuffer("glslSceneColor",
                displayColor ? ShaderSemantic.SrgbColor : ShaderSemantic.LinearColor));
        BindPostView(graph, compiler, uniforms);
        if (screenPost)
        {
            ShaderSampled2D? normal = null, motion = null, history = null;
            compiler.BindResourceDeferred("sceneWorldNormal", () => normal ??= graph.Normal2D("sceneWorldNormal"));
            compiler.BindResourceDeferred("sceneMotion", () => motion ??= graph.Motion2D("sceneMotion"));
            compiler.BindResourceDeferred("previousSceneColor", () => history ??= graph.ColorBuffer("previousSceneColor"));
            compiler.BindCameraMatrix("cameraViewProjection", false);
            compiler.BindCameraMatrix("cameraInverseViewProjection", true);
        }
        return compiler;
    }
    /// <summary>Bind fullscreen texel centers, dispatch dimensions and the live glslTime uniform on demand.</summary>
    public static ShaderGlslCompiler Pass(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat>? time = null)
        => PassCore(graph, time);

    private static ShaderGlslCompiler PassCore(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat>? time, Three.THREE.Uniforms? uniforms = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var compiler = new ShaderGlslCompiler(graph);
        bool three = uniforms is not null;
        if (uniforms?.ContainsKey("vUv") != true)
            compiler.BindDeferred<ShaderFloat2>("vUv", three ? graph.ThreeFullscreenUv : () => graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
        if (three) compiler.BindDeferred("uv", graph.ThreeFullscreenUv);
        if (!three) compiler.BindDeferred("gl_FragCoord", () => graph.ReuseInput<ShaderFloat4>(ShaderProgram.GlslPassRowCoordinate, ShaderSemantic.None));
        if (uniforms?.ContainsKey("glslResolution") != true)
            compiler.BindDeferred("glslResolution", () => graph.ReuseInput<ShaderFloat2>("glslResolution", ShaderSemantic.None));
        if (uniforms?.ContainsKey("glslTime") != true)
        {
            if (time is {} clock) compiler.Bind("glslTime", clock);
            else compiler.BindDeferred("glslTime", () => graph.Uniform<ShaderFloat>("glslTime"));
        }
        return compiler;
    }

    /// <summary>Fullscreen Compute inputs for a screen target after the main Forward raster.
    /// Bind sceneDepth to the main device-depth image and use normalized, upper-left UVs.</summary>
    public static ShaderGlslCompiler ScreenPass(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat>? time = null)
    {
        var compiler = Pass(graph, time);
        compiler.BindResourceDeferred("sceneDepth", () => graph.Depth2D("sceneDepth"));
        compiler.BindDeferred("sceneCameraPosition", () => RenderViewShader.Eye(graph));
        compiler.BindCameraMatrix("cameraInverseViewProjection", true, markPostView: false);
        return compiler;
    }

    /// <summary>Bind surface UV, world normal and caller-supplied time. A data or linear-color texture can be bound explicitly.
    /// vViewDirection and vMaterialViewDirection, ViewNormal, ViewDepth and DeviceDepth follow the active color camera
    /// in color passes and the light projection in cutout shadows. The orthographic shadow depth starts at its near plane.</summary>
    public static ShaderGlslCompiler Material(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> time,ShaderSampled2D? colorMap=null)
        => MaterialCore(graph, time, colorMap, false);

    /// <summary>Bind the triangle's geometric world normal as vNormal in a Forward GLSL material.</summary>
    public static ShaderGlslCompiler FlatMaterial(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> time, ShaderSampled2D? colorMap = null)
        => MaterialCore(graph, time, colorMap, true);

    /// <summary>The four values of the view being drawn: RenderView2D.MaterialValues in an additional view (for example a
    /// planar reflection), zero in the main view and in shadow maps. GLSL materials read them as uniform vec4 uRenderView;
    /// bind another name with Bind(name, RenderViewValues(graph)). Three.js: set a uniform before rendering each view.
    /// Windows Forward colour passes only.</summary>
    public static ShaderExpr<ShaderFloat4> RenderViewValues(ShaderGraphBuilder graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ReuseInput<ShaderFloat4>(MaterialShaderAuthoring.RenderViewInput, ShaderSemantic.None);
    }

    private static ShaderGlslCompiler MaterialCore(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> time,
        ShaderSampled2D? colorMap, bool flat)
    {
        ArgumentNullException.ThrowIfNull(graph);var compiler=new ShaderGlslCompiler(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);compiler.Bind("vUv",uv);compiler.Bind("uv",uv);
        var normal = graph.ReuseInput<ShaderFloat3>(flat ? MaterialShaderAuthoring.FlatNormalInput : "worldNormal", ShaderSemantic.WorldNormal);
        compiler.Bind("vNormal", normal);
        if (flat) compiler.LitNormal = normal;
        compiler.BindDeferred("gl_FrontFacing", () => graph.ReuseInput<ShaderBool>(MaterialShaderAuthoring.FrontFacingInput, ShaderSemantic.None));
        compiler.BindDeferred("vWorldPosition",()=>graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition));
        compiler.BindDeferred("vViewDirection",()=>graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection));
        compiler.BindDeferred("uRenderView",()=>RenderViewValues(graph));
        compiler.BindDeferred("vMaterialViewDepth", () => graph.ReuseInput<ShaderFloat>(MaterialShaderAuthoring.ViewDepthInput, ShaderSemantic.None));
        compiler.BindDeferred("vMaterialViewNormal", () => graph.ReuseInput<ShaderFloat3>(
            flat ? MaterialShaderAuthoring.FlatViewNormalInput : MaterialShaderAuthoring.ViewNormalInput, ShaderSemantic.None));
        compiler.BindDeferred("vMaterialViewDirection", () => graph.ReuseInput<ShaderFloat3>(MaterialShaderAuthoring.ViewDirectionInput, ShaderSemantic.None));
        compiler.BindDeferred("vMaterialDeviceDepth", () => graph.ReuseInput<ShaderFloat>(MaterialShaderAuthoring.DeviceDepthInput, ShaderSemantic.None));
        compiler.BindResourceDeferred(MaterialSceneSampling.Color,graph.MaterialOpaqueColor,scene:true);
        compiler.BindResourceDeferred(MaterialSceneSampling.Depth,graph.MaterialOpaqueViewDepth,scene:true);
        compiler.BindDeferred("vScreenUv",graph.MaterialScreenUv,scene:true);
        compiler.BindDeferred("vViewDepth",graph.MaterialFragmentViewDepth,scene:true);
        compiler.Bind("time",time);compiler.Bind("iTime",time);if(colorMap is not null)compiler.BindResource("colorMap",colorMap);return compiler;
    }
    /// <summary>Bind the standard material inputs and optionally expose interpolated vertex RGBA as vColor.</summary>
    public static ShaderGlslCompiler Material(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> time, bool vertexColors, ShaderSampled2D? colorMap = null)
    {
        var compiler = Material(graph, time, colorMap);
        if (vertexColors)
        {
            compiler.UseLitVertexColors = true;
            compiler.BindDeferred("vColor", () => graph.ReuseInput<ShaderFloat4>(MaterialAttributeInputs.FragmentColor, ShaderSemantic.None));
        }
        return compiler;
    }
    /// <summary>Bind a caller-supplied clock and output extent. UV is the current output pixel center;
    /// fragCoord uses a lower-left origin, while the existing output UV uses upper-left row order.</summary>
    public static ShaderGlslCompiler Post(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> time,
        ShaderExpr<ShaderFloat2> resolution,ShaderSampled2D? sceneColor=null)
    {
        ArgumentNullException.ThrowIfNull(graph);var compiler=new ShaderGlslCompiler(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var x=graph.Component(uv,0);var y=graph.Component(uv,1);var width=graph.Component(resolution,0);var height=graph.Component(resolution,1);
        var fragCoord=graph.Vector2(graph.Multiply(x,width),graph.Multiply(graph.Subtract(graph.Constant(1f),y),height));
        compiler.Bind("fragCoord",fragCoord);compiler.Bind("vUv",uv);compiler.Bind("uv",uv);compiler.Bind("resolution",resolution);
        compiler.Bind("iResolution",graph.Vector3(width,height,graph.Constant(1f)));
        compiler.Bind("time",time);compiler.Bind("iTime",time);
        if(sceneColor is not null)compiler.BindResource("iChannel0",sceneColor);
        BindPostView(graph, compiler);
        return compiler;
    }

    private static void BindPostView(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, Three.THREE.Uniforms? uniforms = null)
    {
        ShaderSampled2D? depth = null;
        if (uniforms?.ContainsKey("sceneDepth") != true)
            compiler.BindPostViewDepth(() => depth ??= graph.Depth2D(ShaderGlslPostView.DepthResource));
        if (uniforms?.ContainsKey("vViewDepth") != true)
            compiler.BindPostView("vViewDepth", () => graph.ReuseInput<ShaderFloat>(RenderViewInputs.ViewDepthInput, ShaderSemantic.None));
        if (uniforms?.ContainsKey("vWorldPosition") != true)
            compiler.BindPostView("vWorldPosition", () => graph.ReuseInput<ShaderFloat3>(RenderViewInputs.WorldPositionInput, ShaderSemantic.WorldPosition));
        if (uniforms?.ContainsKey("vSurfaceValid") != true)
            compiler.BindPostView("vSurfaceValid", () => graph.ReuseInput<ShaderBool>(RenderViewInputs.SurfaceValidInput, ShaderSemantic.None));
        compiler.BindPostView("cameraPosition", () => RenderViewShader.Eye(graph));
    }
}

/// <summary>Connect a numerical GLSL RGBA result to opaque and translucent Material and linear Color outputs.</summary>
public static class GlslOutputs
{
    /// <summary>Base RGB is zero and Emission is the result RGB. Existing opaque Surface validation rejects alpha other than one.</summary>
    public static ShaderMaterialSurface Material(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var zero=graph.Constant(0f);var alpha=graph.Component(rgba,3);
        var baseColor=graph.Add(graph.Vector4(zero,zero,zero,alpha),graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor));
        var emission=graph.Add(graph.Rgb(rgba),graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
        var normal=graph.ReuseInput<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var coverage = graph.GlslCoverage(rgba);
        bool glslOpaque = graph.IsGlslMaterialOutput(rgba);
        if (glslOpaque && coverage is { } mask)
        {
            var source = graph.Node(alpha.NodeId).Source;
            coverage = graph.NumericChecks == ShaderNumericChecks.ThreeGpu
                ? mask : graph.Select(graph.GlslFinite(alpha.NodeId, source), mask, graph.Constant(-1f, source), source);
        }
        return new(baseColor,zero,graph.Constant(1f),emission,normal)
        {
            GlslCoverage = coverage, GlslFragmentDepth = graph.GlslFragmentDepth(rgba), GlslOpaque = glslOpaque,
            GlslRasterOutputs = graph.GlslRasterOutputs(rgba)
        };
    }
    public static ShaderMaterialSurface Material(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba,ColorOutputEncoding encoding)
    {if(encoding==ColorOutputEncoding.DisplaySrgb)throw new RenderContractException("COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED");if(encoding!=ColorOutputEncoding.SceneLinear)throw new RenderContractException("COLOR_OUTPUT_ENCODING_UNSUPPORTED");return Material(graph,rgba);}
    /// <summary>Build a Forward premultiplied surface from straight GLSL RGBA. The renderer multiplies RGB by alpha,
    /// preserves author order and leaves opaque depth unchanged. Use ForwardMaterialBlend.Premultiplied.</summary>
    public static ShaderMaterialSurface TranslucentMaterial(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var source=graph.RequireGlslTranslucentOutput(rgba);
        return Material(graph,rgba) with{GlslTranslucentSource=source};
    }
    /// <summary>Declare numerical GLSL output as linear color at the explicit Color-pass boundary.</summary>
    public static ShaderExpr<ShaderFloat4> Color(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba)
    =>Color(graph,rgba,ColorOutputEncoding.SceneLinear);
    public static ShaderExpr<ShaderFloat4> Color(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba,ColorOutputEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (graph.GlslCoverage(rgba) is not null)
            throw new RenderContractException("MATERIAL_GLSL_DISCARD_OPAQUE_REQUIRED", "Connect a GLSL fragment with discard using GlslOutputs.Material.");
        if (graph.GlslFragmentDepth(rgba) is not null)
            throw new RenderContractException("SHADER_GLSL_FRAG_DEPTH_ENTRY", "Connect a GLSL fragment with depth using GlslOutputs.Material.");
        var output=graph.Add(rgba,graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor));graph.CheckGlslColorOutput(rgba,output,encoding);graph.NoteGlslColorOutput(rgba,output);graph.DeclareColorOutput(output,encoding);return output;
    }
}
