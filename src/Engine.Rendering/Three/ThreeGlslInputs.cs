namespace Engine.Rendering;

internal static class ThreeGlslMath
{
    internal static bool CheckNonfinite => Environment.GetEnvironmentVariable("ENGINE_THREE_GLSL_CHECK_NONFINITE") == "1";

    internal static ShaderGraphBuilder Graph() =>
        new(ShaderCapacity.DeviceBudget, CheckNonfinite ? ShaderNumericChecks.ThreeDiagnostic : ShaderNumericChecks.ThreeGpu) { ThreeAuthoredGlsl = true };
}

public sealed partial class ShaderGraphBuilder
{
    internal bool ThreeAuthoredGlsl { get; init; }
    // Both color and numerical quads use CompilePass. Only the latter have a
    // resolution input. A color wrapper instead supplies pixel coordinates.
    internal bool ThreeNumericalQuad { get; set; }
    private ShaderExpr<ShaderFloat2>? threeFullscreenUv;
    private ShaderExpr<ShaderFloat2> threeHostUv;

    internal ShaderExpr<ShaderFloat2> ThreeFullscreenUv()
    {
        threeHostUv = ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None);
        return threeFullscreenUv ??= ToThreeTargetUv(threeHostUv);
    }

    internal ShaderExpr<ShaderFloat2> ToThreeTargetUv(ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan? source = null)
        => threeFullscreenUv is { } fullscreen && fullscreen.NodeId == uv.NodeId ? threeHostUv
            : Vector2(Component(uv, 0), Subtract(Constant(1f), Component(uv, 1), source), source);

    internal HashSet<string>? ThreeNearestViews { get; set; }
    internal HashSet<string>? ThreeMipTargets { get; set; }

    internal ShaderExpr<ShaderFloat2> ThreeSampleUv(ShaderSampled2D sampler, ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan source)
    {
        if (threeFullscreenUv is not { } fullscreen || fullscreen.NodeId != uv.NodeId ||
            ThreeNearestViews?.Contains(sampler.Binding.Name) != true)
            return ToThreeTargetUv(uv, source);

        // An exact half-way tie picks the lower texel on the reference WebGL
        // backend. Resolve in GL pixel coordinates before inverting Y, so even
        // downsampling ratios are independent of normalized sampler rounding.
        var size = ThreeTargetSize(sampler, source);
        var output = ReuseInput<ShaderFloat2>("glslResolution", ShaderSemantic.None, source);
        var frag = ReuseInput<ShaderFloat4>(ShaderProgram.GlslPassFragCoordinate, ShaderSemantic.None, source);
        var pixel = Vector2(Component(frag, 0), Component(frag, 1));
        EnsureNative(new("threeNearestCenter", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "(-floor(-p) - 0.5) / extent", [ShaderStage.Compute], []));
        var center = Call<ShaderFloat2>("threeNearestCenter", source, ShaderValue.From(Multiply(pixel, Divide(size, output))), ShaderValue.From(size));
        return ToThreeTargetUv(center, source);
    }

    // A fullscreen quad runs as compute. Evaluate the UV expression at the other
    // pixel centers of its 2x2 quad, reusing uniforms and loop-invariant subgraphs.
    // No fragment-only derivative instructions or extra textures are required.
    internal ShaderExpr<ShaderFloat> ThreeFullscreenLod(ShaderSampled2D sampler, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan source)
    {
        var extent = BufferExtent(sampler, Constant(0f, source), source);
        var gradients = ThreeFullscreenGradients(uv, source);
        ShaderExpr<ShaderFloat> Squared(ShaderExpr<ShaderFloat2> value)
        {
            var diff = Multiply(value, extent);
            var square = Multiply(diff, diff);
            return Add(Component(square, 0), Component(square, 1));
        }
        return Multiply(Constant(.5f / MathF.Log(2f), source), Log(Max(Constant(1f, source), Max(Squared(gradients.X), Squared(gradients.Y)))));
    }

    internal (ShaderExpr<ShaderFloat2> X, ShaderExpr<ShaderFloat2> Y) ThreeFullscreenGradients(
        ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan source)
    {
        var frag = ReuseInput<ShaderFloat4>(ShaderProgram.GlslPassFragCoordinate, ShaderSemantic.None, source);
        var host = ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None, source);
        var zero = Constant(0f, source);
        var one = Constant(1f, source);
        var pixel = Vector2(Component(frag, 0), Component(frag, 1));
        var texel = ThreeNumericalQuad
            ? Divide(Constant(System.Numerics.Vector2.One, source), ReuseInput<ShaderFloat2>("glslResolution", ShaderSemantic.None, source), source)
            : Divide(Vector2(Component(host, 0), Subtract(one, Component(host, 1))), pixel, source);
        EnsureNative(new("threeQuadStep", ShaderValueType.Float, ShaderSemantic.None, [new("p", ShaderValueType.Float)],
            "1.0 - 4.0 * frac(floor(p) * 0.5)", [ShaderStage.Compute], []));
        var needed = new SortedSet<int>();
        var queue = new Stack<int>();
        queue.Push(uv.NodeId);
        while (queue.TryPop(out int index))
        {
            if (!needed.Add(index)) continue;
            foreach (int arg in Node(index).Arguments) queue.Push(arg);
        }
        ShaderExpr<ShaderFloat2> Gradient(int axis)
        {
            var step = Call<ShaderFloat>("threeQuadStep", source, ShaderValue.From(Component(pixel, axis)));
            var delta = axis == 0 ? Vector2(step, zero) : Vector2(zero, Subtract(zero, step));
            var mapped = new Dictionary<int, int>
            {
                [host.NodeId] = Add(host, Multiply(delta, texel)).NodeId,
                [frag.NodeId] = Add(frag, axis == 0 ? Vector4(step, zero, zero, zero) : Vector4(zero, step, zero, zero)).NodeId
            };
            foreach (int index in needed)
            {
                var node = Node(index);
                if (!node.Arguments.Any(mapped.ContainsKey)) continue;
                var args = node.Arguments.Select(id => mapped.GetValueOrDefault(id, id)).ToArray();
                mapped[index] = AppendNode(node.Operation, node.Type, node.Semantic, args, node.Values, node.Name, node.Source);
            }
            var neighbor = new ShaderExpr<ShaderFloat2>(this, mapped.GetValueOrDefault(uv.NodeId, uv.NodeId));
            return Subtract(neighbor, uv);
        }
        return (Gradient(0), Gradient(1));
    }

    internal ShaderExpr<ShaderFloat2> ThreeTargetGradient(ShaderExpr<ShaderFloat2> value, ShaderSourceSpan source)
        => Vector2(Component(value, 0), Subtract(Constant(0f), Component(value, 1), source), source);
}

public sealed partial class ShaderGlslCompiler
{
    internal bool EnableThreeVertexBuiltins { get; set; }
    internal bool ThreePointQuad { get; set; }
    internal bool EnableThreeChunks { get; set; }
    internal bool EnableThreeInstanceBuiltins { get; set; }
    internal bool UseDefaultThreeVertex { get; set; }
    internal bool RedThreeColorTarget { get; set; }
    internal bool QuantizeThreeColorTarget { get; set; }
    internal Func<string, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>>? ThreeColorChunk { get; set; }
    internal Func<ShaderExpr<ShaderFloat4>, ShaderExpr<ShaderFloat4>>? ThreeMaterialOutput { get; set; }

    private ShaderExpr<ShaderFloat4> StoreThreeRed(ShaderExpr<ShaderFloat4> rgba, ShaderSourceSpan source)
    {
        var zero = graph.Constant(0f);
        var red = graph.Vector4(graph.Component(rgba, 0), zero, zero, graph.Constant(1f), source);
        return graph.NumericChecks == ShaderNumericChecks.ThreeGpu ? red : graph.Select(graph.GlslFinite(rgba.NodeId, source), red, rgba, source);
    }

    private ShaderExpr<ShaderFloat4> StoreThreeUnorm(ShaderExpr<ShaderFloat4> rgba, ShaderSourceSpan source)
    {
        var scale = graph.Constant(new System.Numerics.Vector4(255), source: source);
        var half = graph.Constant(new System.Numerics.Vector4(.5f), source: source);
        var packed = graph.Floor(graph.Add(graph.Multiply(graph.Saturate(rgba, source), scale, source), half, source), source);
        var quantized = graph.Divide(packed, scale, source);
        // Keep non-finite outputs visible to the diagnostic Cook.
        return graph.NumericChecks == ShaderNumericChecks.ThreeGpu ? quantized : graph.Select(graph.GlslFinite(rgba.NodeId, source), quantized, rgba, source);
    }

    internal void BindThreeObjectMatrices(ShaderExpr<ShaderFloat4>[] view)
    {
        ShaderExpr<ShaderFloat4>[] world = Enumerable.Range(0, 4)
            .Select(i => graph.ReuseInput<ShaderFloat4>("engineThreeModel" + i, ShaderSemantic.None)).ToArray();
        ShaderExpr<ShaderFloat4>[] model = world;
        ShaderExpr<ShaderFloat4>[]? inverse = null;
        if (EnableThreeInstanceBuiltins)
        {
            model = Enumerable.Range(0, 4).Select(i => graph.Uniform<ShaderFloat4>("engineThreeBatchModel" + i)).ToArray();
            inverse = Enumerable.Range(0, 4).Select(i => graph.Uniform<ShaderFloat4>("engineThreeBatchInverse" + i)).ToArray();
            BindCameraColumns("instanceMatrix", i => Transform(inverse, world[i]));
            BindDeferred("instanceColor", () => graph.ReuseInput<ShaderFloat3>("engineThreeInstanceColor", ShaderSemantic.None));
        }
        BindMatrix("modelMatrix", model);

        // The Forward stream carries the inverse-transpose of the full world matrix.
        // Recover the affine inverse for world-space vertex displacement, including instances.
        ShaderExpr<ShaderFloat4>[]? fromWorld = null;
        BindCameraColumns("engineThreeWorldToLocal", i => (fromWorld ??= WorldToLocal())[i]);
        ShaderExpr<ShaderFloat4>[]? fromView = null;
        BindCameraColumns("engineThreeViewToWorld", i => (fromView ??= ViewToWorld())[i]);

        // Bind lazily so the usual gl_Position shorthand does not evaluate unused matrix products.
        BindCameraColumns("modelViewMatrix", i => Transform(view, model[i]));
        var normals = Enumerable.Range(0, 3).Select(i =>
        {
            ShaderValue? result = null;
            return new Bound("vec3", () => result ??= ShaderValue.From(graph.Rgb(Transform(view,
                graph.Compose(inverse is null
                    ? graph.ReuseInput<ShaderFloat3>("engineThreeNormal" + i, ShaderSemantic.None)
                    : graph.Vector3(graph.Component(inverse[0], i), graph.Component(inverse[1], i), graph.Component(inverse[2], i)),
                    graph.Constant(0f))))));
        }).ToArray();
        bindings.Add("normalMatrix", new("mat3", null, Elements: normals));

        ShaderExpr<ShaderFloat4>[] WorldToLocal()
        {
            var normal = Enumerable.Range(0, 3).Select(i =>
                graph.ReuseInput<ShaderFloat3>("engineThreeNormal" + i, ShaderSemantic.None)).ToArray();
            var result = new ShaderExpr<ShaderFloat4>[4];
            for (int i = 0; i < 3; i++)
                result[i] = graph.Compose(graph.Vector3(graph.Component(normal[0], i),
                    graph.Component(normal[1], i), graph.Component(normal[2], i)), graph.Constant(0f));
            var offset = Transform([result[0], result[1], result[2], graph.Constant(System.Numerics.Vector4.Zero)],
                graph.Scale(world[3], graph.Constant(-1f)));
            result[3] = graph.Compose(graph.Rgb(offset), graph.Constant(1f));
            return result;
        }

        ShaderExpr<ShaderFloat4>[] ViewToWorld()
        {
            var result = new ShaderExpr<ShaderFloat4>[4];
            var zero = graph.Constant(0f);
            for (int i = 0; i < 3; i++)
                result[i] = graph.Vector4(graph.Component(view[0], i), graph.Component(view[1], i),
                    graph.Component(view[2], i), zero);
            var offset = Transform([result[0], result[1], result[2], graph.Constant(System.Numerics.Vector4.Zero)],
                graph.Scale(view[3], graph.Constant(-1f)));
            result[3] = graph.Compose(graph.Rgb(offset), graph.Constant(1f));
            return result;
        }
    }

    internal void BindThreeInstanceAttribute(string name, ShaderValueType type)
    {
        string parameter = MaterialAttributeInputs.ParameterName(name, perInstance: true);
        switch (type)
        {
            case ShaderValueType.Float: BindDeferred(name, () => graph.ReuseInput<ShaderFloat>(parameter, ShaderSemantic.None)); break;
            case ShaderValueType.Float2: BindDeferred(name, () => graph.ReuseInput<ShaderFloat2>(parameter, ShaderSemantic.None)); break;
            case ShaderValueType.Float3: BindDeferred(name, () => graph.ReuseInput<ShaderFloat3>(parameter, ShaderSemantic.None)); break;
            case ShaderValueType.Float4: BindDeferred(name, () => graph.ReuseInput<ShaderFloat4>(parameter, ShaderSemantic.None)); break;
        }
    }

    private ShaderExpr<ShaderFloat4> Transform(ShaderExpr<ShaderFloat4>[] columns, ShaderExpr<ShaderFloat4> value)
        => graph.Add(graph.Add(graph.Scale(columns[0], graph.Component(value, 0)), graph.Scale(columns[1], graph.Component(value, 1))),
            graph.Add(graph.Scale(columns[2], graph.Component(value, 2)), graph.Scale(columns[3], graph.Component(value, 3))));
}

internal static class ThreeVertexInputs
{
    private const string FramePrefix = "engineThreeFrame";
    private const string MaterialPrefix = "engineThree";

    internal static bool IsThreeProgram(ShaderProgram program)
        => program.Parameters.Any(p => p.Name == "engineThreeView0" && p.Kind == "uniform" && p.Type == ShaderValueType.Float4
            || CameraArgument(p) is not null || Argument(p) is not null) || ClipOutputIndex(program) >= 0;

    internal static int ClipOutputIndex(ShaderProgram vertex)
    {
        var varyings = vertex.GlslVaryingData;
        for (int i = 0; i < varyings.Length; i++)
            if (varyings[i].Name == ShaderGlslCompiler.ThreeClipOutput) return i;
        return -1;
    }

    internal static bool OrdinaryVarying(string name) => name is "vUv" or "vNormal" or "vWorldPosition" or "vViewDirection";

    internal static bool IsDisplayInput(ShaderParameter p) =>
        p is { Name: "engineThreeDisplayView", Kind: "input", Type: ShaderValueType.Float, Semantic: ShaderSemantic.None };

    internal static string? Argument(ShaderParameter p)
    {
        if (p.Kind != "input" || p.Semantic != ShaderSemantic.None) return null;
        return (p.Name, p.Type) switch
        {
            ("engineThreeModel0", ShaderValueType.Float4) => "i.m0",
            ("engineThreeModel1", ShaderValueType.Float4) => "i.m1",
            ("engineThreeModel2", ShaderValueType.Float4) => "i.m2",
            ("engineThreeModel3", ShaderValueType.Float4) => "i.m3",
            ("engineThreeNormal0", ShaderValueType.Float3) => "i.n0.xyz",
            ("engineThreeNormal1", ShaderValueType.Float3) => "i.n1.xyz",
            ("engineThreeNormal2", ShaderValueType.Float3) => "i.n2.xyz",
            ("engineThreeInstanceColor", ShaderValueType.Float3) => "i.color.rgb",
            _ => null
        };
    }

    internal static string? CameraArgument(ShaderParameter p)
    {
        if (p.Kind != "input" || p.Semantic != ShaderSemantic.None) return null;
        return (p.Name, p.Type) switch
        {
            ("engineThreeFramePointExtent", ShaderValueType.Float2) => "frame.threeRaster.wx",
            ("engineThreeFrameEye", ShaderValueType.Float3) => "frame.eyeExposure.xyz",
            ("engineThreeDisplayView", ShaderValueType.Float) => "frame.viewDirectionOrtho.w",
            ("engineThreeFrameView0", ShaderValueType.Float4) => "float4(frame.lightRows[0].xyz,0)",
            ("engineThreeFrameView1", ShaderValueType.Float4) => "float4(frame.lightRows[1].xyz,0)",
            ("engineThreeFrameView2", ShaderValueType.Float4) => "float4(frame.lightRows[2].xyz,0)",
            ("engineThreeFrameView3", ShaderValueType.Float4) => "frame.lightRows[3]",
            ("engineThreeFrameProjection0", ShaderValueType.Float4) => "float4(frame.viewParameters.x,0,0,0)",
            ("engineThreeFrameProjection1", ShaderValueType.Float4) => "float4(0,frame.viewParameters.y,0,0)",
            ("engineThreeFrameProjection2", ShaderValueType.Float4) => "float4(0,0,frame.viewParameters.z,frame.lightRows[2].w-1)",
            ("engineThreeFrameProjection3", ShaderValueType.Float4) => "float4(frame.lightRows[0].w,frame.lightRows[1].w,frame.viewParameters.w,frame.lightRows[2].w)",
            // Off-center views: lightRows[0..1].w carry the perspective column-2 terms (flag lightRows[2].w = 0)
            // or the orthographic translation (flag 1). Used only when a Cook has an off-center per-view camera.
            ("engineThreeFrameOffCenterProjection2", ShaderValueType.Float4) =>
                "float4(frame.lightRows[0].w*(1-frame.lightRows[2].w),frame.lightRows[1].w*(1-frame.lightRows[2].w),frame.viewParameters.z,frame.lightRows[2].w-1)",
            ("engineThreeFrameOffCenterProjection3", ShaderValueType.Float4) =>
                "float4(frame.lightRows[0].w*frame.lightRows[2].w,frame.lightRows[1].w*frame.lightRows[2].w,frame.viewParameters.w,frame.lightRows[2].w)",
            _ => null
        };
    }

    internal static string? ShadowCameraArgument(ShaderParameter p)
    {
        if (p.Semantic != ShaderSemantic.None) return null;
        string prefix = p.Kind switch { "input" => FramePrefix, "uniform" => MaterialPrefix, _ => "" };
        if (prefix.Length == 0 || !p.Name.StartsWith(prefix, StringComparison.Ordinal)) return null;
        return (p.Name[prefix.Length..], p.Type) switch
        {
            ("PointExtent", ShaderValueType.Float2) => "float2(frame.shadowParameters.y,frame.shadowParameters.y)",
            ("Eye", ShaderValueType.Float3) => "_engineThreeShadowEye()",
            ("View0", ShaderValueType.Float4) => "float4(frame.viewRows[0].xyz,0)",
            ("View1", ShaderValueType.Float4) => "float4(frame.viewRows[1].xyz,0)",
            ("View2", ShaderValueType.Float4) => "float4(frame.viewRows[2].xyz,0)",
            ("View3", ShaderValueType.Float4) => "frame.viewRows[3]",
            ("Projection0", ShaderValueType.Float4) => "float4(frame.lightColorAmbient.x,0,0,0)",
            ("Projection1", ShaderValueType.Float4) => "float4(0,frame.lightColorAmbient.y,0,0)",
            ("Projection2", ShaderValueType.Float4) => "float4(0,0,frame.lightColorAmbient.z,0)",
            ("Projection3", ShaderValueType.Float4) => "float4(frame.viewRows[0].w,frame.viewRows[1].w,frame.lightColorAmbient.w,1)",
            _ => null
        };
    }
}
