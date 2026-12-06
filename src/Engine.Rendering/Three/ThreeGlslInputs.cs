namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    internal bool EnableThreeVertexBuiltins { get; set; }
    internal bool EnableThreeInstanceBuiltins { get; set; }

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
    internal static bool IsThreeProgram(ShaderProgram program)
        => program.Parameters.Any(p => p.Name == "engineThreeView0" && p.Kind == "uniform" && p.Type == ShaderValueType.Float4);

    internal static bool OrdinaryVarying(string name) => name is "vUv" or "vNormal" or "vWorldPosition" or "vViewDirection";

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
}
