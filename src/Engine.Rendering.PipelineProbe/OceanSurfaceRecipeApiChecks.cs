using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// Declaration and ownership checks only. Native numerical correctness is checked by the GPU
// surface fixtures; Native Slang is deliberately not interpreted as a CLR numerical oracle.
internal static class OceanSurfaceRecipeApiChecks
{
    internal static IReadOnlyList<PipelineCheck> Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail = "") => checks.Add(new("ocean-surface-recipe-" + name, passed, detail));
        void Reject(string name, Action action)
        {
            try { action(); Check(name, false, "Invalid declaration accepted."); }
            catch (RenderContractException error) { Check(name, true, error.Code); }
            catch (ShaderBuildException error) { Check(name, true, error.Diagnostic.Code); }
        }
        static OceanSurfaceExpressions Surface(RenderShaderBuilder builder, ShaderSemantic positionSemantic = ShaderSemantic.None)
        {
            var graph = builder.Graph;
            return new(graph.Constant(new Vector3(.3f, .2f, -.4f), positionSemantic),
                graph.Constant(new Vector3(1.1f, .14f, -.08f)), graph.Constant(new Vector3(.06f, -.12f, .94f)));
        }

        int calls = 0;
        var recipe = new OceanSurfaceRecipe((builder, _) => { calls++; return Surface(builder); });
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var parameter = g.Input<ShaderFloat2>("uv");
        var surface = recipe.SampleParameter(b, parameter);
        var tapered = OceanSurfaceAuthoring.BlendHorizontal(b, g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition),
            surface, g.Constant(.7f), g.Constant(new Vector2(.04f, -.02f)));
        var film = OceanSurfaceAuthoring.SetWorldHeight(b, tapered, g.Constant(.25f), g.Constant(new Vector2(.11f, -.09f)));
        var detailed = OceanSurfaceAuthoring.AddWorldHeight(b, film, g.Constant(.002f), g.Constant(new Vector2(.025f, .014f)));
        var normal = OceanSurfaceAuthoring.Normal(b, detailed);
        var jacobian = OceanSurfaceAuthoring.HorizontalJacobian(b, detailed);
        var definition = b.Build("oceanSurfaceRecipeFixture", jacobian);
        var generated = ComputeShaderAuthoring.Generate(definition.Program);
        Check("shared-compute-declaration", generated.Success && calls == 1
            && detailed.Position.Semantic == ShaderSemantic.WorldPosition && normal.Semantic == ShaderSemantic.WorldNormal
            && jacobian.Semantic == ShaderSemantic.None,
            "The common surface crosses numerical FFT coordinates into an explicit world plane, then retains both authored derivatives.");
        Check("bounded-no-hidden-state", definition.Program.NativeFunctions.Length == 6 && definition.Program.Resources.Length == 0
            && definition.Program.Parameters.Length == 1 && definition.HistoryClockUniforms.Count == 0
            && definition.Program.Nodes.Length < ShaderGraphBuilder.MaximumNodes,
            "Horizontal blend, height replacement/addition, Normal and Jacobian use six shared Native declarations and no resource or clock.");
        Check("height-modifiers-share-declarations", definition.Program.NativeFunctions.Count(n => n.Name.StartsWith("oceanSurfaceWorldHeightPosition", StringComparison.Ordinal)) == 1
            && definition.Program.NativeFunctions.Count(n => n.Name == "oceanSurfaceWorldHeightTangent") == 1,
            "Set and Add retain one position function and one chain-rule tangent function in the same graph.");
        var restored = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
        Check("owned-ir-roundtrip", restored.CanonicalJson == definition.Program.CanonicalJson && restored.IrSha256 == definition.Program.IrSha256,
            "The ordinary typed graph restores through the existing owned IR, without a recipe-specific schema.");

        var numeric = new RenderShaderBuilder(RenderShaderKind.Compute); var ng = numeric.Graph;
        var numericSurface = OceanSurfaceAuthoring.AddWorldHeight(numeric, Surface(numeric), ng.Constant(.03f), ng.Constant(new Vector2(.04f, -.05f)));
        var numericNormal = OceanSurfaceAuthoring.Normal(numeric,numericSurface);
        var numericDefinition = numeric.Build("oceanSurfaceNumericFixture", OceanSurfaceAuthoring.HorizontalJacobian(numeric, numericSurface));
        Check("numeric-position-convention", ComputeShaderAuthoring.Generate(numericDefinition.Program).Success
            && numericSurface.Position.Semantic == ShaderSemantic.None && numericNormal.Semantic == ShaderSemantic.None,
            "The existing None-semantic generated-geometry convention is preserved when no explicit world conversion is requested.");

        var local = new RenderShaderBuilder(RenderShaderKind.Compute); var foreign = new RenderShaderBuilder(RenderShaderKind.Compute);
        var localParameter = local.Graph.Input<ShaderFloat2>("uv");
        Reject("foreign-parameter-before-factory", () => recipe.SampleParameter(local, foreign.Graph.Constant(Vector2.Zero)));
        Check("foreign-parameter-no-callback", calls == 1, "Invalid coordinates do not invoke the author's factory.");
        var foreignSurface = Surface(foreign);
        Reject("foreign-result", () => new OceanSurfaceRecipe((_, _) => foreignSurface).SampleParameter(local, localParameter));
        var ownSurface = Surface(local);
        Reject("foreign-gradient", () => OceanSurfaceAuthoring.AddWorldHeight(local, ownSurface, local.Graph.Constant(0f), foreign.Graph.Constant(Vector2.Zero)));
        Reject("normal-tangent-semantic", () => OceanSurfaceAuthoring.Normal(local,
            ownSurface with { TangentX = local.Graph.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal) }));
        Reject("default-result", () => new OceanSurfaceRecipe((_, _) => default(OceanSurfaceExpressions)).SampleParameter(local, localParameter));
        foreach (var kind in new[] { RenderShaderKind.Color, RenderShaderKind.Material })
        {
            var wrongStage = new RenderShaderBuilder(kind);
            Reject("stage-" + kind, () => recipe.SampleParameter(wrongStage, wrongStage.Graph.Constant(Vector2.Zero)));
        }
        Check("legacy-clr-signatures", typeof(OceanGeometryAuthoring).GetMethods().Any(method => method.Name == "Build" && method.GetParameters().Length == 6)
            && typeof(OceanFftSurfaceSampling).GetMethods().Any(method => method.Name == "SampleSurface" && method.GetParameters().Length == 5),
            "Existing geometry construction and FFT surface sampling entry points are unchanged.");
        return checks;
    }
}
