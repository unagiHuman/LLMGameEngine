using System.Globalization;
using System.Numerics;
using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

/// <summary>Inclusive nodes produced by calls of a GLSL function, including its callees.</summary>
public sealed record ShaderGlslFunctionCost(string Name, int Line, int Calls, int Nodes);
/// <summary>Nodes produced while lowering a GLSL loop, including its body and called functions.</summary>
public sealed record ShaderGlslLoopCost(int Line, int Iterations, bool Folded, string Reason, int Nodes);
/// <summary>Transient lowering costs for the most recent compile attempt.</summary>
public sealed record ShaderGlslCost(int Nodes, ShaderGlslFunctionCost[] Functions, ShaderGlslLoopCost[] Loops);

/// <summary>Local-space position and normal produced by a GLSL vertex entry.</summary>
public sealed record GlslVertexOutputs(ShaderExpr<ShaderFloat3> Transformed,ShaderExpr<ShaderFloat3> ObjectNormal)
{
    internal ShaderSourceSpan? Source { get; init; }
    internal float? DisplacementBound { get; init; }
    internal (ShaderGlslVarying Declaration, ShaderValue? Value)[] Varyings { get; init; } = [];
}

/// <summary>Compile explicitly bound GLSL source to ordinary owned ShaderGraphBuilder expressions.
/// A failed compilation mutates the candidate graph; discard it and retain the previous program.</summary>
public sealed partial class ShaderGlslCompiler
{
    private readonly ShaderGraphBuilder graph;
    private readonly Dictionary<string,Bound> bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string,Bound> sceneBindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string,Bound> postViewBindings = new(StringComparer.Ordinal);
    private readonly List<ShaderDiagnostic> diagnostics = [];
    private sealed record Bound(string Type, Func<ShaderValue>? Value, Func<ShaderSampled2D>? Resource = null, bool Scene = false, bool PostViewDepth = false, Func<ShaderSampledCube>? Cube = null, Bound[]? Elements = null, ShaderGlslVolumeLayout? Volume = null, ShaderShadowMap2D? Shadow = null);
    /// <summary>Diagnostics for choices such as control flow and texture LOD.</summary>
    public ShaderDiagnostic[] Diagnostics => diagnostics.ToArray();
    /// <summary>Cost of the most recent compile attempt, including partial work on failure.</summary>
    public ShaderGlslCost LastCost { get; private set; } = new(0, [], []);
    internal bool ForceUnrollForTest { get; set; }
    internal bool KeepLegacyControlForTest { get; set; }
    public int RuntimeLoopIterationLimit { get; set; } = ShaderGlslControl.DefaultIterations;

    /// <summary>Prefer GPU control flow for plain if/else in Windows Vulkan material fragments, post shaders and authored passes.</summary>
    /// <remarks>Branches that cannot preserve derivatives or cutout coverage stay eager and report a warning.</remarks>
    public bool PreferRuntimeBranches { get; set; }
    internal bool ThreeControlFlow { get; set; }
    /// <summary>A screen-plane vertex shader's uv varying, read like vUv at the pass entry.</summary>
    internal string? ThreeFullscreenVarying { get; set; }
    internal bool ThreeComputeUniforms { get; set; }
    internal bool ThreeCutoutColor { get; set; }
    internal bool UseLitVertexColors { get; set; }
    internal ShaderExpr<ShaderFloat3>? LitNormal { get; set; }
    public ShaderGlslCompiler(ShaderGraphBuilder graph) => this.graph=graph??throw new ArgumentNullException(nameof(graph));
    public void Bind<T>(string name, ShaderExpr<T> value) where T:struct
    {
        if(!ShaderTypes.Identifier(name))throw ShaderErrors.Fail("SHADER_IDENTIFIER","GLSL binding requires an identifier.",actual:name);
        if(!ReferenceEquals(value.Builder,graph))throw ShaderErrors.Fail("SHADER_GRAPH_OWNER","Binding belongs to another graph.");
        string type=ShaderTypes.Type<T>() switch {ShaderValueType.Float=>"float",ShaderValueType.Float2=>"vec2",ShaderValueType.Float3=>"vec3",ShaderValueType.Float4=>"vec4",ShaderValueType.Bool=>"bool",_=>throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED","Unsupported binding type.")};
        if(!bindings.TryAdd(name,new(type,()=>ShaderValue.From(value))))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","Duplicate GLSL binding.",actual:name);
    }
    public void BindResource(string name,ShaderSampled2D value)
    {
        if(!ShaderTypes.Identifier(name))throw ShaderErrors.Fail("SHADER_IDENTIFIER","GLSL binding requires an identifier.",actual:name);
        if(value is null||!ReferenceEquals(value.Owner,graph))throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER","Resource belongs to another graph.");
        if(!bindings.TryAdd(name,new(value.CompareLessOrEqual ? "sampler2DShadow" : "sampler2D",null,()=>value)))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","Duplicate GLSL binding.",actual:name);
    }
    /// <summary>Expose a ColorPipelineBuilder.RasterOutput as a named sampler2D in CompilePost.</summary>
    public void BindRasterOutput(string name)
    {
        if (!ShaderRasterOutputs.TargetName(name))
            throw ShaderErrors.Fail("COLOR_RASTER_MRT_NAME", "Use a GLSL identifier of at most 48 characters.", actual: name);
        ShaderSampled2D? image = null;
        BindResourceDeferred(name, () => image ??= graph.Texture2D(ShaderRasterOutputs.SamplerPrefix + name, ShaderSemantic.None));
    }
    /// <summary>Connect a directional map or cascade set to a sampler2DShadow read with shadowVisibility.</summary>
    /// <remarks>Material samplers require explicit MaterialProgramBinding.Shadows in a custom Forward host.
    /// To read the skeleton's scene sun explicitly, use ForwardDirectionalShadow in PostModule.</remarks>
    public void BindShadow(string name, ShaderShadowMap2D shadow)
    {
        if (!ShaderTypes.Identifier(name))
            throw ShaderErrors.Fail("SHADER_IDENTIFIER", "GLSL binding requires an identifier.", actual: name);
        if (shadow is null || !ReferenceEquals(shadow.Owner, graph))
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Shadow belongs to another graph.");
        if (!bindings.TryAdd(name, new("sampler2DShadow", null, Shadow: shadow)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }
    /// <summary>Connect an owned linear Cube to a fragment samplerCube symbol.</summary>
    public void BindCube(string name, ShaderSampledCube value)
    {
        if (value is null || !ReferenceEquals(value.Owner, graph))
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Resource belongs to another graph.");
        BindCubeDeferred(name, () => value);
    }

    internal void BindCubeDeferred(string name, Func<ShaderSampledCube> value)
    {
        if (!ShaderTypes.Identifier(name))
            throw ShaderErrors.Fail("SHADER_IDENTIFIER", "GLSL binding requires an identifier.", actual: name);
        if (!bindings.TryAdd(name, new("samplerCube", null, Cube: value)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }

    internal void BindDeferred<T>(string name,Func<ShaderExpr<T>> value,bool scene=false) where T:struct
    {
        string type=ShaderTypes.Type<T>() switch {ShaderValueType.Float=>"float",ShaderValueType.Float2=>"vec2",ShaderValueType.Float3=>"vec3",ShaderValueType.Float4=>"vec4",ShaderValueType.Bool=>"bool",_=>throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED","Unsupported binding type.")};
        if(!(scene?sceneBindings:bindings).TryAdd(name,new(type,()=>ShaderValue.From(value()),Scene:scene)))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","Duplicate GLSL binding.",actual:name);
    }
    /// <summary>A declared sampler that main() never reaches (an inactive uniform in WebGL). Dead functions may still
    /// name it, so the symbol resolves; lowering a read of it reports the scan that ruled it inactive.</summary>
    internal void BindInactiveSampler(string name,string type,string material)
    {
        if(bindings.ContainsKey(name))return;
        Exception Fail()=>new RenderContractException("THREE_SAMPLER_INACTIVE",
            $"{material}: sampler '{name}' was found unreachable from main() and is not bound, but the shader reads it.")
            {Hint="Name the sampler in main() or in a function that main() calls, outside #ifdef branches that the material's defines remove."};
        bindings.Add(name,type=="samplerCube"?new(type,null,Cube:()=>throw Fail()):new(type,null,()=>throw Fail()));
    }
    internal void BindResourceDeferred(string name,Func<ShaderSampled2D> value,bool scene=false)
    {if(!(scene?sceneBindings:bindings).TryAdd(name,new("sampler2D",null,value,scene)))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","Duplicate GLSL binding.",actual:name);}

    internal void BindPostView<T>(string name, Func<ShaderExpr<T>> value) where T : struct
    {
        string type = ShaderTypes.Type<T>() switch
        {
            ShaderValueType.Float => "float", ShaderValueType.Float3 => "vec3", ShaderValueType.Bool => "bool",
            _ => throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED", "Unsupported GLSL post view binding type.")
        };
        postViewBindings.Add(name, new(type, () =>
        {
            graph.NoteGlslPostView();
            return ShaderValue.From(value());
        }));
    }

    internal void BindPostViewDepth(Func<ShaderSampled2D> resource)
        => postViewBindings.Add(MaterialSceneSampling.Depth, new("sampler2D", null, () =>
        {
            graph.NoteGlslPostView();
            return resource();
        }, PostViewDepth: true));
    /// <summary>Compile an opaque Material main entry to a numeric RGBA expression.</summary>
    public ShaderExpr<ShaderFloat4> CompileMaterial(string source,string module="<glsl-material>") => Compile(source,module,false);
    /// <summary>Compile an opaque fragment and link its smooth varying reads to a GLSL vertex program.</summary>
    public ShaderExpr<ShaderFloat4> CompileMaterial(string source,string module,ShaderProgram vertexProgram)
    {
        ArgumentNullException.ThrowIfNull(vertexProgram);
        if(!vertexProgram.HasGlslVertex)
            throw ShaderErrors.Fail("SHADER_GLSL_VARYING_VERTEX","Link CompileMaterial to a program built from CompileVertex.");
        return Compile(source,module,false,vertexProgram);
    }
    /// <summary>Compile material fields for standard Forward lighting. An optional GLSL vertex program links smooth varyings.</summary>
    public ShaderMaterialSurface CompileLitMaterial(string source, string module = "<glsl-lit-material>", ShaderProgram? vertexProgram = null)
    {
        if (vertexProgram is not null && !vertexProgram.HasGlslVertex)
            throw ShaderErrors.Fail("SHADER_GLSL_VARYING_VERTEX", "Link CompileLitMaterial to a program built from CompileVertex.");
        return CompileFragment(source, module, false, vertexProgram, lit: true).Surface!;
    }
    /// <summary>Compile opt-in Windows HDR Forward physical fields, including coat, specular, anisotropy, film and sheen.</summary>
    public ShaderMaterialSurface CompileLitPhysicalMaterial(string source, string module = "<glsl-physical-material>", ShaderProgram? vertexProgram = null)
    {
        if (vertexProgram is not null && !vertexProgram.HasGlslVertex)
            throw ShaderErrors.Fail("SHADER_GLSL_VARYING_VERTEX", "Link CompileLitPhysicalMaterial to a program built from CompileVertex.");
        return CompileFragment(source, module, false, vertexProgram, lit: true, physical: true).Surface!;
    }
    /// <summary>Compile straight RGBA for GlslOutputs.TranslucentMaterial, optionally linking smooth vertex varyings.</summary>
    public ShaderExpr<ShaderFloat4> CompileTranslucentMaterial(string source,string module="<glsl-translucent-material>",ShaderProgram? vertexProgram=null)
    {
        if(vertexProgram is not null&&!vertexProgram.HasGlslVertex)
            throw ShaderErrors.Fail("SHADER_GLSL_VARYING_VERTEX","Link CompileTranslucentMaterial to a program built from CompileVertex.");
        return Compile(source,module,false,vertexProgram,translucent:true);
    }
    /// <summary>Compile a mainImage entry to a numeric RGBA expression. Bind fragCoord explicitly.</summary>
    public ShaderExpr<ShaderFloat4> CompilePost(string source,string module="<glsl-post>") => Compile(source,module,true);
    /// <summary>Compile fullscreen GLSL main to raw RGBA for a numerical Compute target.</summary>
    public ShaderExpr<ShaderFloat4> CompilePass(string source,string module="<glsl-pass>")
        => Compile(source,module,false,pass:true);

    /// <summary>Compile two numerical outputs by GLSL layout location, retaining their GLSL names.</summary>
    public ShaderProgram CompilePassPair(string entry, string source, string module = "<glsl-pass-pair>")
    {
        var outputs = CompileFragment(source, module, false, pass: true, outputLimit: 2).Pair!;
        return graph.BuildGlslComputeOutputs(entry, outputs);
    }

    /// <summary>Compile two to four named Float4 outputs numbered consecutively from zero for a single numerical dispatch.</summary>
    public ShaderProgram CompilePassOutputs(string entry, string source, string module = "<glsl-pass-outputs>")
        => graph.BuildGlslComputeOutputs(entry, CompileFragment(source, module, false, pass: true, outputLimit: 4).Pair!);

    /// <summary>Compile a mesh vertex entry. Displacement bound is the maximum distance from the original position, in local mesh units.</summary>
    public GlslVertexOutputs CompileVertex(string source,float displacementBound,string module="<glsl-vertex>")
        => CompileVertexCore(source, displacementBound, module);

    // The Three.js entry can cull against undeformed geometry or opt out per mesh.
    internal GlslVertexOutputs CompileThreeVertex(string source, float? displacementBound, string module)
        => CompileVertexCore(source, displacementBound, module);

    private GlslVertexOutputs CompileVertexCore(string source, float? displacementBound, string module)
    {
        diagnostics.Clear();LastCost=new(0,[],[]);int start=graph.NodeCount;
        if (displacementBound is { } bound) ValidateDisplacementBound(bound,new(module,1,1));
        var parsed = ShaderGlslSyntax.Parse(source, module, true, three: graph.ThreeAuthoredGlsl);
        if (parsed.FragmentDepthSource is { } depth) throw FragmentDepthEntry(depth);
        ValidateCubeDeclarations(parsed, materialFragment: false);
        ValidateVolumeDeclarations(parsed);
        bool clipOutput = false;
        Unit unit;
        try
        {
            clipOutput = ThreePointQuad;
            unit = PrepareVertex(parsed, EnableThreeVertexBuiltins, EnableThreeInstanceBuiltins, UseDefaultThreeVertex, clipOutput);
        }
        catch (ShaderBuildException error) when (EnableThreeVertexBuiltins && error.Diagnostic.Code == VertexPositionForm)
        {
            unit = PrepareVertex(parsed, true, EnableThreeInstanceBuiltins, UseDefaultThreeVertex, clipOutput: true);
            if (displacementBound.HasValue)
                throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_CLIP_BOUND",
                    "A general clip-space output has no local-space displacement bound. Omit displacementBound; disable mesh frustum culling if its geometry bounds no longer cover the output.",
                    source: error.Diagnostic.Source);
            clipOutput = true;
        }
        var lower=new Lower(graph,bindings,unit,diagnostics,false,ForceUnrollForTest,runtimeLoopIterationLimit:RuntimeLoopIterationLimit)
        { KeepLegacyControl = KeepLegacyControlForTest, ThreeControlFlow = ThreeControlFlow, ThreeInstancedVertex = EnableThreeInstanceBuiltins };
        try
        {
            var result = lower.RunVertex(module, EnableThreeVertexBuiltins, clipOutput, ThreePointQuad);
            graph.NoteGlslControlDiagnostics(diagnostics, ThreeControlFlow ? true : null);
            return result with { DisplacementBound = displacementBound };
        }
        finally{LastCost=lower.Cost(graph.NodeCount-start);}
    }
    internal static void ValidateDisplacementBound(float bound,ShaderSourceSpan? source)
    {
        if(!float.IsFinite(bound)||bound<0)
            throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_DISPLACEMENT_BOUND",
                "Declare a finite, nonnegative displacementBound in local mesh units.",source:source);
    }
    private Dictionary<string,Bound> WithDefaultBindings(Unit unit, Dictionary<string,Bound> defaults, ShaderProgram? vertex = null)
    {
        if(defaults.Count==0)return bindings;
        // Preserve explicit bindings and authored symbols that predate the scene input names.
        var result=new Dictionary<string,Bound>(bindings,StringComparer.Ordinal);
        var outputs=vertex?.GlslVaryings??[];
        foreach(var (name,binding) in defaults)
            if(!unit.Declarations.Any(d=>d.Identifier.Text==name&&d.Qualifier.Text is "const" or "out")&&
               !outputs.Any(output=>output.Name==name))
                result.TryAdd(name,binding);
        return result;
    }

    private ShaderExpr<ShaderFloat4> Compile(string source,string module,bool post,ShaderProgram? vertex=null,bool translucent=false,bool pass=false)
        => CompileFragment(source, module, post, vertex, translucent, pass).Color;

    private (ShaderExpr<ShaderFloat4> Color, ShaderMaterialSurface? Surface, ShaderComputeOutput[]? Pair) CompileFragment(string source,string module,bool post,
        ShaderProgram? vertex=null,bool translucent=false,bool pass=false,bool lit=false,int outputLimit=1,bool physical=false)
    {
        diagnostics.Clear(); LastCost=new(0,[],[]); int start=graph.NodeCount;
        var unit=ShaderGlslSyntax.Parse(source,module,linkedMaterial:vertex is not null,three:graph.ThreeAuthoredGlsl||EnableThreeChunks);
        if (unit.FragmentDepthSource is { } depth && (pass || post || translucent)) throw FragmentDepthEntry(depth);
        ValidateCubeDeclarations(unit, materialFragment: !post && !pass);
        ValidateVolumeDeclarations(unit);
        if(post&&unit.Declarations.FirstOrDefault(d=>d.Identifier.Text==MaterialSceneSampling.Color) is {} scene)
            throw ShaderErrors.Fail("SHADER_GLSL_POST_SCENE_INPUT", "Use iChannel0 for scene color in CompilePost.",
                source:scene.Identifier.Span,actual:scene.Identifier.Text);
        if(pass&&unit.Declarations.FirstOrDefault(d=>d.Identifier.Text is "opaqueColor" or "opaqueViewDepth" or "iChannel0" ||
            d.Qualifier.Text is not ("const" or "out") && ShaderGlslPostView.IsPassSceneName(d.Identifier.Text)) is {} passScene)
            throw ShaderErrors.Fail(ShaderGlslPostView.PassDiagnostic, ShaderGlslPostView.PassMessage,
                source:passScene.Identifier.Span,actual:passScene.Identifier.Text);
        var inputs=post?WithDefaultBindings(unit, postViewBindings):pass?bindings:WithDefaultBindings(unit, sceneBindings, vertex);
        var linked=vertex is null?null:new LinkedVaryings(this,unit,vertex,inputs);
        var lower=new Lower(graph,linked?.Inputs??inputs,unit,diagnostics,post,ForceUnrollForTest,materialFragment:!post&&!pass,runtimeLoopIterationLimit:RuntimeLoopIterationLimit)
        {
            LitNormal = LitNormal, LitPhysical = physical, KeepLegacyControl = KeepLegacyControlForTest,
            PreferRuntimeBranches = PreferRuntimeBranches, ThreeControlFlow = ThreeControlFlow, ThreeColorChunk = ThreeColorChunk,
            ThreeCutoutColor = ThreeCutoutColor, ThreeFullscreenVarying = ThreeFullscreenVarying
        };
        try
        {
            var result=lower.Run(module,translucent,pass,lit,outputLimit);
            if (ThreeMaterialOutput is { } display) result = display(result);
            if (RedThreeColorTarget) result = StoreThreeRed(result, lower.Current);
            if (QuantizeThreeColorTarget)
            {
                result = StoreThreeUnorm(result, lower.Current);
                if (lower.PairedOutputs is { } colors)
                    for (int i = 0; i < colors.Length; i++)
                        colors[i] = colors[i] with { Value = i == 0 ? result : StoreThreeUnorm(colors[i].Value, lower.Current) };
            }
            linked?.Finish();
            var coverage = lower.Coverage();
            var fragmentDepth = lower.ReadFragmentDepth();
            var surface = lower.LitSurface;
            if (lower.RasterOutputs is { } rasterRoots && coverage is { } cutout)
            {
                var alpha = graph.Component(rasterRoots[0].Value, 3);
                var zero = graph.Constant(0f);
                var outside = graph.Or(graph.Less(alpha, zero), graph.Less(graph.Constant(1f), alpha));
                var inRange = graph.NumericChecks == ShaderNumericChecks.ThreeGpu
                    ? graph.Not(outside) : graph.And(graph.GlslFinite(alpha.NodeId, lower.Current), graph.Not(outside));
                var valid = graph.And(inRange, graph.Not(graph.Less(cutout, zero)));
                coverage = graph.Select(valid, graph.Multiply(cutout, alpha), graph.Constant(-1f));
            }
            if (fragmentDepth is not null && coverage is not null)
                throw ShaderErrors.Fail("SHADER_GLSL_FRAG_DEPTH_DISCARD", "Authored depth cannot be combined with discard.", source: unit.FragmentDepthSource,
                    hint: "Use a separate opaque Forward material without discard.");
            if (surface is not null)
            {
                if (UseLitVertexColors)
                {
                    var color = graph.ReuseInput<ShaderFloat4>(MaterialAttributeInputs.FragmentColor, ShaderSemantic.None);
                    var rgb = graph.Compose(graph.Rgb(color), graph.Constant(1f));
                    rgb = graph.Add(rgb, graph.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
                    surface = surface with { BaseColor = graph.Multiply(surface.BaseColor, rgb) };
                    if (coverage is { } maskValue)
                    {
                        var invalid = graph.Less(maskValue, graph.Constant(0f));
                        coverage = graph.Select(invalid, maskValue, graph.Multiply(maskValue, graph.Component(color, 3)));
                    }
                }
                surface = surface with { GlslCoverage = coverage, GlslFragmentDepth = fragmentDepth, GlslRasterOutputs = lower.RasterOutputs };
            }
            else if (coverage is { } mask)
            {
                // The same explicitly bound color can be returned by several fragment candidates.
                // Give this result its own node so its coverage follows only this compile.
                result = graph.Compose(graph.Rgb(result), graph.Component(result, 3));
                graph.NoteGlslCoverage(result, mask);
            }
            else if (fragmentDepth is { } depthResult)
            {
                result = graph.Compose(graph.Rgb(result), graph.Component(result, 3));
                graph.NoteGlslFragmentDepth(result, depthResult);
            }
            if (surface is null && lower.RasterOutputs is { } raster)
            {
                var original = result;
                result = graph.Compose(graph.Rgb(result), graph.Component(result, 3));
                if (graph.GlslCoverage(original) is { } rasterCoverage) graph.NoteGlslCoverage(result, rasterCoverage);
                if (graph.GlslFragmentDepth(original) is { } rasterDepth) graph.NoteGlslFragmentDepth(result, rasterDepth);
                graph.NoteGlslRasterOutputs(result, raster);
            }
            if(post&&unit.Functions.FirstOrDefault(f=>f.Identifier.Text=="mainImage") is {} main&&main.Body.Statements.LastOrDefault() is Assignment assignment
                && assignment.Target is Name target&&target.Value.Text==main.Parameters[0].Identifier.Text&&Encoded(assignment.Value) is {} span)
                graph.NoteGlslEncodedResult(result,span);
            LastCost=lower.Cost(graph.NodeCount-start);
            string usage=graph.Capacity==ShaderCapacity.Standard
                ?FormattableString.Invariant($"{graph.NodeCount}/{graph.MaximumNodeCount} nodes ({100.0*graph.NodeCount/graph.MaximumNodeCount:F1}%)")
                :FormattableString.Invariant($"{graph.DeclarationBytes}/{graph.InputBudgetBytes} input bytes ({100.0*graph.DeclarationBytes/graph.InputBudgetBytes:F1}%)");
            string numeric="";
            if(graph.NumericChecks==ShaderNumericChecks.PerNode)
            {
                int? checks=pass?null:graph.GlslColorCheckCount(result);
                string choice=graph.GBufferBuilderOrigin ? "FinalOutput is unavailable for RenderGBufferLightingBuilder." : graph.RenderBuilderOrigin ? "For a GLSL output, new RenderShaderBuilder(kind, capacity, ShaderNumericChecks.FinalOutput) checks only the final value." : "For a GLSL output, new ShaderGraphBuilder(capacity, ShaderNumericChecks.FinalOutput) checks only the final value.";
                numeric=(checks is {} count?$" At this point a Color program emits {count} numeric check calls.":"")+$" {choice} Use PerNode to locate intermediate NaN.";
            }
            diagnostics.Add(new("SHADER_GLSL_COST","info",$"Created {LastCost.Nodes} nodes; graph {usage}, capacity {graph.Capacity}. {Describe(LastCost,3,false,lower.InlineDescription())}{numeric}"));
            graph.NoteGlslControlDiagnostics(diagnostics, PreferRuntimeBranches || ThreeControlFlow);
            graph.NoteGlslOutput(result);
            if (!post && !pass && !translucent && !lit && graph.NumericChecks != ShaderNumericChecks.PerNode)
                graph.NoteGlslMaterialOutput(result);
            if(translucent)graph.NoteGlslTranslucentOutput(result,module);
            if(pass)graph.NoteGlslPassOutput(result,module,lower.Current);
            if (lower.PairedOutputs is { } outputs)
                foreach (var extra in outputs.Skip(1)) graph.NoteGlslPassOutput(extra.Value, module, lower.Current);
            return (result, surface, lower.PairedOutputs);
        }
        catch (Exception error) when(error is ShaderBuildException {Diagnostic.Code:"SHADER_NODE_BOUNDS"} || error is RenderContractException {Code:"DEVICE_BUDGET_INPUT"})
        {
            LastCost=lower.Cost(graph.NodeCount-start);
            var cause=lower.LargestCause();
            bool budget=error is RenderContractException;
            long attempted=graph.AttemptedDeclarationBytes;
            var original=error is ShaderBuildException shader?shader.Diagnostic:new ShaderDiagnostic("DEVICE_BUDGET_INPUT","error",FormattableString.Invariant($"DeviceBudget input {attempted}/{graph.InputBudgetBytes} bytes ({100.0*attempted/graph.InputBudgetBytes:F1}%)."),Expected:graph.InputBudgetBytes.ToString(CultureInfo.InvariantCulture),Actual:attempted.ToString(CultureInfo.InvariantCulture));
            string hint=budget?"Reduce heavy function calls; move calculations to uniforms, textures, or another pass.":"Use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget); keep Compute loop state within 4 floats, avoid nested loops and heavy calls inside unrolled loops.";
            if (!budget && !pass)
            {
                hint = $"In {(post ? "PostModule" : "MaterialModule")}, use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput) to check only final output. ";
                if (!post) hint += "The development session automatically re-checks a material with a non-finite final output. ";
                hint += "For manual inspection of intermediates, select ShaderNumericChecks.PerNode.";
            }
            string usage=budget?"":FormattableString.Invariant($" Nodes {graph.NodeCount}/{graph.MaximumNodeCount} ({100.0*graph.NodeCount/graph.MaximumNodeCount:F1}%).");
            throw new ShaderBuildException(original with { Source=cause??lower.Current, Message=original.Message+usage+" "+Describe(LastCost,5,true,lower.InlineDescription()), Hint=$"{hint} At limit: {lower.Current.File}:{lower.Current.Line}:{lower.Current.Column}." });
        }
        catch(ShaderBuildException)
        {
            LastCost=lower.Cost(graph.NodeCount-start);
            diagnostics.Add(new("SHADER_GLSL_COST","info",$"Created {LastCost.Nodes} nodes before rejection. {Describe(LastCost,3,false,lower.InlineDescription())}"));
            throw;
        }
        finally { LastCost=lower.Cost(graph.NodeCount-start); }
    }
    private static void ValidateCubeDeclarations(Unit unit, bool materialFragment)
    {
        foreach (var declaration in unit.Declarations.Where(d => d.Type.Text == "samplerCube"))
        {
            if (!materialFragment)
                throw ShaderErrors.Fail("SHADER_GLSL_CUBE_STAGE", "samplerCube is supported in material fragments only.",
                    source: declaration.Type.Span, actual: declaration.Identifier.Text);
            if (declaration.Qualifier.Text != "uniform")
                throw ShaderErrors.Fail("SHADER_GLSL_CUBE_UNIFORM", "Declare samplerCube as a bound uniform.",
                    source: declaration.Type.Span, actual: declaration.Identifier.Text);
        }
    }

    private static ShaderBuildException FragmentDepthEntry(ShaderSourceSpan depth)
        => ShaderErrors.Fail("SHADER_GLSL_FRAG_DEPTH_ENTRY", "gl_FragDepth requires an opaque Forward fragment material.", source: depth,
            hint: "Use CompileMaterial or CompileLitMaterial and the Windows Vulkan Forward target.");

    private static string Describe(ShaderGlslCost cost,int count,bool unrolledOnly=false,string inlined="")
    {
        string functions="Functions (body counted once, each graph call counted once): "+string.Join("; ",cost.Functions.OrderByDescending(x=>x.Nodes).Take(count).Select(x=>$"{x.Name} line {x.Line}: {x.Nodes} nodes/{x.Calls} calls"))+".";
        if(inlined.Length!=0)functions+=" Inlined: "+inlined+".";
        string loops=string.Join("; ",cost.Loops.Where(x=>!unrolledOnly||!x.Folded).OrderByDescending(x=>x.Nodes).Take(count).Select(x=>$"line {x.Line}: {x.Iterations} iterations, {x.Nodes} nodes, {(x.Folded?"folded":x.Reason)}"));
        return loops.Length==0?functions:functions+" "+(unrolledOnly?"Unrolled loops: ":"Loops: ")+loops+".";
    }
    private static ShaderSourceSpan? Encoded(Expression expression)=>expression switch
    {
        Call call when call.Identifier.Text=="LinearToSrgb"=>call.Span,
        Call call when call.Identifier.Text=="vec4"&&call.Arguments.Length>0=>Encoded(call.Arguments[0]),
        _=>null
    };

    private sealed partial class Lower
    {
        private readonly ShaderGraphBuilder graph;
        private readonly ShaderGlslArithmetic math;
        private readonly Unit unit;
        private readonly Dictionary<string,Function> functions=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Slot> globals=new(StringComparer.Ordinal);
        private readonly HashSet<string> globalConstants=new(StringComparer.Ordinal);
        private readonly List<Dictionary<string,Slot>> scopes=[];
        private readonly HashSet<string> activeCalls=new(StringComparer.Ordinal);
        private readonly List<ShaderDiagnostic> diagnostics;
        private readonly bool post;
        private readonly bool forceUnrollForTest;
        private readonly FunctionCatalog catalog;
        private readonly Dictionary<string,Bound> bindings;
        private readonly bool functionBody;
        // sampler2D parameters of the helpers being inlined, innermost last.
        private readonly List<string> inlinedSamplerParameters = [];
        private readonly bool materialFragment;
        private readonly bool includeNoise;
        private readonly bool libraryBody;
        private bool vertexEntry;
        private bool translucentMaterial;
        private bool litMaterial;
        private bool expressionEffects;
        private bool hasPrivateGlobals;
        private Mask expressionMask = True;
        private readonly HashSet<string> functionsWithWriteback = new(StringComparer.Ordinal);
        private Mask discarded = False;
        private ShaderSourceSpan? discardSource;
        internal ShaderMaterialSurface? LitSurface { get; private set; }
        internal Func<string, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>>? ThreeColorChunk { get; init; }
        internal sealed class FunctionCatalog(ShaderGraphBuilder root)
        {
            internal readonly Dictionary<string,OutlinedFunction> Built=new(StringComparer.Ordinal);
            internal readonly Dictionary<string,string> Reasons=new(StringComparer.Ordinal);
            internal readonly HashSet<string> LoopInlined=new(StringComparer.Ordinal);
            private int next;
            internal string Name(bool library)
            {
                string prefix = library ? ShaderGlslLibrary.GraphFunctionPrefix : "glslFunction";
                string name;
                do { name = prefix + (next++).ToString(CultureInfo.InvariantCulture); } while (root.HasShaderSymbol(name));
                return name;
            }
        }
        internal sealed record OutlinedFunction(ShaderGraphFunction Graph, Token[] Captures);
        private sealed class FunctionResourceException : Exception;
        private readonly List<Token> uniformCaptures = [];
        private int explicitParameterCount;
        private int loopDepth;
        private ShaderSourceSpan current=new("<glsl>",1,1);
        internal ShaderSourceSpan Current => current;
        private readonly Dictionary<string,(ShaderSourceSpan Source,int Calls,int Nodes)> functionCosts=new(StringComparer.Ordinal);
        private readonly List<(ShaderSourceSpan Source,int Iterations,bool Folded,string Reason,int Nodes)> loopCosts=[];
        internal ShaderGlslCost Cost(int nodes)=>new(nodes,functionCosts.Select(x=>new ShaderGlslFunctionCost(x.Key,x.Value.Source.Line,x.Value.Calls,x.Value.Nodes)).OrderByDescending(x=>x.Nodes).ToArray(),loopCosts.Select(x=>new ShaderGlslLoopCost(x.Source.Line,x.Iterations,x.Folded,x.Reason,x.Nodes)).OrderByDescending(x=>x.Nodes).ToArray());
        internal string InlineDescription()=>string.Join("; ",catalog.Reasons.Select(x=>$"{x.Key}: {x.Value}")
            .Concat(catalog.LoopInlined.Where(x=>!catalog.Reasons.ContainsKey(x)).Select(x=>$"{x}: loop-context")));
        internal ShaderSourceSpan? LargestCause()
        {
            var f=functionCosts.Values.OrderByDescending(x=>x.Nodes).FirstOrDefault(); var l=loopCosts.OrderByDescending(x=>x.Nodes).FirstOrDefault();
            return f.Nodes>=l.Nodes?f.Source:l.Source;
        }
        private sealed record Data(string Type,ShaderGlslArithmetic.Value Number,Data[]? Columns=null,ShaderSampled2D? Resource=null,ShaderSampledCube? Cube=null);
        private sealed class Slot
        {
            internal readonly string Type;internal readonly bool Mutable;private Data? value;private Func<Data>? factory;
            internal bool Written;
            internal Func<Data>? Load;
            internal Action<Data>? Store;
            internal Slot(string type,Data value,bool mutable=true){Type=type;Mutable=mutable;this.value=value;}
            internal Slot(string type,Func<Data> factory,bool mutable=true){Type=type;Mutable=mutable;this.factory=factory;}
            internal Data Value {get {if(Load is not null)return Load();if(value is null){value=factory!();factory=null;}return value;}set {if(Store is not null){Store(value);return;}this.value=value;factory=null;}}
        }
        private readonly record struct Mask(bool? Constant,ShaderExpr<ShaderBool> Expression);
        private readonly record struct Flow(Mask Normal,Mask Break,Mask Continue,Mask Return);
        private sealed class Frame(string type,Data? value) {internal readonly string Type=type;internal Data? Result=value;}
        private readonly Stack<Frame> frames=new();
        private readonly Stack<int> scopeFloors=new();
        private static Mask True=>new(true,default);private static Mask False=>new(false,default);
        private ShaderBuildException Error(string code,ShaderSourceSpan at,string message,string? actual=null,string? hint=null)
            =>new(ShaderErrors.Diagnostic(code,message,source:at,actual:actual,hint:hint));
        private ShaderBuildException TypeError(ShaderSourceSpan at,string message,string? actual=null)=>Error("SHADER_GLSL_TYPE",at,message,actual);
        private void CheckBoundDeclaration(Declaration declaration, string suppliedType)
        {
            string type = declaration.Type.Text;
            if (suppliedType == type) return;
            if ((graph.ThreeAuthoredGlsl || ThreeControlFlow) && ArrayType(type, out _, out int declared) &&
                ArrayType(suppliedType, out _, out int supplied) && declared != supplied)
                throw Error("THREE_SHADER_UNIFORM_ARRAY_LENGTH", declaration.Identifier.Span,
                    $"Uniform '{declaration.Identifier.Text}' declares {type}, but the C# value supplies {suppliedType}.",
                    declaration.Identifier.Text);
            throw TypeError(declaration.Type.Span, "GLSL declaration and bound input type differ.", type + " / " + suppliedType);
        }
        private ShaderBuildException Unknown(Token at,IEnumerable<string>? candidates=null)
        {
            var names=(candidates??globals.Keys.Concat(scopes.SelectMany(s=>s.Keys)).Concat(functions.Keys)).Distinct(StringComparer.Ordinal)
                .OrderBy(n=>Distance(at.Text,n)).ThenBy(n=>n,StringComparer.Ordinal).Take(3);
            return Error("SHADER_GLSL_SYMBOL",at.Span,"Unknown GLSL symbol.",at.Text,"Candidates: "+string.Join(", ",names));
        }
        private static int Distance(string a,string b)
        {
            if(a.Length>128||b.Length>128)return 256;var row=Enumerable.Range(0,b.Length+1).ToArray();
            for(int i=1;i<=a.Length;i++){int diagonal=row[0];row[0]=i;for(int j=1;j<=b.Length;j++){int old=row[j];row[j]=Math.Min(Math.Min(row[j]+1,row[j-1]+1),diagonal+(a[i-1]==b[j-1]?0:1));diagonal=old;}}return row[b.Length];
        }
        internal Lower(ShaderGraphBuilder graph,Dictionary<string,Bound> bindings,Unit unit,List<ShaderDiagnostic> diagnostics,bool post,bool forceUnrollForTest,FunctionCatalog? catalog=null,bool functionBody=false,bool materialFragment=false,bool libraryBody=false,int runtimeLoopIterationLimit=ShaderGlslControl.DefaultIterations)
        {
            this.graph=graph;math=new(graph);this.unit=unit;this.diagnostics=diagnostics;this.post=post;this.forceUnrollForTest=forceUnrollForTest;this.bindings=bindings;this.catalog=catalog??new(graph);this.functionBody=functionBody;this.materialFragment=materialFragment;this.libraryBody=libraryBody;
            this.runtimeLoopIterationLimit=runtimeLoopIterationLimit;
            foreach(var pair in bindings)
            {
                var b=pair.Value;
                globals.Add(pair.Key, new(b.Type, () =>
                {
                    if (functionBody)
                    {
                        var declaration = unit.Declarations.FirstOrDefault(d => d.Qualifier.Text == "uniform" && d.Identifier.Text == pair.Key);
                        if (declaration is null || b.Value is null || !GraphType(b.Type)
                            || runtimeConstructionDepth != 0 || explicitParameterCount + uniformCaptures.Count >= 16)
                            throw new FunctionResourceException();
                        string name = "glslCapture" + uniformCaptures.Count.ToString(CultureInfo.InvariantCulture);
                        uniformCaptures.Add(declaration.Identifier);
                        return FunctionInput(b.Type, name, declaration.Identifier.Span);
                    }
                    if(b.Resource is not null)
                    {
                        var resource = b.Resource();
                        if (b.PostViewDepth) postViewDepth = resource;
                        return new Data(b.Type, default, Resource: resource);
                    }
                    if (b.Cube is not null) return new Data(b.Type, default, Cube: b.Cube());
                    if (b.Shadow is not null)
                        throw Error("SHADER_GLSL_SHADOW_SAMPLER", new("<glsl>"),
                            "Pass the bound shadow name directly to shadowVisibility(name, worldPosition).", pair.Key);
                    return BoundValues(b);
                }, false));
            }
            includeNoise = unit.Functions.Any(function => function.Library);
            foreach(var function in unit.Functions)if(!functions.TryAdd(function.Identifier.Text,function))throw Error("SHADER_GLSL_SYMBOL",function.Identifier.Span,"Duplicate function.",function.Identifier.Text);
        }
        private void ValidateFunctions()
        {
            var state=new Dictionary<string,int>(StringComparer.Ordinal);
            bool collectGradientFootprints = materialFragment && ThreeControlFlow && !unit.HasDiscard;
            bool collectImplicitFootprints = collectGradientFootprints && graph.NumericChecks == ShaderNumericChecks.ThreeGpu && !litMaterial;
            IEnumerable<Call> Calls(Expression expression)
            {
                if(expression is Call call){yield return call;foreach(var a in call.Arguments)foreach(var nested in Calls(a))yield return nested;}
                else if(expression is Unary unary)
                {
                    expressionEffects |= unary.Operator.Text is "++" or "--";
                    foreach(var nested in Calls(unary.Value))yield return nested;
                }
                else if(expression is Postfix postfix)
                {
                    expressionEffects = true;
                    foreach(var nested in Calls(postfix.Value))yield return nested;
                }
                else if(expression is Binary binary){foreach(var nested in Calls(binary.Left))yield return nested;foreach(var nested in Calls(binary.Right))yield return nested;}
                else if(expression is Conditional conditional){foreach(var nested in Calls(conditional.Condition))yield return nested;foreach(var nested in Calls(conditional.Yes))yield return nested;foreach(var nested in Calls(conditional.No))yield return nested;}
                else if(expression is Member member){foreach(var nested in Calls(member.Target))yield return nested;}
                else if(expression is Subscript subscript){foreach(var nested in Calls(subscript.Target))yield return nested;foreach(var nested in Calls(subscript.Index))yield return nested;}
            }
            IEnumerable<Call> Statements(Statement statement, string functionName)
            {
                switch(statement)
                {
                    case Block block:foreach(var child in block.Statements)foreach(var call in Statements(child,functionName))yield return call;break;
                    case Sequence sequence:foreach(var child in sequence.Statements)foreach(var call in Statements(child,functionName))yield return call;break;
                    case Variable {Initial:not null} variable:foreach(var call in Calls(variable.Initial))yield return call;break;
                    case Assignment assignment:foreach(var call in Calls(assignment.Target))yield return call;foreach(var call in Calls(assignment.Value))yield return call;break;
                    case ExpressionStatement expression:foreach(var call in Calls(expression.Value))yield return call;break;
                    case If branch:foreach(var call in Calls(branch.Condition))yield return call;foreach(var call in Statements(branch.Yes,functionName))yield return call;if(branch.No is not null)foreach(var call in Statements(branch.No,functionName))yield return call;break;
                    case For loop:
                        foreach(var call in Statements(loop.Initial,functionName))yield return call;
                        foreach(var call in Calls(loop.Condition))yield return call;
                        if (loop.Increment is not ExpressionStatement { Value: Unary { Operator.Text: "++", Value: Name } })
                            foreach(var call in Statements(loop.Increment,functionName))yield return call;
                        foreach(var call in Statements(loop.Body,functionName))yield return call;
                        break;
                    case While loop:
                        foreach(var call in Calls(loop.Condition))yield return call;
                        foreach(var call in Statements(loop.Body,functionName))yield return call;
                        break;
                    case Jump {Value:not null} jump:foreach(var call in Calls(jump.Value))yield return call;break;
                    case Discard cut:
                        if (!materialFragment || translucentMaterial && !ThreeControlFlow)
                            throw Error("SHADER_GLSL_DISCARD_STAGE", cut.Span,
                                "discard requires an opaque CompileMaterial or CompileLitMaterial fragment.");
                        if (functionName != "main") functionsWithDiscard.Add(functionName);
                        break;
                }
            }
            static bool AlwaysReturns(Statement statement) => statement switch {
                Jump {Keyword.Text:"return"} or Discard=>true,
                Block block=>block.Statements.Any(AlwaysReturns),
                Sequence sequence=>sequence.Statements.Any(AlwaysReturns),
                If branch when branch.No is not null=>AlwaysReturns(branch.Yes)&&AlwaysReturns(branch.No),
                _=>false};
            void Visit(Function function,int depth)
            {
                if(depth>128)throw Error("SHADER_GLSL_UNSUPPORTED",function.Identifier.Span,"Function call nesting exceeds 128.",function.Identifier.Text);
                if(state.TryGetValue(function.Identifier.Text,out int status))
                {if(status==1)throw Error("SHADER_GLSL_UNSUPPORTED",function.Identifier.Span,"Recursive functions are not supported.",function.Identifier.Text,"Use a bounded for loop.");return;}
                state.Add(function.Identifier.Text,1);
                if(function.Type.Text!="void"&&!AlwaysReturns(function.Body))throw TypeError(function.Identifier.Span,"Every path of a non-void function must return a value.",function.Identifier.Text);
                if (function.Identifier.Text is not ("main" or "mainImage") && function.Parameters.Any(p => p.Qualifier.Text != "in"))
                {
                    expressionEffects = true;
                    functionsWithWriteback.Add(function.Identifier.Text);
                    catalog.Reasons[function.Identifier.Text] = "parameter-writeback";
                }
                int gradientSamples = 0;
                bool inputDerivative = false;
                foreach(var statement in function.Body.Statements)
                foreach(var call in Statements(statement,function.Identifier.Text))
                {
                    if(functions.TryGetValue(call.Identifier.Text,out var target))
                    {
                        Visit(target,depth+1);
                        if (functionsWithDiscard.Contains(target.Identifier.Text))
                        {
                            if (function.Identifier.Text == "main") helperCutouts.Add(statement);
                            else functionsWithDiscard.Add(function.Identifier.Text);
                        }
                        if (functionsWithWriteback.Contains(target.Identifier.Text)) functionsWithWriteback.Add(function.Identifier.Text);
                        if (functionsWithGradientFootprints.Contains(target.Identifier.Text)) functionsWithGradientFootprints.Add(function.Identifier.Text);
                        if (functionsWithImplicitFootprints.Contains(target.Identifier.Text)) functionsWithImplicitFootprints.Add(function.Identifier.Text);
                    }
                    else if (collectGradientFootprints)
                    {
                        gradientSamples += call.Identifier.Text == "textureGrad" ? 1 : 0;
                        inputDerivative |= call.Identifier.Text is "dFdx" or "dFdy" && call.Arguments is [Name];
                        if (collectImplicitFootprints && call.Identifier.Text is ("texture" or "texture2D") && call.Arguments is [Name, _] or [Name, _, _])
                            functionsWithImplicitFootprints.Add(function.Identifier.Text);
                    }
                }
                if (functionsWithDiscard.Contains(function.Identifier.Text))
                {
                    // A kill is a masked effect on the caller, including in short-circuit expressions.
                    expressionEffects = true;
                    catalog.Reasons[function.Identifier.Text] = "discard";
                }
                if (inputDerivative && gradientSamples >= 2) functionsWithGradientFootprints.Add(function.Identifier.Text);
                state[function.Identifier.Text]=2;
            }
            foreach(var f in unit.Functions)Visit(f,0);
            hasPrivateGlobals = unit.Declarations.Any(d => d.Qualifier.Text == "private");
            expressionEffects |= hasPrivateGlobals;
        }

        private Mask Not(Mask a,ShaderSourceSpan at)=>a.Constant is {} c?new(!c,default):new(null,graph.Not(a.Expression,at));
        private Mask And(Mask a,Mask b,ShaderSourceSpan at)=>a.Constant==false||b.Constant==false?False:a.Constant==true?b:b.Constant==true?a:new(null,graph.And(a.Expression,b.Expression,at));
        private Mask Or(Mask a,Mask b,ShaderSourceSpan at)=>a.Constant==true||b.Constant==true?True:a.Constant==false?b:b.Constant==false?a:new(null,graph.Or(a.Expression,b.Expression,at));
        private Mask Condition(Data d,ShaderSourceSpan at)=>d.Type=="bool"?new(null,math.As<ShaderBool>(d.Number,at)):throw TypeError(at,"Condition requires bool.",d.Type);
        private Data Choose(Mask mask,Data yes,Data no,ShaderSourceSpan at)
        {
            if(yes.Type!=no.Type)throw TypeError(at,"Assignment types differ.",yes.Type+"/"+no.Type);
            if(mask.Constant is {} c)return c?yes:no;
            if(yes.Columns is not null&&no.Columns is not null)return new(yes.Type,default,yes.Columns.Zip(no.Columns,(a,b)=>Choose(mask,a,b,at)).ToArray());
            if(yes.Resource is not null||no.Resource is not null||yes.Cube is not null||no.Cube is not null)throw TypeError(at,"Sampler selection is unsupported.");
            if (Typed(yes) || Typed(no)) return TypedSelect(mask, yes, no, at);
            if(yes.Type=="int") {if(yes.Number.Integer is {} a && no.Number.Integer==a)return yes;return TypedSelect(mask, yes, no, at);}
            return new(yes.Type,math.Select(ShaderGlslArithmetic.From(mask.Expression),yes.Number,no.Number,at));
        }
        private bool passEntry;
        private ShaderSampled2D? postViewDepth;

        private Slot? FindLocal(string name)
        {
            int floor=scopeFloors.Count==0?0:scopeFloors.Peek();
            for(int i=scopes.Count-1;i>=floor;i--)if(scopes[i].TryGetValue(name,out var value))return value;
            return null;
        }
        private Slot Lookup(Token name)
        {
            if (FindLocal(name.Text) is { } local) return local;
            return LookupGlobal(name);
        }

        private Slot LookupGlobal(Token name)
        {
            if (functionBody && name.Text is "gl_FragDepth" or ThreeClipOutput or "gl_PointSize") throw new FunctionResourceException();
            // A Three cutout reads gl_FragCoord of the pass that evaluates it (the shadow map pixel in shadows).
            if (materialFragment && unit.HasDiscard &&
                (name.Text == "gl_FragCoord" && !ThreeControlFlow || bindings.TryGetValue(name.Text, out var sceneBinding) && sceneBinding.Scene))
                throw MaterialShaderAuthoring.DiscardShadowError(name.Text,
                    MaterialShaderAuthoring.ShadowSceneInputKind(name.Text), name.Span);
            if(passEntry&&ShaderGlslPostView.IsPassSceneName(name.Text)&&(bindings.ContainsKey(name.Text)||!globals.ContainsKey(name.Text)))
                throw Error(ShaderGlslPostView.PassDiagnostic,name.Span,ShaderGlslPostView.PassMessage,name.Text);
            if(globals.TryGetValue(name.Text,out var global))
            {
                if (functionBody && hasPrivateGlobals && global.Mutable && unit.Declarations.Any(d => d.Qualifier.Text == "private" && d.Identifier.Text == name.Text))
                    throw new FunctionResourceException();
                if(!translucentMaterial&&bindings.TryGetValue(name.Text,out var bound)&&bound.Scene)
                    throw Error(MaterialSceneSampling.TranslucentRequired,name.Span,MaterialSceneSampling.ForwardSupport,name.Text);
                return global;
            }
            if(vertexEntry&&VertexSceneInput(name.Text))throw VertexResourceError(name.Span,name.Text);
            throw Unknown(name);
        }
        private void Push()=>scopes.Add(new(StringComparer.Ordinal));
        private void Pop()=>scopes.RemoveAt(scopes.Count-1);
        private void Declare(Token id,string type,Data value,bool constant=false)
        {
            if (id.Text == "gl_FragDepth")
                throw TypeError(id.Span, "Write the built-in fragment depth without declaring it again.", id.Text);
            if (litMaterial && IsLitField(id.Text))
                throw TypeError(id.Span, "Assign the built-in material field without declaring it again.", id.Text);
            var slot=new Slot(type,value,!constant);
            if(!scopes[^1].TryAdd(id.Text,slot))throw Error("SHADER_GLSL_SYMBOL",id.Span,"Duplicate local variable.",id.Text);
            if (runtimeConstructionDepth != 0 && !constant) Promote(slot,id.Span);
        }
        private void DeclarePrivateGlobal(Declaration declaration)
        {
            var id = declaration.Identifier;
            var type = declaration.Type.Text;
            if (globals.ContainsKey(id.Text) || id.Text == "gl_FragColor" || litMaterial && IsLitField(id.Text))
                throw Error("SHADER_GLSL_SYMBOL", id.Span, "Global variable name is already in use.", id.Text);
            if (declaration.Initial is { } initializer && !ConstantExpression(initializer))
                throw Error("SHADER_GLSL_TYPE", initializer.Span, "A private global requires a constant initializer.", id.Text,
                    "Move per-invocation calculations into the entry function.");
            var value = declaration.Initial is { } initial
                ? Convert(Evaluate(initial), type, id.Span)
                : Zero(type, id.Span);
            globals.Add(id.Text, new(type, value));
        }
        private Data Zero(string type,ShaderSourceSpan at)=>type switch {
            "float"=>new(type,math.Scalar(0,at)),"int"=>new(type,math.Integer(0)),"bool"=>new(type,math.Boolean(false,at)),
            "ivec2" or "vec2" or "vec3" or "vec4"=>new(type,math.Vector([math.Scalar(0,at)],type[^1]-'0',at)),
            "mat2" or "mat3" or "mat4"=>new(type,default,Enumerable.Range(0,type[^1]-'0').Select(_=>Zero("vec"+type[^1],at)).ToArray()),
            _ when AggregateType(type) => ZeroAggregate(type, at),
            _ when ShaderGlslTypedNumeric.GlslType(type) is not null => TypedZero(type, at),
            _=>throw TypeError(at,"Type cannot be used as a local variable.",type)};
        private Data Convert(Data value,string type,ShaderSourceSpan at)
        {
            if(value.Type==type)return value;
            if(type=="float"&&value.Type=="int")
                return Typed(value) ? CastTyped(value, ShaderValueType.Float, at) : new(type,math.ToFloat(value.Number,at));
            throw TypeError(at,"Value does not match declared type.",value.Type+" to "+type);
        }
        private static bool GraphType(string type)=>type is "float" or "vec2" or "vec3" or "vec4" or "bool";
        private Data FunctionInput(string type, string name, ShaderSourceSpan source) => new(type, type switch
        {
            "float" => ShaderGlslArithmetic.From(graph.Input<ShaderFloat>(name, source: source)),
            "vec2" => ShaderGlslArithmetic.From(graph.Input<ShaderFloat2>(name, source: source)),
            "vec3" => ShaderGlslArithmetic.From(graph.Input<ShaderFloat3>(name, source: source)),
            "vec4" => ShaderGlslArithmetic.From(graph.Input<ShaderFloat4>(name, source: source)),
            "bool" => ShaderGlslArithmetic.From(graph.Input<ShaderBool>(name, source: source)),
            _ => throw new InvalidOperationException()
        });
        private bool HasLoop(Function function)
        {
            var visited=new HashSet<string>(StringComparer.Ordinal);
            bool Expr(Expression e)=>e switch {
                Call c=>c.Arguments.Any(Expr)||(functions.TryGetValue(c.Identifier.Text,out var target)&&visited.Add(target.Identifier.Text)&&Stmt(target.Body)),
                Unary u=>Expr(u.Value),Postfix p=>Expr(p.Value),Binary b=>Expr(b.Left)||Expr(b.Right),
                Conditional c=>Expr(c.Condition)||Expr(c.Yes)||Expr(c.No),Member m=>Expr(m.Target),Subscript s=>Expr(s.Target)||Expr(s.Index),_=>false};
            bool Stmt(Statement s)=>s switch {
                For or While=>true,Block b=>b.Statements.Any(Stmt),Sequence q=>q.Statements.Any(Stmt),
                Variable {Initial:not null} v=>Expr(v.Initial),Assignment a=>Expr(a.Target)||Expr(a.Value),
                ExpressionStatement e=>Expr(e.Value),If i=>Expr(i.Condition)||Stmt(i.Yes)||(i.No is not null&&Stmt(i.No)),
                Jump {Value:not null} j=>Expr(j.Value),_=>false};
            return Stmt(function.Body);
        }
        private void Install(ShaderGraphFunction function)
        {
            if(graph.HasGraphFunction(function.Name))return;
            foreach(var node in function.NodeData)
                if(node.Operation==ShaderOperation.Call)
                    Install(catalog.Built.Values.First(f=>f.Graph.Name==node.Name).Graph);
            graph.RegisterGraphFunction(function);
        }
        private OutlinedFunction? Outline(Function function)
        {
            string name=function.Identifier.Text;
            if(catalog.Built.TryGetValue(name,out var existing)){Install(existing.Graph);return existing;}
            if(catalog.Reasons.ContainsKey(name))return null;
            if(function.Parameters.Length>16){catalog.Reasons[name]="parameter-count";return null;}
            if(!GraphType(function.Type.Text)||function.Parameters.Any(p=>!GraphType(p.Type.Text)))
            {catalog.Reasons[name]="signature-type";return null;}
            var bodyGraph=new ShaderGraphBuilder(graph.Capacity,graph.NumericChecks,graph.InputBudgetBytes);
            var body=new Lower(bodyGraph,bindings,unit,new List<ShaderDiagnostic>(),post,forceUnrollForTest,catalog,true,materialFragment,libraryBody:function.Library,runtimeLoopIterationLimit:runtimeLoopIterationLimit)
            {
                LitPhysical = LitPhysical, KeepLegacyControl = KeepLegacyControl,
                PreferRuntimeBranches = PreferRuntimeBranches && !function.Library,
                ThreeControlFlow = ThreeControlFlow && !function.Library,
                cutoutColorTail = cutoutColorTail && !function.Library,
                coverageTail = coverageTail && !function.Library
            };
            body.expressionEffects = expressionEffects;
            body.hasPrivateGlobals = hasPrivateGlobals;
            body.explicitParameterCount = function.Parameters.Length;
            body.translucentMaterial = translucentMaterial;
            body.passEntry = passEntry;
            body.functionsWithWriteback.UnionWith(functionsWithWriteback);
            if (litMaterial)
            {
                body.litMaterial = true;
                body.BindLitFields(function.Identifier.Span);
            }
            bool complete=false;
            try
            {
                foreach(var declaration in unit.Declarations)
                {
                    if(declaration.Qualifier.Text=="const")
                    {
                        var value=body.Convert(body.Evaluate(declaration.Initial!),declaration.Type.Text,declaration.Identifier.Span);
                        body.globals.Add(declaration.Identifier.Text,new Slot(declaration.Type.Text,value,false));
                        body.globalConstants.Add(declaration.Identifier.Text);
                    }
                    else if(declaration.Qualifier.Text is "out" or "private")
                        body.globals.Add(declaration.Identifier.Text,new Slot(declaration.Type.Text,()=>throw new FunctionResourceException()));
                }
                if(!body.globals.ContainsKey("gl_FragColor"))body.globals.Add("gl_FragColor",new Slot("vec4",()=>throw new FunctionResourceException()));
                body.Push();body.scopeFloors.Push(0);
                for(int i=0;i<function.Parameters.Length;i++)
                {
                    var p=function.Parameters[i];string input="glslArgument"+i.ToString(CultureInfo.InvariantCulture);
                    body.Declare(p.Identifier,p.Type.Text,body.FunctionInput(p.Type.Text,input,p.Identifier.Span));
                }
                var frame=new Frame(function.Type.Text,body.Zero(function.Type.Text,function.Identifier.Span));body.frames.Push(frame);
                try{_ = body.Execute(function.Body,True);}finally{body.frames.Pop();}
                var result=body.Numeric(frame.Result!,function.Identifier.Span);string graphName=catalog.Name(function.Library);
                var built=function.Type.Text switch {
                    "float"=>bodyGraph.BuildFunction(graphName,body.math.As<ShaderFloat>(result,function.Identifier.Span)),
                    "vec2"=>bodyGraph.BuildFunction(graphName,body.math.As<ShaderFloat2>(result,function.Identifier.Span)),
                    "vec3"=>bodyGraph.BuildFunction(graphName,body.math.As<ShaderFloat3>(result,function.Identifier.Span)),
                    "vec4"=>bodyGraph.BuildFunction(graphName,body.math.As<ShaderFloat4>(result,function.Identifier.Span)),
                    "bool"=>bodyGraph.BuildFunction(graphName,body.math.As<ShaderBool>(result,function.Identifier.Span)),
                    _=>throw new InvalidOperationException()};
                var outlined = new OutlinedFunction(built, [.. body.uniformCaptures]);
                catalog.Built.Add(name,outlined);complete=true;Install(built);
                diagnostics.AddRange(body.diagnostics);loopCosts.AddRange(body.loopCosts);
                return outlined;
            }
            catch(FunctionResourceException){catalog.Reasons[name]="resource-read";return null;}
            catch(ShaderBuildException) when(!complete){catalog.Reasons[name]="graph-unrepresentable";return null;}
            catch(RenderContractException) when(!complete){catalog.Reasons[name]="graph-unrepresentable";return null;}
        }
        private Data CallOutlined(OutlinedFunction function,Function source,Data[] arguments,ShaderSourceSpan at)
        {
            var explicitArguments = arguments.Select((argument,i) => Convert(argument,source.Parameters[i].Type.Text,source.Parameters[i].Identifier.Span));
            // Resolve captures in the module scope even when the caller shadows a uniform name.
            var values = explicitArguments.Concat(function.Captures.Select(capture => LookupGlobal(capture).Value))
                .Select(value => math.ToFloat(Numeric(value,at),at).Node).ToArray();
            string name = function.Graph.Name;
            var value=source.Type.Text switch {
                "float"=>ShaderGlslArithmetic.From(graph.CallGraph<ShaderFloat>(name,at,values)),
                "vec2"=>ShaderGlslArithmetic.From(graph.CallGraph<ShaderFloat2>(name,at,values)),
                "vec3"=>ShaderGlslArithmetic.From(graph.CallGraph<ShaderFloat3>(name,at,values)),
                "vec4"=>ShaderGlslArithmetic.From(graph.CallGraph<ShaderFloat4>(name,at,values)),
                "bool"=>ShaderGlslArithmetic.From(graph.CallGraph<ShaderBool>(name,at,values)),
                _=>throw new InvalidOperationException()};
            return new Data(source.Type.Text,value);
        }
        internal GlslVertexOutputs RunVertex(string module, bool threeBuiltins, bool clipOutput, bool pointQuad)
        {
            vertexEntry=true;
            if (clipOutput)
            {
                var at = new ShaderSourceSpan(module, 1, 1);
                globals.Add(ThreeClipOutput, new Slot("vec4", () => Zero("vec4", at)));
                if (pointQuad) globals.Add("gl_PointSize", new Slot("float", () => new("float", ShaderGlslArithmetic.From(graph.Constant(1f)))));
            }
            ValidateFunctions();
            var varyings=new List<(ShaderGlslVarying Declaration,Slot Slot)>();
            foreach(var declaration in unit.Declarations)
            {
                if(declaration.Qualifier.Text=="const")
                {
                    if(!ConstType(declaration.Type.Text))throw TypeError(declaration.Type.Span,"Global const requires a numeric or aggregate type.");
                    if(globals.ContainsKey(declaration.Identifier.Text))throw Error("SHADER_GLSL_SYMBOL",declaration.Identifier.Span,"Duplicate global variable.",declaration.Identifier.Text);
                    if(!ConstantExpression(declaration.Initial!))throw TypeError(declaration.Identifier.Span,"Global const requires a constant expression.");
                    globals.Add(declaration.Identifier.Text,new Slot(declaration.Type.Text,Convert(Evaluate(declaration.Initial!),declaration.Type.Text,declaration.Identifier.Span),false));globalConstants.Add(declaration.Identifier.Text);continue;
                }
                if (declaration.Qualifier.Text == "private") { DeclarePrivateGlobal(declaration); continue; }
                if(declaration.Qualifier.Text=="varying")
                {
                    var varying=VertexVarying(declaration, threeBuiltins);
                    var slot=new Slot(declaration.Type.Text,()=>Zero(declaration.Type.Text,declaration.Identifier.Span));
                    if(!globals.TryAdd(varying.Name,slot))
                        throw Error("SHADER_GLSL_VARYING_NAME",varying.Source,"The vertex varying name is already bound or declared.",varying.Name);
                    varyings.Add((varying,slot));
                    continue;
                }
                if(declaration.Qualifier.Text=="out")throw Error("SHADER_GLSL_VARYING_QUALIFIER",declaration.Identifier.Span,"Declare a smooth vertex output using varying.",declaration.Identifier.Text);
                if (declaration.Qualifier.Text == "attribute" ||
                    declaration.Qualifier.Text == "in" && !globals.ContainsKey(declaration.Identifier.Text) && !VertexSceneInput(declaration.Identifier.Text))
                {
                    var name = declaration.Identifier.Text;
                    if (!globals.ContainsKey(name))
                        globals.Add(name, new Slot(declaration.Type.Text, () => ReadVertexAttribute(declaration)));
                }
                if(!globals.TryGetValue(declaration.Identifier.Text,out var bound))
                {
                    if(VertexSceneInput(declaration.Identifier.Text))throw VertexResourceError(declaration.Identifier.Span,declaration.Identifier.Text);
                    throw Unknown(declaration.Identifier,globals.Keys);
                }
                CheckBoundDeclaration(declaration, bound.Type);
            }
            if(!functions.TryGetValue("main",out var function))throw Error("SHADER_GLSL_SYMBOL",new(module,1,1),"Required entry is missing.","main");
            if(function.Type.Text!="void"||function.Parameters.Length!=0)throw TypeError(function.Identifier.Span,"Vertex main must be void main().");
            if(!globals.TryGetValue("position",out var position)||position.Type!="vec3"||!globals.TryGetValue("normal",out var normal)||normal.Type!="vec3")throw Error("SHADER_GLSL_SYMBOL",function.Identifier.Span,"Bind vec3 position and normal for vertex output.");
            Push();scopeFloors.Push(scopes.Count-1);
            var transformed=new Token("transformed",function.Identifier.Span);var objectNormal=new Token("objectNormal",function.Identifier.Span);
            scopes[^1].Add(transformed.Text,new Slot("vec3",()=>position.Value));scopes[^1].Add(objectNormal.Text,new Slot("vec3",()=>normal.Value));
            frames.Push(new("void",null));_ = ExecuteSequence(function.Body.Statements,True);frames.Pop();
            if (clipOutput)
            {
                var clip = globals[ThreeClipOutput];
                if (!clip.Written)
                    throw ShaderErrors.Fail(VertexPositionForm, "The vertex entry never writes its gl_Position output.", source: function.Identifier.Span);
                // Store the extra owned vertex root in the existing GLSL interface.
                // The wrapper consumes it directly; it never occupies a link location.
                if (pointQuad)
                {
                    var at = function.Identifier.Span;
                    var corner = graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None);
                    var coordinates = new Slot("vec2", new Data("vec2", ShaderGlslArithmetic.From(corner)));
                    coordinates.Written = true;
                    varyings.Add((new(ThreePointCoordinate, ShaderValueType.Float2, null, at), coordinates));

                    var center = math.As<ShaderFloat4>(Numeric(clip.Value, at), at);
                    var size = math.As<ShaderFloat>(Numeric(globals["gl_PointSize"].Value, at), at);
                    var extent = graph.ReuseInput<ShaderFloat2>("engineThreeFramePointExtent", ShaderSemantic.None);
                    var w = graph.Component(center, 3);
                    var one = graph.Constant(1f);
                    var twice = graph.Scale(corner, graph.Constant(2f));
                    var offset = graph.Vector2(graph.Subtract(graph.Component(twice, 0), one),
                        graph.Subtract(one, graph.Component(twice, 1)));
                    var delta = graph.Divide(graph.Scale(offset, graph.Multiply(graph.Max(size, graph.Constant(0f)), w)), extent);
                    // A point is clipped at its center. Its expanded corners may cross the viewport.
                    var outside = graph.Or(graph.Less(w, graph.Constant(0f)),
                        graph.Or(graph.Less(w, graph.Abs(graph.Component(center, 0))),
                            graph.Less(w, graph.Abs(graph.Component(center, 1)))));
                    var expanded = graph.Vector4(graph.Add(graph.Component(center, 0), graph.Component(delta, 0)),
                        graph.Add(graph.Component(center, 1), graph.Component(delta, 1)), graph.Component(center, 2), w);
                    clip = new Slot("vec4", new Data("vec4", ShaderGlslArithmetic.From(
                        graph.Select(outside, graph.Constant(new System.Numerics.Vector4(2, 0, 0, 1)), expanded)))) { Written = true };
                }
                varyings.Add((new(ThreeClipOutput, ShaderValueType.Float4, null, function.Identifier.Span), clip));
            }
            var p=math.As<ShaderFloat3>(Numeric(Lookup(transformed).Value,transformed.Span),transformed.Span);
            var n=math.As<ShaderFloat3>(Numeric(Lookup(objectNormal).Value,objectNormal.Span),objectNormal.Span);
            scopeFloors.Pop();Pop();
            return new(p,n){Source=function.Identifier.Span,Varyings=varyings.Select(v=>
                (v.Declaration,v.Slot.Written ? (ShaderValue?)math.ToFloat(v.Slot.Value.Number,v.Declaration.Source).Node : null)).ToArray()};
        }
        internal ShaderComputeOutput[]? PairedOutputs { get; private set; }
        internal ShaderComputeOutput[]? RasterOutputs { get; private set; }

        private Token[]? RasterOutputDeclarations(bool translucent)
        {
            var outputs = unit.Declarations.Where(d => d.Qualifier.Text == "out").ToArray();
            if (outputs.Length <= 1 && !outputs.Any(d => d.OutputLocation is int location && location != 0)) return null;
            var at = outputs[0].Identifier.Span;
            if (translucent)
                throw Error("SHADER_GLSL_RASTER_MRT_TRANSLUCENT", at, "Declare multiple outputs only in an opaque GLSL material.");
            if (outputs.Length > 4)
                throw Error("SHADER_GLSL_RASTER_MRT_COUNT", at, "Declare at most four raster outputs including location zero.");
            if (unit.LegacyFragmentColorSource is { } legacy)
                throw Error("SHADER_GLSL_RASTER_MRT_LEGACY_COLOR", legacy, "Assign the declared location-zero variable in place of gl_FragColor.");
            foreach (var declaration in outputs)
            {
                if (declaration.Type.Text != "vec4")
                    throw Error("SHADER_GLSL_RASTER_MRT_TYPE", declaration.Type.Span, "Declare each raster output as vec4.", declaration.Type.Text);
                if (declaration.OutputLocation is < 0 or > 3)
                    throw Error("SHADER_GLSL_RASTER_MRT_RANGE", declaration.Identifier.Span, "Raster output locations must be in [0,3].", declaration.Identifier.Text);
            }
            var ordered = outputs.OrderBy(d => d.OutputLocation).ToArray();
            if (ordered.GroupBy(d => d.OutputLocation).Any(group => group.Key.HasValue && group.Count() > 1))
                throw Error("SHADER_GLSL_RASTER_MRT_DUPLICATE", at, "Give each raster output a distinct location.");
            if (ordered.Where((d, index) => d.OutputLocation != index).Any())
                throw Error("SHADER_GLSL_RASTER_MRT_GAP", at, "Declare consecutive raster locations starting at zero.");
            if (LitPhysical)
                throw Error("SHADER_GLSL_RASTER_MRT_ENTRY", at, "Use CompileLitMaterial for lit raster MRT.");
            return ordered.Select(d => d.Identifier).ToArray();
        }

        internal ShaderExpr<ShaderFloat4> Run(string module,bool translucent,bool pass,bool lit,int outputLimit)
        {
            translucentMaterial=translucent;
            passEntry=pass;
            litMaterial=lit;
            try
            {
                ValidateFunctions();
                if (lit) BindLitFields(new(module, 1, 1));
                var raster = !post && !pass ? RasterOutputDeclarations(translucent) : null;
                if (unit.FragmentDepthSource is { } depth && !globals.TryAdd("gl_FragDepth", new("float", new Data("float",
                    ShaderGlslArithmetic.From(graph.ReuseInput<ShaderFloat>("fragmentDeviceDepth", ShaderSemantic.None))))))
                    throw Error("SHADER_GLSL_FRAG_DEPTH_ENTRY", depth, "gl_FragDepth is a built-in output; do not bind it.", hint: "Assign gl_FragDepth directly in the material.");
                foreach(var declaration in unit.Declarations)
                {
                    if (declaration.Qualifier.Text == "attribute")
                        throw Error("SHADER_GLSL_ATTRIBUTE_STAGE", declaration.Identifier.Span, "Declare attributes in vertex GLSL and pass values to the fragment with a varying.", declaration.Identifier.Text);
                    if(declaration.Qualifier.Text=="const")
                    {
                        if(!ConstType(declaration.Type.Text))throw TypeError(declaration.Type.Span,"Global const requires a numeric or aggregate type.");
                        if(globals.ContainsKey(declaration.Identifier.Text))throw Error("SHADER_GLSL_SYMBOL",declaration.Identifier.Span,"Duplicate global variable.",declaration.Identifier.Text);
                        if(!ConstantExpression(declaration.Initial!))throw TypeError(declaration.Identifier.Span,"Global const requires a constant expression.");
                        var value=Convert(Evaluate(declaration.Initial!),declaration.Type.Text,declaration.Identifier.Span);
                        globals.Add(declaration.Identifier.Text,new Slot(declaration.Type.Text,value,false));globalConstants.Add(declaration.Identifier.Text);continue;
                    }
                    if (declaration.Qualifier.Text == "private") { DeclarePrivateGlobal(declaration); continue; }
                    if(declaration.Qualifier.Text=="out")
                    {
                        if (lit && raster is null) throw TypeError(declaration.Identifier.Span, "Write the built-in lit material fields instead of declaring a fragment output.", declaration.Identifier.Text);
                        if(post||declaration.Type.Text!="vec4"||globals.ContainsKey(declaration.Identifier.Text))throw TypeError(declaration.Identifier.Span,"Material output must be one unbound vec4.");
                        globals.Add(declaration.Identifier.Text,new("vec4",Zero("vec4",declaration.Identifier.Span)));continue;
                    }
                    if (lit && IsLitField(declaration.Identifier.Text))
                        throw TypeError(declaration.Identifier.Span, "Assign the built-in material field without declaring it again.", declaration.Identifier.Text);
                    if(!globals.TryGetValue(declaration.Identifier.Text,out var bound))throw Unknown(declaration.Identifier,globals.Keys);
                    CheckBoundDeclaration(declaration, bound.Type);
                }
                string entry=post?"mainImage":"main";
                if(!functions.TryGetValue(entry,out var function))throw Error("SHADER_GLSL_SYMBOL",new(module,1,1),"Required entry is missing.",entry,"Define "+entry+" with the documented signature.");
                if(function.Type.Text!="void")throw TypeError(function.Type.Span,"Entry must return void.");
                Token output;
                Token[]? orderedOutputs = null;
                Push();scopeFloors.Push(scopes.Count-1);
                if(post)
                {
                    if(function.Parameters.Length!=2||function.Parameters[0].Qualifier.Text!="out"||function.Parameters[0].Type.Text!="vec4"||function.Parameters[1].Qualifier.Text!="in"||function.Parameters[1].Type.Text!="vec2")throw TypeError(function.Identifier.Span,"mainImage requires out vec4 and in vec2.");
                    output=function.Parameters[0].Identifier;Declare(output,"vec4",Zero("vec4",output.Span));
                    if(!globals.TryGetValue("fragCoord",out var coord)||coord.Type!="vec2")throw Error("SHADER_GLSL_SYMBOL",function.Parameters[1].Identifier.Span,"Bind vec2 fragCoord for mainImage.","fragCoord");
                    var input=function.Parameters[1].Identifier;
                    if(!scopes[^1].TryAdd(input.Text,new Slot("vec2",()=>coord.Value)))throw Error("SHADER_GLSL_SYMBOL",input.Span,"Duplicate local variable.",input.Text);
                }
                else
                {
                    if(function.Parameters.Length!=0)throw TypeError(function.Identifier.Span,"main takes no arguments.");
                    var outputs=unit.Declarations.Where(d=>d.Qualifier.Text=="out").ToArray();
                    if (outputLimit > 1)
                    {
                        var ordered = outputs.OrderBy(value => value.OutputLocation).ToArray();
                        if (ordered.Length < 2 || ordered.Length > outputLimit || ordered.Where((value, index) => value.OutputLocation != index).Any())
                            throw Error("SHADER_GLSL_OUTPUT_LOCATION", function.Identifier.Span, "Numerical MRT needs distinct consecutive output locations.", "MRT",
                                $"Declare 2–{outputLimit} layout(location=n) out vec4 outputs starting at zero.");
                        orderedOutputs = ordered.Select(value => value.Identifier).ToArray();
                        output = orderedOutputs[0];
                    }
                    else if (raster is not null) output = raster[0];
                    else
                    {
                        if (outputs.Length > 1)
                            throw Error(pass ? "SHADER_GLSL_PASS_MRT_ENTRY" : "SHADER_GLSL_RASTER_MRT_UNSUPPORTED", function.Identifier.Span,
                                "Multiple outputs are not supported in this entry.", "MRT", "Use CompilePassOutputs for a two- to four-output numerical Compute pass.");
                        output=outputs.Length==1?outputs[0].Identifier:new Token("gl_FragColor",function.Identifier.Span);
                    }
                    if(outputs.Length==0&&!lit)globals.Add(output.Text,new("vec4",Zero("vec4",output.Span)));
                }
                frames.Push(new("void",null));
                if (ThreeCutoutColor && unit.HasDiscard && raster is null)
                    ExecuteCutoutColor(function.Body);
                else if (ThreeControlFlow && materialFragment && unit.HasDiscard && raster is null)
                    ExecuteCoverage(function.Body);
                else _ = Execute(function.Body, True);
                frames.Pop();
                ShaderExpr<ShaderFloat4> ReadOutput(Token name) =>
                    math.As<ShaderFloat4>(Numeric(Lookup(name).Value, name.Span), name.Span);
                if (raster is not null)
                {
                    if (lit && (globals["materialBaseColor"].Written || globals["materialOpacity"].Written))
                        throw Error("SHADER_GLSL_RASTER_MRT_LIT_COLOR", raster[0].Span, "Write lit base color and opacity through location zero.");
                    RasterOutputs = raster.Select(name => new ShaderComputeOutput(name.Text, ReadOutput(name))).ToArray();
                }
                if (lit)
                {
                    LitSurface = ReadLitFields(function.Identifier.Span, RasterOutputs?[0].Value);
                    return LitSurface.BaseColor;
                }
                var result=Lookup(output).Value;scopeFloors.Pop();Pop();
                var outputValue=math.As<ShaderFloat4>(Numeric(result,output.Span),output.Span);
                if (orderedOutputs is not null)
                    PairedOutputs = [new(output.Text, outputValue), ..orderedOutputs.Skip(1).Select(other =>
                        new ShaderComputeOutput(other.Text, math.As<ShaderFloat4>(Numeric(Lookup(other).Value, other.Span), other.Span)))];
                if(!post&&!translucent&&!pass&&discardSource is null &&
                    !(graph.ThreeAuthoredGlsl && graph.NumericChecks == ShaderNumericChecks.ThreeGpu && RasterOutputs is null))
                {
                    var node=graph.Node(outputValue.NodeId);ShaderNode? alpha=node.Operation switch {
                        ShaderOperation.NumericConstruct when node.Arguments.Length==4=>graph.Node(node.Arguments[3]),
                        ShaderOperation.Compose when node.Arguments.Length==2=>graph.Node(node.Arguments[1]),_=>null};
                    float? known=node.Operation==ShaderOperation.Constant&&node.Values.Length==4?node.Values[3]:alpha?.Operation==ShaderOperation.Constant&&alpha.Values.Length==1?alpha.Values[0]:null;
                    if(known is {} opacity&&opacity!=1f)throw Error("SHADER_GLSL_TYPE",node.Source.Line>0?node.Source:output.Span,"Material output alpha must be one.",opacity.ToString(CultureInfo.InvariantCulture),"Use an opaque vec4 with alpha 1.");
                }
                return outputValue;
            }
            catch(ShaderBuildException error) when(!error.Diagnostic.Code.StartsWith("SHADER_GLSL_",StringComparison.Ordinal))
            {throw new ShaderBuildException(error.Diagnostic with{Source=current,Hint=error.Diagnostic.Hint??"Discard this candidate; inspect the GLSL operation and existing graph budgets."});}
        }

        internal ShaderExpr<ShaderFloat3>? LitNormal { get; init; }

        internal bool LitPhysical { get; init; }

        private bool IsLitField(string name) => name is "materialBaseColor" or "materialOpacity" or
            "materialMetallic" or "materialRoughness" or "materialEmission" or "materialWorldNormal" ||
            LitPhysical && name is "materialClearcoat" or "materialClearcoatRoughness" or "materialClearcoatWorldNormal" or
                "materialAnisotropy" or "materialAnisotropyRotation" or "materialIridescence" or "materialIridescenceIOR" or
                "materialIridescenceThickness" or "materialSpecularColor" or "materialSpecularIntensity" or "materialIOR" or
                "materialSheenColor" or "materialSheenRoughness";

        internal ShaderExpr<ShaderFloat>? ReadFragmentDepth()
        {
            if (unit.FragmentDepthSource is not { } at || !globals.TryGetValue("gl_FragDepth", out var slot)) return null;
            var value = math.As<ShaderFloat>(Numeric(slot.Value, at), at);
            if (graph.Node(value.NodeId) is { Operation: ShaderOperation.Constant, Values: [var depth] } && depth is < 0 or > 1)
                throw Error("SHADER_GLSL_FRAG_DEPTH_RANGE", at, "gl_FragDepth must be finite and in [0,1].", hint: "Supply device depth, not linear or view-space distance.");
            return value;
        }

        private void BindLitFields(ShaderSourceSpan at)
        {
            void Field(string name, string type, Func<Data> value)
            {
                if (!globals.TryAdd(name, new(type, () => functionBody ? throw new FunctionResourceException() : value())))
                    throw Error("SHADER_GLSL_SYMBOL", at, "Lit material field conflicts with a bound input.", name);
            }
            Field("materialBaseColor", "vec3", () => new("vec3", math.Vector([math.Scalar(1, at)], 3, at)));
            Field("materialOpacity", "float", () => new("float", math.Scalar(1, at)));
            Field("materialMetallic", "float", () => Zero("float", at));
            Field("materialRoughness", "float", () => new("float", math.Scalar(1, at)));
            Field("materialEmission", "vec3", () => Zero("vec3", at));
            Field("materialWorldNormal", "vec3", () => new("vec3",
                ShaderGlslArithmetic.From(LitNormal ?? graph.ReuseInput<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal, at))));
            if (!LitPhysical) return;
            void Scalar(string name, float defaultValue)
                => Field(name, "float", () => new("float", math.Scalar(defaultValue, at)));
            Scalar("materialClearcoat", 0);
            Scalar("materialClearcoatRoughness", 0);
            Field("materialClearcoatWorldNormal", "vec3", () => new("vec3",
                ShaderGlslArithmetic.From(graph.ReuseInput<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal, at))));
            Scalar("materialAnisotropy", 0);
            Scalar("materialAnisotropyRotation", 0);
            Scalar("materialIridescence", 0);
            Scalar("materialIridescenceIOR", 1.3f);
            Scalar("materialIridescenceThickness", 400);
            Scalar("materialIOR", 1.5f);
            Scalar("materialSpecularIntensity", 1);
            Field("materialSpecularColor", "vec3", () => new("vec3", math.Vector([math.Scalar(1, at)], 3, at)));
            Scalar("materialSheenRoughness", 1);
            Field("materialSheenColor", "vec3", () => Zero("vec3", at));
        }

        private ShaderMaterialSurface ReadLitFields(ShaderSourceSpan at, ShaderExpr<ShaderFloat4>? rasterColor = null)
        {
            var rgba = rasterColor ?? graph.Compose(
                math.As<ShaderFloat3>(Numeric(globals["materialBaseColor"].Value, at), at),
                math.As<ShaderFloat>(globals["materialOpacity"].Value.Number, at), at);
            var color = graph.Add(rgba, graph.Constant(Vector4.Zero, ShaderSemantic.LinearColor, at), at);
            var normal = math.As<ShaderFloat3>(globals["materialWorldNormal"].Value.Number, at);
            if (graph.Node(normal.NodeId).Semantic != ShaderSemantic.WorldNormal)
                normal = graph.Add(normal, graph.Constant(Vector3.Zero, ShaderSemantic.WorldNormal, at), at);
            var emission = math.As<ShaderFloat3>(Numeric(globals["materialEmission"].Value, at), at);
            emission = graph.Add(emission, graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, at), at);
            return new(color, math.As<ShaderFloat>(globals["materialMetallic"].Value.Number, at),
                math.As<ShaderFloat>(globals["materialRoughness"].Value.Number, at), emission, normal)
            {
                GlslLit = true, GlslPhysical = LitPhysical ? ReadPhysicalFields(at) : null
            };
        }

        private ShaderPhysicalSurface ReadPhysicalFields(ShaderSourceSpan at)
        {
            ShaderGlslArithmetic.Value Value(string name) => Numeric(globals[name].Value, at);
            var coat = math.As<ShaderFloat4>(math.Vector([Value("materialClearcoat"), Value("materialClearcoatRoughness"),
                Value("materialAnisotropy"), Value("materialAnisotropyRotation")], 4, at), at);
            var coatNormal = math.As<ShaderFloat3>(Value("materialClearcoatWorldNormal"), at);
            if (graph.Node(coatNormal.NodeId).Semantic != ShaderSemantic.WorldNormal)
                coatNormal = graph.Add(coatNormal, graph.Constant(Vector3.Zero, ShaderSemantic.WorldNormal, at), at);
            var film = math.As<ShaderFloat4>(math.Vector([Value("materialIridescence"), Value("materialIridescenceIOR"),
                Value("materialIridescenceThickness"), math.Scalar(0, at)], 4, at), at);
            var specular = math.As<ShaderFloat4>(math.Vector([Value("materialSpecularColor"), Value("materialSpecularIntensity")], 4, at), at);
            var sheen = math.As<ShaderFloat4>(math.Vector([Value("materialSheenColor"), Value("materialSheenRoughness")], 4, at), at);
            return new(coat, coatNormal, film, specular, math.As<ShaderFloat>(Value("materialIOR"), at), sheen);
        }

        private readonly Dictionary<int, (string Name, ShaderSourceSpan Source)> discardInputs = [];
        private readonly Dictionary<ShaderSourceSpan, string> discardCalls = [];

        private Data ReadName(Token name)
        {
            var value = Lookup(name).Value;
            if (materialFragment && unit.HasDiscard && value.Number.Node.Builder == graph &&
                graph.Node(value.Number.Node.NodeId).Operation == ShaderOperation.Input)
                discardInputs.TryAdd(value.Number.Node.NodeId, (name.Text, name.Span));
            return value;
        }

        internal ShaderExpr<ShaderFloat>? Coverage()
        {
            if (discardSource is not { } at) return null;
            foreach (var (condition, source) in helperPredicates)
                graph.ValidateGlslDiscardCondition(condition, source, discardInputs, discardCalls, helper: true);
            ShaderExpr<ShaderFloat> coverage;
            if (discarded.Constant is { } always) coverage = graph.Constant(always ? 0f : 1f, at);
            else
            {
                graph.ValidateGlslDiscardCondition(discarded.Expression, at, discardInputs, discardCalls);
                coverage = graph.Select(discarded.Expression, graph.Constant(0f, at), graph.Constant(1f, at), at);
                if (graph.NumericChecks is ShaderNumericChecks.FinalOutput or ShaderNumericChecks.ThreeDiagnostic &&
                    graph.GlslDiscardOperandsFinite(discarded.Expression, at) is { } finite)
                    coverage = graph.Select(finite, coverage, graph.Constant(-1f, at), at);
            }
            if (!litMaterial) return coverage;
            var opacity = math.As<ShaderFloat>(globals["materialOpacity"].Value.Number, at);
            var outsideUnit = graph.Or(graph.Less(opacity, graph.Constant(0f, at), at), graph.Less(graph.Constant(1f, at), opacity, at), at);
            if (graph.NumericChecks is ShaderNumericChecks.FinalOutput or ShaderNumericChecks.ThreeDiagnostic)
                outsideUnit = graph.Or(outsideUnit, graph.Not(graph.GlslFinite(opacity.NodeId, at), at), at);
            return graph.Select(outsideUnit, graph.Constant(-1f, at), coverage, at);
        }

        private bool ConstantExpression(Expression expression)=>expression switch
        {
            Literal=>true,
            Name name=>name.Value.Text is "true" or "false"
                || (FindLocal(name.Value.Text) is { } local ? !local.Mutable : globalConstants.Contains(name.Value.Text)),
            Unary unary when unary.Operator.Text is "+" or "-" or "!" or "~"=>ConstantExpression(unary.Value),
            Binary binary=>ConstantExpression(binary.Left)&&ConstantExpression(binary.Right),
            Conditional conditional=>ConstantExpression(conditional.Condition)&&ConstantExpression(conditional.Yes)&&ConstantExpression(conditional.No),
            Member member=>ConstantExpression(member.Target),
            Subscript subscript=>ConstantExpression(subscript.Target)&&ConstantExpression(subscript.Index),
            Call call when ShaderGlslArithmetic.Builtins.Contains(call.Identifier.Text,StringComparer.Ordinal)
                || MatrixType(call.Identifier.Text) || AggregateType(call.Identifier.Text) || MatrixBuiltin(call.Identifier.Text)
                || ShaderGlslTypedNumeric.GlslType(call.Identifier.Text) is not null
                || ShaderGlslTypedNumeric.FloatBuiltin(call.Identifier.Text)
                || ShaderGlslTypedNumeric.Relation(call.Identifier.Text) is not null
                || call.Identifier.Text is "floatBitsToUint" or "floatBitsToInt" or "uintBitsToFloat" or "intBitsToFloat" or "any" or "all" or "not" or "isnan" or "isinf"
                =>call.Arguments.All(ConstantExpression),
            _=>false
        };

        private Flow Execute(Statement statement,Mask mask)
        {
            current=statement.Span;
            if(statement is Block block){Push();try{return ExecuteSequence(block.Statements,mask);}finally{Pop();}}
            if(statement is Sequence sequence)return ExecuteSequence(sequence.Statements,mask);
            if (statement is Discard cut)
            {
                if (activeCalls.Count != 0 && mask.Constant is null)
                    helperPredicates.Add((mask.Expression, cut.Span));
                discardSource ??= cut.Span;
                discarded = Or(discarded, mask, cut.Span);
                return new(mask, False, False, False);
            }
            if((statement is Variable or Assignment)&&RuntimeTernary(statement) is {} ternary)return Execute(ternary,mask);
            if(statement is Variable variable)
            {
                if (variable.Constant && (variable.Initial is null || !ConstantExpression(variable.Initial)))
                    throw Error("SHADER_GLSL_TYPE", variable.Span, "Local const requires a constant initializer.", variable.Identifier.Text,
                        "Use a literal or a constant expression, or remove const.");
                var initial=variable.Initial is null?Zero(variable.Type.Text,variable.Span):Convert(Evaluate(variable.Initial,mask),variable.Type.Text,variable.Span);
                Declare(variable.Identifier,variable.Type.Text,initial,variable.Constant);return new(mask,False,False,False);
            }
            if(statement is Assignment assignment)
            {
                if((vertexEntry||litMaterial)&&assignment.Operator.Text=="="&&assignment.Target is Name&&mask.Constant==true)
                {var assigned=Evaluate(assignment.Value,mask);WriteTarget(assignment.Target,assigned,mask,assignment.Span);return new(mask,False,False,False);}
                Data old=ReadTarget(assignment.Target);Data value=Evaluate(assignment.Value,mask);
                if (assignment.Operator.Text != "=")
                {
                    string operation = assignment.Operator.Text switch { "++" => "+", "--" => "-", var compound => compound[..^1] };
                    if (assignment.Operator.Text is "++" or "--" && ShaderGlslTypedNumeric.Integer(old.Number.Type))
                        value = LiteralBits(ShaderGlslTypedNumeric.Scalar(old.Number.Type), 1, assignment.Span);
                    value = NumericBinary(operation, old, value, assignment.Span);
                }
                WriteTarget(assignment.Target,value,mask,assignment.Span);return new(mask,False,False,False);
            }
            if(statement is ExpressionStatement expression){_ = Evaluate(expression.Value,mask);return new(mask,False,False,False);}
            if(statement is If branch)
            {
                if (WantsRuntimeBranch(branch))
                {
                    if (KeepLegacyControl || forceUnrollForTest) return ExecuteRuntimeLoop(branch, mask);
                    if (TryRuntimeRegion(branch, mask, out var runtime)) return runtime;
                    eagerControlDepth++;
                    try { return ExecuteEagerBranch(branch, mask); }
                    finally { eagerControlDepth--; }
                }
                return ExecuteEagerBranch(branch, mask, report: materialFragment || post || passEntry);
            }
            if(statement is For loop)return ExecuteFor(loop,mask);
            if(statement is While runtimeLoop)return ExecuteRequiredRuntimeLoop(runtimeLoop,mask);
            if(statement is Jump jump)
            {
                if(jump.Keyword.Text is "break" or "continue")
                {if(loopDepth==0)throw Error("SHADER_GLSL_SYNTAX",jump.Span,"Loop control outside a loop.",jump.Keyword.Text);return jump.Keyword.Text=="break"?new(False,mask,False,False):new(False,False,mask,False);}
                var frame=frames.Peek();if(frame.Type=="void"&&jump.Value is not null||frame.Type!="void"&&jump.Value is null)throw TypeError(jump.Span,"Return value does not match function type.");
                if(jump.Value is not null){var value=Convert(Evaluate(jump.Value,mask),frame.Type,jump.Span);frame.Result=Choose(mask,value,frame.Result!,jump.Span);}
                return new(False,False,False,mask);
            }
            throw Error("SHADER_GLSL_SYNTAX",statement.Span,"Unknown statement.");
        }

        private Flow ExecuteEagerBranch(If branch, Mask mask, bool report = false)
        {
                Mask condition=Condition(Evaluate(branch.Condition,mask),branch.Condition.Span);
                if (report && mask.Constant != false && condition.Constant is null && eagerBranchSites.Add(branch.Span))
                {
                    if (PreferRuntimeBranches && loopDepth != 0 && eagerControlDepth == 0)
                        NoteEagerControl(branch, "the branch exits a statically expanded loop",
                            "Use a runtime loop, or move the break, continue or return outside the branch.");
                    else
                        diagnostics.Add(new("SHADER_GLSL_CONTROL_EAGER", "info", "GLSL control keeps eager evaluation.",
                            Source: branch.Span, Actual: eagerControlDepth != 0 ? "inside an eager fallback" :
                                loopDepth != 0 ? "inside a statically expanded loop" : "the default branch heuristic kept a select"));
                }
                var yes=Execute(branch.Yes,And(mask,condition,branch.Span));var no=branch.No is null?new Flow(And(mask,Not(condition,branch.Span),branch.Span),False,False,False):Execute(branch.No,And(mask,Not(condition,branch.Span),branch.Span));
                return new(Or(yes.Normal,no.Normal,branch.Span),Or(yes.Break,no.Break,branch.Span),Or(yes.Continue,no.Continue,branch.Span),Or(yes.Return,no.Return,branch.Span));
        }
        private Flow ExecuteSequence(Statement[] statements,Mask mask, int cutoutBoundary = -1, int coverageBoundary = -1)
        {
            var result=new Flow(mask,False,False,False);
            for (int i = 0; i < statements.Length; i++)
            {
                var statement = statements[i];
                if (i == cutoutBoundary)
                    BeginCutoutColorTail(new Sequence(new Token("", statement.Span), statements[i..]));
                if (i == coverageBoundary) coverageTail = true;
                if (!KeepLegacyControl && !forceUnrollForTest && statement is If && i + 1 < statements.Length && ContainsReturn(statement) &&
                    loopDepth == 0 && eagerControlDepth == 0 &&
                    (ThreeControlFlow || PreferRuntimeBranches || ControlCost(statement) >= BranchOperationThreshold ||
                        statements.Skip(i + 1).Sum(ControlCost) >= BranchOperationThreshold))
                {
                    var tail = new Sequence(new Token("", statement.Span), statements[i..]);
                    if (TryRuntimeRegion(tail, result.Normal, out var runtime))
                        return new(runtime.Normal, result.Break, result.Continue, Or(result.Return, runtime.Return, statement.Span));
                }
                var next = Execute(statement, result.Normal);
                result = new(next.Normal, Or(result.Break, next.Break, statement.Span),
                    Or(result.Continue, next.Continue, statement.Span), Or(result.Return, next.Return, statement.Span));
            }
            return result;
        }
        private static int ConstantInteger(Expression expression)
        {
            checked
            {
                return expression switch {
                    Literal literal when int.TryParse(literal.Value.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)=>n,
                    Unary {Operator.Text:"-"} unary=>-ConstantInteger(unary.Value),
                    Unary {Operator.Text:"+"} unary=>ConstantInteger(unary.Value),
                    Binary {Operator.Text:"+"} binary=>ConstantInteger(binary.Left)+ConstantInteger(binary.Right),
                    Binary {Operator.Text:"-"} binary=>ConstantInteger(binary.Left)-ConstantInteger(binary.Right),
                    Binary {Operator.Text:"*"} binary=>ConstantInteger(binary.Left)*ConstantInteger(binary.Right),
                    Binary {Operator.Text:"/"} binary=>ConstantInteger(binary.Left)/ConstantInteger(binary.Right),
                    _=>throw new InvalidOperationException("not a constant integer")};
            }
        }
        private Flow ExecuteFor(For loop,Mask mask)
        {
            if (runtimeConstructionDepth != 0 || NeedsRuntime(loop, loopDepth)) return ExecuteRequiredRuntimeLoop(loop, mask);
            if (!LegacyBounds(loop, out var initial, out int start, out int end)) return ExecuteRequiredRuntimeLoop(loop, mask);
            long count = Math.Max(0L, (long)end - start);
            if (!KeepLegacyControl && !forceUnrollForTest && eagerControlDepth == 0 && loopDepth == 0 &&
                TryThreeFixedSampleLoop(loop, initial.Identifier.Text, count, mask, out var compact)) return compact;
            if (!KeepLegacyControl && !forceUnrollForTest && eagerControlDepth == 0 && loopDepth == 0 &&
                (ContainsLoopExit(loop.Body) || ContainsReturn(loop.Body)) &&
                TryRuntimeRegion(loop, mask, out var runtime)) return runtime;
            loopDepth++;
            try
            {
                int loopStart=graph.NodeCount; bool wasFolded=false; string reason=libraryBody?"SDK library bounded loop":!post?"Material stage":forceUnrollForTest?"forced unrolling for test":count==0?"zero iterations":start < -16777216 || end > 16777216?"bounds outside exact float range":"unsupported carried state";
                Push();try
                {
                    Declare(initial.Identifier,"int",new("int",math.Integer(start)));var index=Lookup(initial.Identifier);
                    if(post && !forceUnrollForTest && !libraryBody && count>0 && start>=-16777216 && end<=16777216 && TryFold(loop,index,start,(int)count,mask,out var folded,out reason)){wasFolded=true;return folded;}
                    diagnostics.Add(new("SHADER_GLSL_LOOP_UNROLLED","info","Loop is expanded into ordinary typed nodes: "+reason+".",Source:loop.Span,Actual:count.ToString(CultureInfo.InvariantCulture)));
                    Mask running=mask,broken=False,returned=False;
                    for(int n=0;n<count;n++)
                    {
                        index.Value=new("int",math.Integer(checked(start+n)));
                        var body=Execute(loop.Body,running);broken=Or(broken,body.Break,loop.Span);returned=Or(returned,body.Return,loop.Span);running=Or(body.Normal,body.Continue,loop.Span);
                    }
                    return new(Or(running,broken,loop.Span),False,False,returned);
                }finally{Pop();loopCosts.Add((loop.Span,(int)count,wasFolded,wasFolded?"folded":reason,graph.NodeCount-loopStart));}
            }finally{loopDepth--;}
        }
        private bool TryFold(For loop,Slot index,int start,int count,Mask mask,out Flow flow,out string reason)
        {
            flow=default;reason="unsupported carried state";var written=new List<Slot>();bool eligible=true, control=false, returning=false,nested=false;
            var scannedFunctions=new HashSet<string>(StringComparer.Ordinal);
            bool CheckExpression(Expression expression)
            {
                switch(expression)
                {
                    case Call call:
                        if(!call.Arguments.All(CheckExpression))return false;
                        if(functions.TryGetValue(call.Identifier.Text,out var function)&&scannedFunctions.Add(call.Identifier.Text))
                        {
                            if (function.Parameters.Any(p => p.Qualifier.Text != "in")) return false;
                            Scan(function.Body,new HashSet<string>(function.Parameters.Select(p=>p.Identifier.Text),StringComparer.Ordinal),true);
                        }
                        return eligible;
                    case Postfix:
                    case Unary { Operator.Text: "++" or "--" }: return false;
                    case Unary unary:return CheckExpression(unary.Value);
                    case Binary binary:return CheckExpression(binary.Left)&&CheckExpression(binary.Right);
                    case Conditional ternary:return CheckExpression(ternary.Condition)&&CheckExpression(ternary.Yes)&&CheckExpression(ternary.No);
                    case Member member:return CheckExpression(member.Target);
                    case Subscript:return false;
                    default:return true;
                }
            }
            void Scan(Statement statement,HashSet<string> locals,bool inFunction)
            {
                switch(statement)
                {
                    case Block block:
                        var blockLocals=new HashSet<string>(locals,StringComparer.Ordinal);foreach(var child in block.Statements)Scan(child,blockLocals,inFunction);break;
                    case Sequence sequence:foreach(var child in sequence.Statements)Scan(child,locals,inFunction);break;
                    case Variable variable:
                        if(variable.Initial is not null&&!CheckExpression(variable.Initial))eligible=false;
                        locals.Add(variable.Identifier.Text);break;
                    case Assignment assignment:
                        if(!CheckExpression(assignment.Value))eligible=false;
                        var target=assignment.Target switch {Name n=>n.Value.Text,Member {Target:Name n}=>n.Value.Text,_=>null};
                        if(target is null){eligible=false;break;}
                        if(locals.Contains(target))break;
                        Slot slot;
                        if(inFunction){if(!globals.TryGetValue(target,out slot!)){eligible=false;break;}}
                        else {try{slot=Lookup(new(target,assignment.Span));}catch(ShaderBuildException){eligible=false;break;}}
                        if(ReferenceEquals(slot,index)||!slot.Mutable||slot.Type is not("float" or "vec2" or "vec3" or "vec4" or "bool")){eligible=false;break;}
                        if(!written.Contains(slot))written.Add(slot);break;
                    case If branch:
                        if(!CheckExpression(branch.Condition))eligible=false;
                        Scan(branch.Yes,new(locals,StringComparer.Ordinal),inFunction);if(branch.No is not null)Scan(branch.No,new(locals,StringComparer.Ordinal),inFunction);break;
                    case Jump jump:
                        if(jump.Value is not null&&!CheckExpression(jump.Value))eligible=false;
                        if(jump.Keyword.Text=="return"){if(!inFunction){returning=true;control=true;}}else if(inFunction)eligible=false;else control=true;break;
                    case ExpressionStatement expression:if(!CheckExpression(expression.Value))eligible=false;break;
                    case For or While:eligible=false;nested=true;break;
                    default:eligible=false;break;
                }
            }
            Scan(loop.Body,new(StringComparer.Ordinal),false);
            Frame frame=frames.Peek();Data? previousReturn=frame.Result;
            int WidthOf(string type)=>type=="bool"||type=="float"?1:type is "vec2" or "vec3" or "vec4"?type[^1]-'0':0;
            int stateWidth=written.Sum(slot=>WidthOf(slot.Type));int returnWidth=returning&&frame.Type!="void"?WidthOf(frame.Type):0;
            int aliveIndex=stateWidth+returnWidth,returnedIndex=aliveIndex+(control?1:0);
            int width=stateWidth+returnWidth+(control?1:0)+(returning?1:0);
            if(nested)reason="nested loop";
            else if(width>4)reason=$"carried state width {width} floats exceeds 4";
            else if(eligible && width==0)reason="no carried state";
            else if(returning && frame.Type!="void" && returnWidth==0)reason="unsupported return type";
            if(!eligible||width is <1 or >4||returning&&frame.Type!="void"&&returnWidth==0)return false;
            var before=written.Select(s=>s.Value).ToArray();var originalIndex=index.Value;
            void AddData(List<ShaderGlslArithmetic.Value> values,Data data,ShaderSourceSpan at)
            {
                if(data.Type=="bool")values.Add(math.Select(data.Number,math.Scalar(1,at),math.Scalar(0,at),at));
                else {var value=Numeric(data,at);for(int i=0;i<math.Width(value);i++)values.Add(math.Component(value,i,at));}
            }
            ShaderGlslArithmetic.Value Pack(Mask alive,Mask returned,ShaderSourceSpan at)
            {
                var values=new List<ShaderGlslArithmetic.Value>();foreach(var slot in written)AddData(values,slot.Value,at);
                if(returnWidth>0)AddData(values,frame.Result!,at);
                void Flag(Mask flag)=>values.Add(flag.Constant is {} c?math.Scalar(c?1:0,at):math.Select(ShaderGlslArithmetic.From(flag.Expression),math.Scalar(1,at),math.Scalar(0,at),at));
                if(control)Flag(alive);if(returning)Flag(returned);return math.Vector(values,width,at);
            }
            Data Extract(string type,ShaderGlslArithmetic.Value packed,ref int cursor,ShaderSourceSpan at)
            {
                int n=WidthOf(type);var components=Enumerable.Range(cursor,n).Select(i=>math.Component(packed,i,at)).ToArray();cursor+=n;
                return type=="bool"?new("bool",math.Binary(">",components[0],math.Scalar(.5f,at),at)):new(type,math.Vector(components,n,at));
            }
            void Unpack(ShaderGlslArithmetic.Value packed,ShaderSourceSpan at)
            {
                int cursor=0;foreach(var slot in written)slot.Value=Extract(slot.Type,packed,ref cursor,at);
                if(returnWidth>0)frame.Result=Extract(frame.Type,packed,ref cursor,at);
            }
            Mask FlagAt(ShaderGlslArithmetic.Value packed,int at,ShaderSourceSpan source)
                =>Condition(new("bool",math.Binary(">",math.Component(packed,at,source),math.Scalar(.5f,source),source)),source);
            var seed=Pack(True,False,loop.Span);
            ShaderGlslArithmetic.Value Step(ShaderExpr<ShaderFloat> i,ShaderGlslArithmetic.Value accumulator)
            {
                Unpack(accumulator,loop.Span);Mask alive=control?FlagAt(accumulator,aliveIndex,loop.Span):True;
                Mask returned=returning?FlagAt(accumulator,returnedIndex,loop.Span):False;
                index.Value=new("int",ShaderGlslArithmetic.From(graph.Add(i,graph.Constant((float)start,loop.Span),loop.Span)));
                try {var body=Execute(loop.Body,alive);return Pack(Or(body.Normal,body.Continue,loop.Span),Or(returned,body.Return,loop.Span),loop.Span);}
                finally{for(int n=0;n<written.Count;n++)written[n].Value=before[n];index.Value=originalIndex;frame.Result=previousReturn;}
            }
            ShaderGlslArithmetic.Value result=width switch {
                1=>ShaderGlslArithmetic.From(graph.FoldRange(count,math.As<ShaderFloat>(seed,loop.Span),(i,a)=>math.As<ShaderFloat>(Step(i,ShaderGlslArithmetic.From(a)),loop.Span),loop.Span)),
                2=>ShaderGlslArithmetic.From(graph.FoldRange(count,math.As<ShaderFloat2>(seed,loop.Span),(i,a)=>math.As<ShaderFloat2>(Step(i,ShaderGlslArithmetic.From(a)),loop.Span),loop.Span)),
                3=>ShaderGlslArithmetic.From(graph.FoldRange(count,math.As<ShaderFloat3>(seed,loop.Span),(i,a)=>math.As<ShaderFloat3>(Step(i,ShaderGlslArithmetic.From(a)),loop.Span),loop.Span)),
                4=>ShaderGlslArithmetic.From(graph.FoldRange(count,math.As<ShaderFloat4>(seed,loop.Span),(i,a)=>math.As<ShaderFloat4>(Step(i,ShaderGlslArithmetic.From(a)),loop.Span),loop.Span)),
                _=>throw TypeError(loop.Span,"Fold state is empty.")};
            Unpack(result,loop.Span);for(int n=0;n<written.Count;n++)written[n].Value=Choose(mask,written[n].Value,before[n],loop.Span);
            if(returnWidth>0)frame.Result=Choose(mask,frame.Result!,previousReturn!,loop.Span);
            Mask didReturn=returning?And(mask,FlagAt(result,returnedIndex,loop.Span),loop.Span):False;
            diagnostics.Add(new("SHADER_GLSL_LOOP_FOLD","info","Loop uses FoldRange with a numerical carried state.",Source:loop.Span,Actual:count.ToString(CultureInfo.InvariantCulture)));
            flow=new(And(mask,Not(didReturn,loop.Span),loop.Span),False,False,didReturn);return true;

        }

        private Data ReadTarget(Expression expression) => expression switch {
            Name name=>Lookup(name.Value).Value,
            Member or Subscript=>Evaluate(expression),
            _=>throw TypeError(expression.Span,"Assignment requires a variable or its swizzle.")};
        private void WriteTarget(Expression expression,Data value,Mask mask,ShaderSourceSpan at)
        {
            string? field = expression switch
            {
                Name fieldName => fieldName.Value.Text,
                Member { Target: Name target } => target.Value.Text,
                _ => null
            };
            if (litMaterial && field is not null && IsLitField(field))
            {
                if (functionBody) throw new FunctionResourceException();
                if (frames.Count > 1) throw TypeError(at, "Assign lit material fields in main.", field);
            }
            if(expression is Name name)
            {
                var slot=Lookup(name.Value);if(!slot.Mutable)throw TypeError(at,"Bound inputs are read-only.",name.Value.Text);value=Convert(value,slot.Type,at);
                if ((vertexEntry || litMaterial) && mask.Constant == true) slot.Value = value;
                else
                {
                    var previous = slot.Value;
                    if (litMaterial && name.Value.Text == "materialWorldNormal")
                    {
                        value = value with { Number = Numeric(value, at) };
                        previous = previous with { Number = Numeric(previous, at) };
                    }
                    slot.Value = Choose(mask, value, previous, at);
                }
                slot.Written|=mask.Constant!=false;return;
            }
            if (expression is Subscript subscript)
            {
                if (MayWrite(subscript.Index))
                    throw Error("SHADER_GLSL_TYPE", subscript.Span, "An indexed assignment must not change its own index.", "indexed assignment", "Evaluate the index into a separate local before writing.");
                var parent = ReadTarget(subscript.Target);
                WriteTarget(subscript.Target, WriteIndexed(parent, Evaluate(subscript.Index), value, at), mask, at);
                return;
            }
            if (expression is Member aggregateMember && TryField(ReadTarget(aggregateMember.Target), aggregateMember.Identifier, out var fieldOwner, out int fieldIndex))
            {
                var parts = (Data[])fieldOwner.Columns!.Clone();
                parts[fieldIndex] = Convert(value, parts[fieldIndex].Type, at);
                WriteTarget(aggregateMember.Target, fieldOwner with { Columns = parts }, mask, at);
                return;
            }
            if(expression is Member {Target:Name name2} member)
            {
                var slot=Lookup(name2.Value);if(!slot.Mutable)throw TypeError(at,"Bound inputs are read-only.",name2.Value.Text);var original=Numeric(slot.Value,at);string letters=member.Identifier.Text;
                string[] alphabets=["xyzw","rgba","stpq"];string? alphabet=alphabets.FirstOrDefault(x=>letters.All(x.Contains));
                if(alphabet is null||letters.Length is <1 or >4||letters.Distinct().Count()!=letters.Length)throw TypeError(at,"Assignment swizzle has invalid or repeated components.",letters);
                var replacement=Numeric(value,at);if(math.Width(replacement)!=letters.Length)throw TypeError(at,"Swizzle assignment width differs.");
                if (Typed(slot.Value))
                {
                    var scalar = ShaderGlslTypedNumeric.Scalar(original.Type);
                    int width = math.Width(original);
                    if (letters.Any(letter => alphabet.IndexOf(letter) >= width) || replacement.Type != ShaderGlslTypedNumeric.Vector(scalar, letters.Length))
                        throw Error("SHADER_GLSL_TYPE", at, "Typed swizzle assignment must match the component type and stay within the vector.", letters,
                            "Use a distinct swizzle of the correct width and an explicit conversion if needed.");
                    var componentsTyped = new Data[width];
                    for (int i = 0; i < width; i++)
                    {
                        int j = letters.IndexOf(alphabet[i]);
                        componentsTyped[i] = j < 0 ? TypedComponents(slot.Value, "xyzw"[i].ToString(), at)
                            : letters.Length == 1 ? value : TypedComponents(value, "xyzw"[j].ToString(), at);
                    }
                    slot.Value = Choose(mask, TypedConstructor(original.Type, componentsTyped, at), slot.Value, at);
                    slot.Written |= mask.Constant != false;
                    return;
                }
                var components=new List<ShaderGlslArithmetic.Value>();
                for(int i=0;i<math.Width(original);i++) {int j=letters.IndexOf(alphabet[i]);components.Add(j>=0?math.Component(replacement,j,at):math.Component(original,i,at));}
                slot.Value=Choose(mask,new(slot.Type,math.Vector(components,math.Width(original),at)),slot.Value,at);slot.Written|=mask.Constant!=false;return;
            }
            throw TypeError(at,"Assignment requires a variable or its swizzle.");
        }
        private ShaderGlslArithmetic.Value Numeric(Data value,ShaderSourceSpan at)
        {
            if(value.Columns is not null||value.Resource is not null||value.Cube is not null)throw TypeError(at,"A numeric value is required.",value.Type);
            var n=value.Number;if(n.Integer is not null)return n;
            var node=graph.Node(n.Node.NodeId);if(node.Semantic==ShaderSemantic.None)return n;
            // The fixed typed identity is an explicit semantic boundary for GLSL's unlabelled numerical values;
            // it is not generated from GLSL source and the original typed parameter/resource remains owned.
            string function="glslNumeric"+node.Type+node.Semantic;
            graph.EnsureNative(new(function,node.Type,ShaderSemantic.None,[new("value",node.Type,node.Semantic)],"value",[ShaderStage.Compute,ShaderStage.Fragment],["float32"]));
            return node.Type switch {
                ShaderValueType.Float=>ShaderGlslArithmetic.From(graph.Call<ShaderFloat>(function,at,n.Node)),
                ShaderValueType.Float2=>ShaderGlslArithmetic.From(graph.Call<ShaderFloat2>(function,at,n.Node)),
                ShaderValueType.Float3=>ShaderGlslArithmetic.From(graph.Call<ShaderFloat3>(function,at,n.Node)),
                ShaderValueType.Float4=>ShaderGlslArithmetic.From(graph.Call<ShaderFloat4>(function,at,n.Node)),
                _=>throw TypeError(at,"Unsupported semantic input.")};
        }
        private Data NumericBinary(string op,Data left,Data right,ShaderSourceSpan at)
        {
            if(MatrixType(left.Type)||MatrixType(right.Type))return MatrixBinary(op,left,right,at);
            if(left.Columns is not null||right.Columns is not null)throw TypeError(at,"Aggregate arithmetic requires a matrix or indexed components.",op);
            if (op is "%" or "&" or "|" or "^" or "<<" or ">>"
                || ShaderGlslTypedNumeric.Integer(left.Number.Type) || ShaderGlslTypedNumeric.Integer(right.Number.Type))
                return TypedBinary(op, left, right, at);
            if(left.Type=="int"&&right.Type=="int"&&left.Number.Integer is {} a&&right.Number.Integer is {} b)
            {
                if(op is "+" or "-" or "*" or "/")return new("int",math.Integer(op switch {"+"=>checked(a+b),"-"=>checked(a-b),"*"=>checked(a*b),_=>a/b}));
            }
            if(left.Type=="int"&&left.Number.Integer is null || right.Type=="int"&&right.Number.Integer is null)throw TypeError(at,"Convert a loop index explicitly with float(i) before arithmetic.");
            var result=math.Binary(op,Numeric(left,at),Numeric(right,at),at);
            return new(result.Type switch {ShaderValueType.Float=>"float",ShaderValueType.Float2=>"vec2",ShaderValueType.Float3=>"vec3",ShaderValueType.Float4=>"vec4",ShaderValueType.Bool=>"bool",_=>throw TypeError(at,"Unsupported result type.")},result);
        }
        private Data MatrixBinary(string op,Data left,Data right,ShaderSourceSpan at)
        {
            bool leftMatrix = MatrixType(left.Type), rightMatrix = MatrixType(right.Type);
            if (op is not ("+" or "-" or "*" or "/"))
                throw TypeError(at,"Matrices support +, -, * and /.",op);
            if (leftMatrix && rightMatrix)
            {
                if (left.Type != right.Type) throw TypeError(at,"Matrix dimensions differ.",left.Type+" / "+right.Type);
                // Only * is a matrix product. Other arithmetic pairs corresponding columns.
                return new(left.Type, default, right.Columns!.Select((column, i) => op == "*"
                    ? MatrixBinary("*", left, column, at)
                    : NumericBinary(op, left.Columns![i], column, at)).ToArray());
            }
            var matrix = leftMatrix ? left : right;
            var vector = leftMatrix ? right : left;
            if (vector.Type == "float")
                return new(matrix.Type, default, matrix.Columns!.Select(column => leftMatrix
                    ? NumericBinary(op, column, vector, at)
                    : NumericBinary(op, vector, column, at)).ToArray());
            int width = matrix.Columns!.Length;
            if (op != "*" || vector.Type != "vec" + width)
                throw TypeError(at,$"Expected a float, {matrix.Type}, or vec{width} for multiplication.",left.Type+" "+op+" "+right.Type);
            var v=Numeric(vector,at);if(math.Width(v)!=width)throw TypeError(at,"Matrix and vector dimensions differ.");
            if (graph.NumericChecks == ShaderNumericChecks.ThreeGpu && ShaderTypes.Numeric(v.Type))
            {
                var columns = matrix.Columns.Select(column => Numeric(column, at)).ToArray();
                if (columns.Append(v).All(value => graph.Node(value.Node.NodeId).Semantic == ShaderSemantic.None))
                    return new("vec" + width, graph.GlslNumeric(left.Columns is not null ? "matrixTimesVector" : "vectorTimesMatrix",
                        v.Type, at, [v, .. columns]));
            }
            var elements=new List<ShaderGlslArithmetic.Value>();
            for(int row=0;row<width;row++)
            {
                ShaderGlslArithmetic.Value sum=math.Scalar(0,at);
                for(int col=0;col<width;col++)
                {
                    int c=left.Columns is not null?col:row;int r=left.Columns is not null?row:col;
                    var element=math.Component(Numeric(matrix.Columns[c],at),r,at);
                    sum=math.Binary("+",sum,math.Binary("*",element,math.Component(v,col,at),at),at);
                }
                elements.Add(sum);
            }
            return new("vec"+width,math.Vector(elements,width,at));
        }
        private Data SampleCube(Call call, string operation, ShaderSourceSpan at)
        {
            if (!materialFragment)
                throw Error("SHADER_GLSL_CUBE_STAGE", at, "samplerCube is supported in material fragments only.", operation);
            if (operation is not ("texture" or "textureCube" or "textureLod"))
                throw Error("SHADER_GLSL_CUBE_OPERATION", at, "Use texture(samplerCube, vec3) or textureLod(samplerCube, vec3, float).", operation);
            bool explicitLod = operation == "textureLod";
            if (call.Arguments.Length != (explicitLod ? 3 : 2))
                throw TypeError(at, "Cube sampling argument count differs.", operation);
            var cube = Evaluate(call.Arguments[0]).Cube
                ?? throw TypeError(at, "Cube sampling requires a bound samplerCube.");
            var footprint = PreparedFootprint(call);
            var numeric = Numeric(footprint?.Coordinate ?? Evaluate(call.Arguments[1]), at);
            var direction = math.As<ShaderFloat3>(numeric, at);
            if (graph.Node(direction.NodeId).Semantic is not (ShaderSemantic.WorldDirection or ShaderSemantic.WorldNormal))
            {
                var components = math.Vector(Enumerable.Range(0, 3).Select(i => math.Component(numeric, i, at)), 3, at);
                direction = graph.Add(math.As<ShaderFloat3>(components, at), graph.Constant(Vector3.Zero, ShaderSemantic.WorldDirection, at), at);
            }
            var sample = explicitLod
                ? graph.SampleCube(cube, direction, math.As<ShaderFloat>(Numeric(Evaluate(call.Arguments[2]), at), at), at)
                : footprint is null ? graph.SampleCubeImplicit(cube, direction, at)
                    : graph.SampleCubeWithFootprint(cube, direction, math.As<ShaderFloat3>(footprint.Dx, at), math.As<ShaderFloat3>(footprint.Dy, at), at);
            return new("vec4", ShaderGlslArithmetic.From(sample));
        }

        private ShaderSampled2D? Sampler(Call call)
        {
            var argument=call.Arguments[0];
            if (!vertexEntry)
            {
                if (materialFragment && unit.HasDiscard && argument is Name input)
                    discardCalls.TryAdd(call.Span, $"{call.Identifier.Text}({input.Value.Text})");
                return Evaluate(argument).Resource;
            }
            var name=argument as Name;
            if(name is not null&&VertexSceneInput(name.Value.Text))
                throw VertexResourceError(call.Span,name.Value.Text);
            ShaderSampled2D? resource;
            try { resource=Evaluate(argument).Resource; }
            catch(ShaderBuildException error) when(error.Diagnostic.Code=="SHADER_GLSL_SYMBOL")
            {
                throw VertexResourceError(call.Span,name?.Value.Text??call.Identifier.Text);
            }
            if (resource is { ThreeTarget: true, Binding.Kind: "texture2D" })
                throw Error("SHADER_GLSL_VERTEX_RESOURCE", call.Span,
                    "A vertex shader cannot sample a raster render target or its DepthTexture. Pass the lookup position as a varying and sample the target in the fragment shader.",
                    name?.Value.Text ?? call.Identifier.Text);
            if(resource?.Binding.Kind!="storageBuffer")
                throw VertexResourceError(call.Span,name?.Value.Text??call.Identifier.Text);
            return resource;
        }

        private Data Evaluate(Expression expression)
        {
            current=expression.Span;
            switch(expression)
            {
                case Literal literal:
                    string text=literal.Value.Text;
                    if (IsBitLiteral(text))
                    {
                        if (!TryBitLiteral(text, out uint bits)) throw TypeError(literal.Span, "Integer literal must fit in 32 bits.", text);
                        var type = text.EndsWith('u') || text.EndsWith('U') || bits > int.MaxValue ? ShaderValueType.UInt : ShaderValueType.Int;
                        return LiteralBits(type, bits, literal.Span);
                    }
                    if(int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int integer))return new("int",math.Integer(integer));
                    if(!float.TryParse(text.TrimEnd('f','F'),NumberStyles.Float,CultureInfo.InvariantCulture,out float scalar)||!float.IsFinite(scalar))throw TypeError(literal.Span,"Literal must be finite.",text);
                    return new("float",math.Scalar(scalar,literal.Span));
                case Name {Value.Text:"true"} constant:return new("bool",math.Boolean(true,constant.Span));
                case Name {Value.Text:"false"} constant:return new("bool",math.Boolean(false,constant.Span));
                case Name name when name.Value.Text is "engineLoopLimitReached" && FindLocal(name.Value.Text) is null && !globals.ContainsKey(name.Value.Text):
                    return new("bool",Control("exhausted",name.Span));
                case Name name:return ReadName(name.Value);
                case Subscript subscript: return ReadIndexed(Evaluate(subscript.Target), Evaluate(subscript.Index), subscript.Span);
                case Member member:
                    var value = Evaluate(member.Target);
                    if (TryField(value, member.Identifier, out _, out int fieldIndex)) return value.Columns![fieldIndex];
                    if (Typed(value)) return TypedComponents(value, member.Identifier.Text, member.Span);
                    var target=Numeric(value,member.Span);var swizzle=math.Swizzle(target,member.Identifier.Text,member.Span);
                    return new(member.Identifier.Text.Length==1?"float":"vec"+member.Identifier.Text.Length,swizzle);
                case Unary unary:
                    if(unary.Operator.Text is "++" or "--")return Increment(unary.Operator, unary.Value, postfix:false);
                    var operand = Evaluate(unary.Value);
                    if (unary.Operator.Text == "~")
                    {
                        operand = TypedInteger(operand, unary.Span);
                        return TypedExpression("~", operand.Number.Type, unary.Span, operand);
                    }
                    if (Typed(operand) && unary.Operator.Text == "+") return operand;
                    if (ShaderGlslTypedNumeric.Integer(operand.Number.Type) && unary.Operator.Text == "-")
                        return TypedExpression("negate", operand.Number.Type, unary.Span, operand);
                    return new(operand.Type,math.Unary(unary.Operator.Text,Numeric(operand,unary.Span),unary.Span));
                case Postfix postfix: return Increment(postfix.Operator, postfix.Value, postfix:true);
                case Binary { Operator.Text: "*" } product when graph.NumericChecks == ShaderNumericChecks.ThreeGpu &&
                    (ThreeWorldWidth(product.Left, product.Right) != 0 || product.Left is Binary { Operator.Text: "*" } ||
                     product.Right is Binary { Operator.Text: "*" } rhs && ThreeWorldWidth(product.Left, rhs.Left) != 0):
                    return EvaluateThreeProduct(product);
                case Binary binary:
                    var left = Evaluate(binary.Left);
                    if (expressionEffects && binary.Operator.Text is "&&" or "||" && MayWrite(binary.Right))
                    {
                        var leftCondition = Condition(left, binary.Left.Span);
                        var runRight = binary.Operator.Text == "&&" ? leftCondition : Not(leftCondition, binary.Span);
                        return NumericBinary(binary.Operator.Text, left,
                            Evaluate(binary.Right, And(expressionMask, runRight, binary.Span)), binary.Span);
                    }
                    return NumericBinary(binary.Operator.Text,left,Evaluate(binary.Right),binary.Span);
                case Conditional conditional:
                    var condition=Condition(Evaluate(conditional.Condition),conditional.Span);
                    if (ThreeControlFlow && TryRuntimeConditional(conditional, condition, out var result)) return result;
                    var yes = expressionEffects && MayWrite(conditional.Yes)
                        ? Evaluate(conditional.Yes, And(expressionMask, condition, conditional.Span))
                        : Evaluate(conditional.Yes);
                    var no = expressionEffects && MayWrite(conditional.No)
                        ? Evaluate(conditional.No, And(expressionMask, Not(condition, conditional.Span), conditional.Span))
                        : Evaluate(conditional.No);
                    return Choose(condition,yes,no,conditional.Span);
                case Call call:return Invoke(call);
                default:throw Error("SHADER_GLSL_SYNTAX",expression.Span,"Unknown expression.");
            }
        }

        internal bool ThreeInstancedVertex { get; init; }

        private int ThreeWorldWidth(Expression model, Expression instance)
        {
            if (!ThreeInstancedVertex || FindLocal("modelMatrix") is not null || FindLocal("instanceMatrix") is not null)
                return 0;
            if (model is Name { Value.Text: "modelMatrix" } && instance is Name { Value.Text: "instanceMatrix" }) return 4;
            // Both source matrices are affine, so their upper-left 3x3 blocks compose independently.
            static bool LinearBlock(Expression expression, string binding) =>
                expression is Call { Identifier.Text: "mat3", Arguments: [Name name] } && name.Value.Text == binding;
            return !functions.ContainsKey("mat3") && LinearBlock(model, "modelMatrix") && LinearBlock(instance, "instanceMatrix") ? 3 : 0;
        }

        private Data ThreeWorldMatrix(int width) => new("mat" + width, default, Enumerable.Range(0, width).Select(i =>
        {
            var column = graph.ReuseInput<ShaderFloat4>("engineThreeModel" + i, ShaderSemantic.None);
            return width == 4 ? new Data("vec4", ShaderGlslArithmetic.From(column))
                : new Data("vec3", ShaderGlslArithmetic.From(graph.Rgb(column)));
        }).ToArray());

        private Data EvaluateThreeProduct(Binary product)
        {
            // The Forward stream already carries modelMatrix * instanceMatrix in world space.
            // Reading that matrix directly avoids reconstructing instanceMatrix via the batch inverse.
            int width = ThreeWorldWidth(product.Left, product.Right);
            if (width != 0) return ThreeWorldMatrix(width);
            if (product.Right is Binary { Operator.Text: "*" } rhs && (width = ThreeWorldWidth(product.Left, rhs.Left)) != 0)
                return NumericBinary("*", ThreeWorldMatrix(width), Evaluate(rhs.Right), product.Span);

            var prefix = (Binary)product.Left;
            width = ThreeWorldWidth(prefix.Left, prefix.Right);
            if (width != 0) return NumericBinary("*", ThreeWorldMatrix(width), Evaluate(product.Right), product.Span);

            var first = Evaluate(prefix.Left);
            if (vertexEntry && first.Type == "mat4" && prefix.Right is Name { Value.Text: "modelViewMatrix" } viewModel &&
                FindLocal(viewModel.Value.Text) is null)
            {
                var point = Evaluate(product.Right);
                if (point.Type == "vec4")
                {
                    // The built-in modelViewMatrix is view * model. Applying the two matrices
                    // to the point lets the compiler share the authored world-position calculation.
                    var model = LookupGlobal(new Token("modelMatrix", prefix.Span)).Value;
                    var view = LookupGlobal(new Token("viewMatrix", prefix.Span)).Value;
                    return NumericBinary("*", first, NumericBinary("*", view,
                        NumericBinary("*", model, point, product.Span), product.Span), prefix.Span);
                }
                return NumericBinary("*", NumericBinary("*", first, ReadName(viewModel.Value), prefix.Span), point, product.Span);
            }
            var second = Evaluate(prefix.Right);
            var last = Evaluate(product.Right);
            // Matrix-vector association keeps the original operand evaluation order. It avoids
            // forming every column of an intermediate matrix that is used only by one vector.
            if (MatrixType(first.Type) && first.Type == second.Type && last.Type == "vec" + first.Type[^1])
                return NumericBinary("*", first, NumericBinary("*", second, last, product.Span), prefix.Span);
            return NumericBinary("*", NumericBinary("*", first, second, prefix.Span), last, product.Span);
        }

        private bool MayWrite(Expression expression) => expression switch
        {
            Postfix or Unary { Operator.Text: "++" or "--" } => true,
            Unary unary => MayWrite(unary.Value),
            Binary binary => MayWrite(binary.Left) || MayWrite(binary.Right),
            Conditional conditional => MayWrite(conditional.Condition) || MayWrite(conditional.Yes) || MayWrite(conditional.No),
            Member member => MayWrite(member.Target),
            Subscript subscript => MayWrite(subscript.Target) || MayWrite(subscript.Index),
            Call call => (hasPrivateGlobals && functions.ContainsKey(call.Identifier.Text))
                || functionsWithWriteback.Contains(call.Identifier.Text) || functionsWithDiscard.Contains(call.Identifier.Text)
                || call.Arguments.Any(MayWrite),
            _ => false
        };

        private Data Evaluate(Expression expression, Mask mask)
        {
            var previous = expressionMask;
            expressionMask = mask;
            try { return Evaluate(expression); }
            finally { expressionMask = previous; }
        }

        private Data Increment(Token operation, Expression target, bool postfix)
        {
            var previous = ReadTarget(target);
            var one = ShaderGlslTypedNumeric.Integer(previous.Number.Type)
                ? LiteralBits(ShaderGlslTypedNumeric.Scalar(previous.Number.Type), 1, operation.Span)
                : new Data("int", math.Integer(1));
            var result = NumericBinary(operation.Text == "++" ? "+" : "-", previous, one, operation.Span);
            WriteTarget(target, result, expressionMask, operation.Span);
            return postfix ? previous : result;
        }
        private void RequireMaterialDerivative(ShaderSourceSpan at, string name)
        {
            if (!materialFragment && !graph.FullscreenFragment)
                throw Error("SHADER_GLSL_DERIVATIVE_STAGE", at,
                    "Screen derivatives and textureGrad require CompileMaterial, CompileLitMaterial or CompileTranslucentMaterial.", name);
        }

        private ShaderGlslArithmetic.Value Derivative(Data value, bool x, ShaderSourceSpan at) => value.Type switch
        {
            "float" => ShaderGlslArithmetic.From(graph.GlslDerivative(math.As<ShaderFloat>(value.Number, at), x, at)),
            "vec2" => ShaderGlslArithmetic.From(graph.GlslDerivative(math.As<ShaderFloat2>(value.Number, at), x, at)),
            "vec3" => ShaderGlslArithmetic.From(graph.GlslDerivative(math.As<ShaderFloat3>(value.Number, at), x, at)),
            "vec4" => ShaderGlslArithmetic.From(graph.GlslDerivative(math.As<ShaderFloat4>(value.Number, at), x, at)),
            _ => throw new InvalidOperationException()
        };

        private Data[] ReadArguments(Call call, Function function)
        {
            var arguments = new Data[call.Arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                var argument = call.Arguments[i];
                var parameter = function.Parameters[i];
                if (parameter.Qualifier.Text == "in")
                {
                    arguments[i] = Evaluate(argument);
                    continue;
                }
                var target = argument switch { Name name => name, Member { Target: Name name } => name, _ => null };
                if (target is null || !Lookup(target.Value).Mutable)
                    throw Error("SHADER_GLSL_TYPE", argument.Span, "An out or inout argument must be a writable variable or swizzle.", parameter.Identifier.Text,
                        "Pass a mutable local variable or a swizzle with distinct components.");
                var input = ReadTarget(argument);
                if (input.Type != parameter.Type.Text)
                    throw Error("SHADER_GLSL_TYPE", argument.Span, "An out or inout argument must match the parameter type.", input.Type + " / " + parameter.Type.Text,
                        "Pass a writable argument of the declared type.");
                arguments[i] = parameter.Qualifier.Text == "out" ? Zero(parameter.Type.Text, argument.Span) : input;
            }
            return arguments;
        }

        private Data Invoke(Call call)
        {
            if (preCutoutValues.TryGetValue(call, out var prepared)) return prepared;
            string name=call.Identifier.Text;var at=call.Span;
            if (ThreeColorChunk is { } chunk && name is "engineThreeToneChunk" or "engineThreeColorChunk")
            {
                if (call.Arguments.Length != 1) throw TypeError(at, "A Three output chunk requires one vec3 argument.", name);
                var rgb = math.As<ShaderFloat3>(Numeric(Evaluate(call.Arguments[0]), at), at);
                return new Data("vec3", ShaderGlslArithmetic.From(chunk(name, rgb)));
            }
            Data[]? libraryArguments = null;
            int functionStart = graph.NodeCount;
            if (includeNoise && ShaderGlslLibrary.HasOverload(name))
            {
                if (call.Arguments.Length != 1) throw TypeError(at, "Function requires one coordinate argument.", name);
                libraryArguments = [Evaluate(call.Arguments[0])];
                name = ShaderGlslLibrary.Overload(name, libraryArguments[0].Type)
                    ?? throw TypeError(at, "Noise coordinates must be vec2 or vec3.", libraryArguments[0].Type);
            }
            if(functions.TryGetValue(name,out var function))
            {
                if(name is "main" or "mainImage")throw Error("SHADER_GLSL_UNSUPPORTED",at,"Entry functions cannot be called.",name);
                if (function.Library && name is "textureNoTile" or "triplanarNoTile" or "aastep") RequireMaterialDerivative(at, name);
                if(call.Arguments.Length!=function.Parameters.Length)throw TypeError(at,"Function argument count differs.",name);
                var arguments=libraryArguments??ReadArguments(call, function);
                if(!activeCalls.Add(name))throw Error("SHADER_GLSL_UNSUPPORTED",at,"Recursive functions are not supported.",name,"Use a bounded for loop.");
                var callerFootprints = invokingFootprints;
                invokingFootprints = (callerFootprints ?? regionFootprints).Calls.GetValueOrDefault(call);
                try
                {
                    if(loopDepth>0&&!function.Library&&HasLoop(function))catalog.LoopInlined.Add(name);
                    else if (materialFragment && unit.HasDiscard && graph.NumericChecks == ShaderNumericChecks.FinalOutput &&
                        function.Type.Text == "bool") catalog.Reasons.TryAdd(name, "discard-predicate");
                    else if(invokingFootprints is null && Outline(function) is {} outlined)return CallOutlined(outlined,function,arguments,at);
                    var writeback = function.Parameters.Any(p => p.Qualifier.Text != "in");
                    var results = writeback ? new Data?[arguments.Length] : null;
                    Data returned;
                    int samplerParameterFloor = inlinedSamplerParameters.Count;
                    Push();scopeFloors.Push(scopes.Count-1);try
                    {
                        for (int i = 0; i < arguments.Length; i++)
                        {
                            var parameter = function.Parameters[i];
                            // A sampler stays bound to its resource inside runtime control flow.
                            bool samplerInput = parameter.Qualifier.Text == "in" &&
                                parameter.Type.Text is "sampler2D" or "samplerCube";
                            Declare(parameter.Identifier, parameter.Type.Text,
                                Convert(arguments[i], parameter.Type.Text, parameter.Identifier.Span), constant: samplerInput);
                            if (samplerInput && parameter.Type.Text == "sampler2D") inlinedSamplerParameters.Add(parameter.Identifier.Text);
                        }
                        var frame=new Frame(function.Type.Text,function.Type.Text=="void"?null:Zero(function.Type.Text,at));frames.Push(frame);
                        // Local parameters belong to this invocation. Mask external side effects with
                        // the caller's flow so writes in inactive branches leave live values intact.
                        bool masked = hasPrivateGlobals || functionsWithWriteback.Contains(name) || functionsWithDiscard.Contains(name);
                        try { _ = Execute(function.Body, masked ? expressionMask : True); }
                        finally { frames.Pop(); }
                        if (results is not null)
                            for (int i = 0; i < results.Length; i++)
                                if (function.Parameters[i].Qualifier.Text != "in") results[i] = Lookup(function.Parameters[i].Identifier).Value;
                        returned = frame.Result??new Data("void",default);
                    }finally{scopeFloors.Pop();Pop();inlinedSamplerParameters.RemoveRange(samplerParameterFloor, inlinedSamplerParameters.Count - samplerParameterFloor);}
                    if (results is not null)
                        for (int i = 0; i < results.Length; i++)
                            if (results[i] is { } updated) WriteTarget(call.Arguments[i], updated, expressionMask, call.Arguments[i].Span);
                    return returned;
                }
                finally
                {
                    invokingFootprints = callerFootprints;
                    activeCalls.Remove(name);
                    functionCosts.TryGetValue(name, out var previous);
                    functionCosts[name] = (function.Identifier.Span, previous.Calls + 1, previous.Nodes + graph.NodeCount - functionStart);
                }
            }
            if (name == "shadowVisibility")
            {
                if (vertexEntry)
                    throw Error("SHADER_GLSL_SHADOW_STAGE", at, "Read the shadow in a GLSL material fragment or Color pass.", name);
                if (call.Arguments.Length != 2 || call.Arguments[0] is not Name samplerName ||
                    FindLocal(samplerName.Value.Text) is not null ||
                    !bindings.TryGetValue(samplerName.Value.Text, out var shadowBinding) || shadowBinding.Shadow is not { } shadow)
                    throw Error("SHADER_GLSL_SHADOW_SAMPLER", at,
                        "Bind a directional map with BindShadow and pass its name and a world-space vec3 to shadowVisibility.", name);
                if (functionBody) throw new FunctionResourceException();
                var position = math.As<ShaderFloat3>(Numeric(Evaluate(call.Arguments[1]), at), at);
                if (position.Semantic != ShaderSemantic.WorldPosition)
                    position = graph.Add(position, graph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition, at), at);
                return new("float", ShaderGlslArithmetic.From(graph.ShadowVisibility(shadow, position, at)));
            }
            if (name is "dFdx" or "dFdy" or "fwidth")
            {
                RequireMaterialDerivative(at, name);
                if (unit.HasDiscard) discardCalls.TryAdd(at, name);
                if (call.Arguments.Length != 1) throw TypeError(at, "Derivative requires one argument.", name);
                var footprint = PreparedFootprint(call);
                var value = footprint?.Coordinate ?? Evaluate(call.Arguments[0]);
                if (value.Type is not ("float" or "vec2" or "vec3" or "vec4"))
                    throw Error("SHADER_GLSL_TYPE", at, "Derivative requires a float or a floating-point vector.", value.Type,
                        "Convert numeric operands to float or vec2–vec4 before taking the derivative.");
                var dx = name == "dFdy" ? default : footprint?.Dx ?? Derivative(value, true, at);
                var dy = name == "dFdx" ? default : footprint?.Dy ?? Derivative(value, false, at);
                return value with { Number = name == "fwidth"
                    ? math.Binary("+", math.Call("abs", [dx], at), math.Call("abs", [dy], at), at)
                    : name == "dFdx" ? dx : graph.FullscreenFragment
                        ? math.Binary("-", math.Scalar(0, at), dy, at) : dy };
            }
            if ((name.StartsWith("texture", StringComparison.Ordinal) || name == "texelFetch")
                && call.Arguments.FirstOrDefault() is Name volume
                && bindings.TryGetValue(volume.Value.Text, out var volumeBinding) && volumeBinding.Volume is { } layout)
                return SampleVolume(call, name, at, layout);
            if ((name.StartsWith("texture", StringComparison.Ordinal) || name == "texelFetch")
                && call.Arguments.FirstOrDefault() is Name sampler
                && bindings.TryGetValue(sampler.Value.Text, out var cubeBinding) && cubeBinding.Cube is not null)
                return SampleCube(call, name, at);
            if (name == "textureGrad")
            {
                if (call.Arguments.Length != 4) throw TypeError(at, "textureGrad requires four arguments.", name);
                var resource = Sampler(call) ?? throw TypeError(at, "Texture call requires a bound sampler2D.");
                if (resource.Binding.ThreeSampler is null) RequireMaterialDerivative(at, name);
                var uv = math.As<ShaderFloat2>(Numeric(Evaluate(call.Arguments[1]), at), at);
                var dx = math.As<ShaderFloat2>(Numeric(Evaluate(call.Arguments[2]), at), at);
                var dy = math.As<ShaderFloat2>(Numeric(Evaluate(call.Arguments[3]), at), at);
                if (resource.Binding.ThreeSampler is not null)
                {
                    if (resource.ThreeTarget)
                    {
                        uv = graph.ToThreeTargetUv(uv, at);
                        dx = graph.ThreeTargetGradient(dx, at);
                        dy = graph.ThreeTargetGradient(dy, at);
                    }
                    if (resource.ThreeImage is { } nativeTransform)
                    {
                        var transform = new ThreeImageSampling(graph, resource, nativeTransform, at);
                        uv = transform.Transform(uv);
                        dx = transform.Transform(dx, gradient: true);
                        dy = transform.Transform(dy, gradient: true);
                    }
                    return new("vec4", ShaderGlslArithmetic.From(graph.SampleImageWithFootprint(resource, uv, dx, dy, at)));
                }
                if (resource.ThreeImage is { } image)
                {
                    var imageSampling = new ThreeImageSampling(graph, resource, image, at);
                    return new("vec4", ShaderGlslArithmetic.From(imageSampling.SampleWithGradients(imageSampling.Transform(uv), dx, dy)));
                }
                if (resource.ThreeTarget)
                {
                    uv = graph.ToThreeTargetUv(uv, at);
                    dx = graph.ThreeTargetGradient(dx, at);
                    dy = graph.ThreeTargetGradient(dy, at);
                }
                if (resource.Binding.Kind == "texture2D" && (graph.FullscreenFragment || graph.NumericChecks == ShaderNumericChecks.ThreeGpu && materialFragment))
                    return new("vec4", ShaderGlslArithmetic.From(graph.SampleImageWithFootprint(resource, uv, dx, dy, at)));
                if (graph.FullscreenFragment && resource.Binding.Kind == "depth2D")
                {
                    // Main depth has one level and nearest filtering. A gradient
                    // cannot select another footprint or mip on this attachment.
                    var depth = graph.SampleDepth(resource, uv, at);
                    var zero = graph.Constant(0f, at);
                    return new("vec4", ShaderGlslArithmetic.From(graph.Vector4(depth, zero, zero, graph.Constant(1f, at), at)));
                }
                var lod = graph.GlslGradientLod(resource, dx, dy, at);
                return new("vec4", ShaderGlslArithmetic.From(graph.Sample(resource, uv, lod, at)));
            }
            if(name is "texelFetch" or "textureSize")
            {
                bool fetch=name=="texelFetch";
                if(call.Arguments.Length!=(fetch?3:2))throw TypeError(at,"Texture call argument count differs.",name);
                var resource=Sampler(call)??throw TypeError(at,"Texture call requires a bound sampler2D.",name);
                bool raster = resource.ThreeTarget && (resource.Binding.Kind == "texture2D" || graph.FullscreenFragment && resource.Binding.Kind == "depth2D") &&
                    (graph.FullscreenFragment || graph.NumericChecks == ShaderNumericChecks.ThreeGpu && materialFragment) && !resource.CompareLessOrEqual;
                if(resource.Binding.Kind!="storageBuffer" && !raster && resource.Binding.ThreeSampler is not { IsTarget: true })
                    throw Error("SHADER_GLSL_TEXEL_SAMPLER",at,"Use a numerical buffer, a DataTexture, or a raw sampler2D raster target in a Three material fragment. Comparison samplers require texture().",ReferenceEquals(resource,postViewDepth)?MaterialSceneSampling.Depth:resource.Binding.Kind);
                var level = Evaluate(call.Arguments[^1]);
                if (raster && (!graph.FullscreenFragment || level.Number.Integer.HasValue) && level is not { Type: "int", Number.Integer: 0 })
                    throw Error("SHADER_GLSL_SAMPLE_LOD0", at, "A raster target has only level 0. Use a constant integer 0 for texelFetch or textureSize.", name);
                bool mips = resource.Binding.NumericTexture.MipFilter != TextureMipFilter.None;
                bool hardware = resource.Binding.ThreeSampler is not null;
                if (!graph.FullscreenFragment && !mips && !hardware && level is not {Type:"int",Number.Integer:0})
                    throw Error("SHADER_GLSL_SAMPLE_LOD0",at,"texelFetch and textureSize require constant integer LOD 0 here. To read other levels, declare mipFilter on GlslTarget or DataTexture and bind its Sampler.",name);
                if (level.Type != "int")
                    throw TypeError(at, "texelFetch and textureSize require an integer LOD.", name);
                bool explicitLevel = mips || hardware;
                var lod = explicitLevel ? math.As<ShaderFloat>((resource.ThreeTarget || resource.ThreeImage is not null || hardware) && Typed(level)
                    ? CastTyped(level, ShaderValueType.Float, at).Number : level.Number, at) : default;
                var size=ShaderGlslArithmetic.From(raster ? graph.ThreeTargetSize(resource, at) :
                    explicitLevel ? graph.BufferExtent(resource,lod,at) : graph.BufferExtent(resource,at));
                if(!fetch)return new("ivec2",size);
                var index=Evaluate(call.Arguments[1]);
                if(index.Type!="ivec2")throw TypeError(at,"texelFetch requires ivec2 coordinates.",index.Type);
                if ((resource.ThreeTarget || resource.ThreeImage is not null || hardware) && Typed(index)) index = CastTyped(index, ShaderValueType.Float2, at);
                if (hardware && !resource.ThreeTarget)
                {
                    var texel = math.As<ShaderFloat2>(index.Number, at);
                    return new("vec4", ShaderGlslArithmetic.From(explicitLevel ? graph.LoadBufferTexel(resource, texel, lod, at) : graph.LoadBufferTexel(resource, texel, at)));
                }
                var one=math.Scalar(1,at);
                var edge=math.Call("clamp",[index.Number,math.Scalar(0,at),math.Binary("-",size,one,at)],at);
                var coordinate = math.As<ShaderFloat2>(edge,at);
                if (resource.ThreeTarget)
                {
                    var extent = math.As<ShaderFloat2>(size, at);
                    coordinate = graph.Vector2(graph.Component(coordinate, 0), graph.Subtract(
                        graph.Subtract(graph.Component(extent, 1), graph.Constant(1f), at), graph.Component(coordinate, 1), at), at);
                }
                return new("vec4",ShaderGlslArithmetic.From(raster ? graph.ThreeTargetTexel(resource, coordinate, at) :
                    explicitLevel ? graph.LoadBufferTexel(resource,coordinate,lod,at) : graph.LoadBufferTexel(resource,coordinate,at)));
            }
            if(name is "texture" or "texture2D" or "textureLod")
            {
                bool biased = name != "textureLod" && call.Arguments.Length == 3;
                if(!biased && call.Arguments.Length!=(name=="textureLod"?3:2))throw TypeError(at,
                    name=="textureLod" ? "Use textureLod(sampler, uv, level)." : "Use texture(sampler, uv) or texture(sampler2D, uv, bias).",name);
                var resource=Sampler(call)??throw TypeError(at,"Texture call requires a bound sampler2D.");
                if (biased && (!materialFragment && !graph.FullscreenFragment || resource.Binding.ThreeSampler is null || resource.CompareLessOrEqual))
                    throw Error("SHADER_GLSL_SAMPLE_BIAS", at,
                        "texture(sampler2D, uv, bias) requires a Three image or DataTexture in a material fragment. For an explicit mip level use textureLod.", name);
                if (resource.CompareLessOrEqual)
                {
                    if (name != "texture")
                        throw Error("SHADER_GLSL_DEPTH_COMPARE_SAMPLE", at, "Use texture(sampler2DShadow, vec3(uv, referenceDepth)).");
                    var coordinate = math.As<ShaderFloat3>(Numeric(Evaluate(call.Arguments[1]), at), at);
                    var depthUv = graph.Vector2(graph.Component(coordinate, 0), graph.Component(coordinate, 1), at);
                    if (resource.ThreeTarget) depthUv = graph.ToThreeTargetUv(depthUv, at);
                    if (resource.ThreeLinearDepthCompare)
                    {
                        if (vertexEntry)
                            throw Error("SHADER_GLSL_DEPTH_COMPARE_SAMPLE", at, "Sample a linear comparison depth texture in the fragment shader.");
                        var visibility = graph.SampleThreeDepthCompare(resource, depthUv, graph.Component(coordinate, 2), at);
                        return new("float", ShaderGlslArithmetic.From(visibility));
                    }
                    var levelZero = graph.Constant(0f, at);
                    var texel = ReferenceEquals(resource, postViewDepth)
                        ? ShaderGlslPostView.Sample(graph, resource, depthUv, levelZero, at)
                        : graph.Sample(resource, depthUv, levelZero, at);
                    var pass = graph.Not(graph.Less(graph.Component(texel, 0), graph.Component(coordinate, 2), at), at);
                    return new("float", ShaderGlslArithmetic.From(graph.Select(pass, graph.Constant(1f, at), levelZero, at)));
                }
                var footprint = PreparedFootprint(call);
                var uv=math.As<ShaderFloat2>(Numeric(footprint?.Coordinate ?? Evaluate(call.Arguments[1]),at),at);
                if (resource.Binding.ThreeSampler is { } native)
                {
                    var transform = resource.ThreeImage is { } nativeTransform ? new ThreeImageSampling(graph, resource, nativeTransform, at) : null;
                    if (biased)
                    {
                        var bias = Evaluate(call.Arguments[2]);
                        if (bias.Type != "float")
                            throw TypeError(at, "The optional texture bias must be a scalar float.", bias.Type);
                        // LOD is logarithmic. Scaling both axes preserves the aspect and
                        // direction of the anisotropic footprint, even across a branch.
                        var scale = graph.Pow(graph.Constant(2f, at), math.As<ShaderFloat>(bias.Number, at), at);
                        var x = footprint is null ? graph.FragmentDerivativeX(uv, at) : math.As<ShaderFloat2>(footprint.Dx, at);
                        var y = footprint is null ? graph.FragmentDerivativeY(uv, at) : math.As<ShaderFloat2>(footprint.Dy, at);
                        if (resource.ThreeTarget)
                        {
                            uv = graph.ThreeSampleUv(resource, uv, at);
                            x = graph.ThreeTargetGradient(x, at);
                            y = graph.ThreeTargetGradient(y, at);
                        }
                        return new("vec4", ShaderGlslArithmetic.From(graph.SampleImageWithFootprint(resource,
                            transform?.Transform(uv) ?? uv, graph.Scale(transform?.Transform(x, gradient: true) ?? x, scale, at),
                            graph.Scale(transform?.Transform(y, gradient: true) ?? y, scale, at), at)));
                    }
                    uv = transform?.Transform(uv) ?? uv;
                    if (resource.ThreeTarget) uv = graph.ThreeSampleUv(resource, uv, at);
                    if (name == "textureLod" || (post || passEntry) && !graph.FullscreenFragment || vertexEntry ||
                        native.Sampler.MipFilter == TextureMipFilter.None && native.Sampler.MinFilter == native.Sampler.MagFilter &&
                        (!graph.FullscreenFragment || native.Sampler.Anisotropy == 1))
                    {
                        var level = name == "textureLod" ? math.As<ShaderFloat>(Numeric(Evaluate(call.Arguments[2]), at), at) : graph.Constant(0f, at);
                        return new("vec4", ShaderGlslArithmetic.From(graph.Sample(resource, uv, level, at)));
                    }
                    if (footprint is null) return new("vec4", ShaderGlslArithmetic.From(graph.SampleImage(resource, uv, at)));
                    var dx = math.As<ShaderFloat2>(footprint.Dx, at);
                    var dy = math.As<ShaderFloat2>(footprint.Dy, at);
                    if (resource.ThreeTarget)
                    {
                        dx = graph.ThreeTargetGradient(dx, at);
                        dy = graph.ThreeTargetGradient(dy, at);
                    }
                    return new("vec4", ShaderGlslArithmetic.From(graph.SampleImageWithFootprint(resource, uv,
                        transform?.Transform(dx, gradient: true) ?? dx, transform?.Transform(dy, gradient: true) ?? dy, at)));
                }
                if (resource.ThreeImage is { } imageTexture)
                {
                    var imageSampling = new ThreeImageSampling(graph, resource, imageTexture, at);
                    var imageUv = imageSampling.Transform(uv);
                    if (name == "textureLod" || post || passEntry || vertexEntry)
                    {
                        var imageLod = name == "textureLod" ? math.As<ShaderFloat>(Numeric(Evaluate(call.Arguments[2]), at), at) : graph.Constant(0f, at);
                        return new("vec4", ShaderGlslArithmetic.From(imageSampling.Sample(imageUv, imageLod)));
                    }
                    var dx = footprint is null ? graph.FragmentDerivativeX(uv, at) : math.As<ShaderFloat2>(footprint.Dx, at);
                    var dy = footprint is null ? graph.FragmentDerivativeY(uv, at) : math.As<ShaderFloat2>(footprint.Dy, at);
                    return new("vec4", ShaderGlslArithmetic.From(imageSampling.SampleWithGradients(imageUv, dx, dy)));
                }
                if (resource.ThreeTarget) uv = graph.ThreeSampleUv(resource, uv, at);
                bool image = resource.Binding.Kind == "texture2D";
                if (image && name != "textureLod" && !(post || passEntry || vertexEntry))
                {
                    if (footprint is null) return new("vec4", ShaderGlslArithmetic.From(graph.SampleImage(resource, uv, at)));
                    var dx = math.As<ShaderFloat2>(footprint.Dx, at);
                    var dy = math.As<ShaderFloat2>(footprint.Dy, at);
                    if (resource.ThreeTarget)
                    {
                        dx = graph.ThreeTargetGradient(dx, at);
                        dy = graph.ThreeTargetGradient(dy, at);
                    }
                    return new("vec4", ShaderGlslArithmetic.From(graph.SampleImageWithFootprint(resource, uv, dx, dy, at)));
                }
                var lod=name=="textureLod"?math.As<ShaderFloat>(Numeric(Evaluate(call.Arguments[2]),at),at):graph.Constant(0f,at);
                if(!graph.FullscreenFragment&&name=="textureLod"&&resource.Binding.Kind=="storageBuffer"&&resource.Binding.NumericTexture.MipFilter==TextureMipFilter.None
                    &&graph.Node(lod.NodeId) is not {Operation:ShaderOperation.Constant,Values:[0f]})
                    throw Error("SHADER_GLSL_SAMPLE_LOD0",at,"Use constant LOD 0 here. To read other levels, declare mipFilter on GlslTarget or DataTexture and bind its Sampler. Previous-frame samplers expose only LOD 0.",resource.Binding.Name);
                if (name != "textureLod")
                {
                    if (graph.FullscreenFragment)
                    {
                        if (resource.Binding.NumericTexture.MipFilter != TextureMipFilter.None)
                            lod = graph.TextureFootprintLod(resource, uv, at);
                    }
                    else if (!image && resource.Binding.NumericTexture.MipFilter == TextureMipFilter.None)
                        diagnostics.Add(new("SHADER_GLSL_SAMPLE_LOD0","info","The graph uses explicit LOD 0; implicit derivatives are unavailable.",Source:at,Hint:"Use textureLod for an explicit different LOD."));
                    else if (post || passEntry || vertexEntry)
                        diagnostics.Add(new("SHADER_GLSL_IMPLICIT_LOD_STAGE","warning",
                            "Implicit LOD is unavailable in this stage. This sample uses LOD 0.",Source:at,Hint:"Use textureLod for an explicit LOD."));
                    else
                        lod = footprint?.Lod ?? graph.TextureFootprintLod(resource, uv, at);
                }
                if (resource.Binding.Kind == RenderSurfaceSampling.NormalKind)
                {
                    const string pack = "glslPostPackWorldNormal";
                    graph.EnsureNative(new(pack, ShaderValueType.Float4, ShaderSemantic.None,
                        [new("value", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "float4(value,0)", [ShaderStage.Compute], []));
                    var normal = graph.SampleNormal(resource, uv, at);
                    return new("vec4", ShaderGlslArithmetic.From(graph.Call<ShaderFloat4>(pack, at, ShaderValue.From(normal))));
                }
                if (resource.Binding.Kind == "depth2D" && !ReferenceEquals(resource, postViewDepth))
                {
                    if (!graph.FullscreenFragment && graph.Node(lod.NodeId) is not { Operation: ShaderOperation.Constant, Values: [0f] })
                        throw Error("SHADER_GLSL_SAMPLE_LOD0", at, "Device depth uses LOD zero.");
                    var depth = graph.SampleDepth(resource, uv, at);
                    var zero = graph.Constant(0f, at);
                    return new("vec4", ShaderGlslArithmetic.From(graph.Vector4(depth, zero, zero, graph.Constant(1f, at), at)));
                }
                var sample = ReferenceEquals(resource, postViewDepth)
                    ? ShaderGlslPostView.Sample(graph, resource, uv, lod, at)
                    : graph.Sample(resource, uv, lod, at);
                return new("vec4",ShaderGlslArithmetic.From(sample));
            }
            var values=call.Arguments.Select(Evaluate).ToArray();
            if (AggregateType(name)) return ConstructAggregate(name, values, at);
            if (MatrixBuiltin(name)) return CallMatrixBuiltin(name, values, at);
            if (InvokeTyped(name, values, at) is { } typed) return typed;
            if(name=="ivec2")
            {
                var coordinates=math.Vector(values.Select(v=>Numeric(v,at)),2,at);
                var components=new ShaderGlslArithmetic.Value[2];
                for(int i=0;i<components.Length;i++)
                {
                    var value=math.Component(coordinates,i,at);
                    var magnitude=math.Call("floor",[math.Call("abs",[value],at)],at);
                    components[i]=math.Select(math.Binary("<",value,math.Scalar(0,at),at),math.Unary("-",magnitude,at),magnitude,at);
                }
                return new("ivec2",math.Vector(components,2,at));
            }
            if(MatrixType(name))
            {
                int width=name[^1]-'0';var components=new List<ShaderGlslArithmetic.Value>();
                if(values.Length==1&&MatrixType(values[0].Type)&&values[0].Columns is {} sourceMatrix)
                {
                    for(int c=0;c<width;c++)for(int r=0;r<width;r++)components.Add(c<sourceMatrix.Length&&r<sourceMatrix.Length?math.Component(Numeric(sourceMatrix[c],at),r,at):math.Scalar(c==r?1:0,at));
                    return new(name,default,Enumerable.Range(0,width).Select(c=>new Data("vec"+width,math.Vector(components.Skip(c*width).Take(width),width,at))).ToArray());
                }
                foreach(var value in values){var n=Numeric(value,at);for(int i=0;i<math.Width(n);i++)components.Add(math.Component(n,i,at));}
                if(components.Count==1)
                {var diagonal=components[0];components.Clear();for(int c=0;c<width;c++)for(int r=0;r<width;r++)components.Add(c==r?diagonal:math.Scalar(0,at));}
                if(components.Count!=width*width)throw TypeError(at,"Matrix constructor requires one scalar or all components.",name);
                return new(name,default,Enumerable.Range(0,width).Select(c=>new Data("vec"+width,math.Vector(components.Skip(c*width).Take(width),width,at))).ToArray());
            }
            if(name is "vec2" or "vec3" or "vec4" && values.Any(v=>v.Type=="int"&&v.Number.Integer is null))throw TypeError(at,"Convert a loop index explicitly with float(i) before vector construction.");
            if(name=="int")throw Error("SHADER_GLSL_UNSUPPORTED",at,"Integer conversion is limited to loop constants.",name);
            if(!ShaderGlslArithmetic.Builtins.Contains(name,StringComparer.Ordinal))throw Unknown(call.Identifier,functions.Keys.Concat(ShaderGlslArithmetic.Builtins));
            var result=math.Call(name,values.Select(v=>Numeric(v,at)).ToArray(),at);
            return new(result.Type switch {ShaderValueType.Float=>"float",ShaderValueType.Float2=>"vec2",ShaderValueType.Float3=>"vec3",ShaderValueType.Float4=>"vec4",ShaderValueType.Bool=>"bool",_=>throw TypeError(at,"Unsupported result type.")},result);
        }
    }
}
