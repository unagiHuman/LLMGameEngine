using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU checks for the branch-sample hint: GLSL ?: and if/else lower to an eager Select, so a sample in either arm always runs.</summary>
internal static class GlslBranchSampleChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("glsl-branch-sample-" + name, passed, detail)); if (!passed) throw new RenderContractException("GLSL_BRANCH_SAMPLE_VERIFY_" + name); }

        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindCube("environment", graph.TextureCube("environment"));
        var color = glsl.CompileMaterial("""
            varying vec3 vNormal;
            varying vec3 vViewDirection;
            uniform samplerCube environment;
            void main() {
                vec3 n = normalize(vNormal);
                vec3 refracted = refract(-normalize(vViewDirection), n, 1.33);
                bool total = dot(refracted, refracted) == 0.0;
                vec3 seen = total ? vec3(0.02, 0.04, 0.04) : texture(environment, refracted).rgb;
                gl_FragColor = vec4(seen, 1.0);
            }
            """, "branch-sample.frag.glsl");
        var branched = graph.BuildSurface("branchSample", GlslOutputs.Material(graph, color));
        string[] sites = ShaderGlslBranchSamples.Sites(branched);
        Check("names-arm-sample", sites.Length == 1 && sites[0].Contains("'environment' at branch-sample.frag.glsl:8", StringComparison.Ordinal),
            "The cube sample in the ?: arm is named with its GLSL line: " + string.Join("; ", sites));
        string hint = ShaderGlslBranchSamples.Hint([branched]);
        Check("hint-fix", hint.Contains("refract()", StringComparison.Ordinal) && hint.Contains("both arms", StringComparison.Ordinal),
            "The hint explains that both arms run and how to give the unused arm a valid direction.");

        var plainGraph = new ShaderGraphBuilder();
        var plainGlsl = GlslInputs.Material(plainGraph, plainGraph.Constant(0f));
        plainGlsl.BindCube("environment", plainGraph.TextureCube("environment"));
        var plain = plainGlsl.CompileMaterial("""
            varying vec3 vNormal;
            uniform samplerCube environment;
            void main() { gl_FragColor = vec4(texture(environment, normalize(vNormal)).rgb, 1.0); }
            """, "plain-sample.frag.glsl");
        var unbranched = plainGraph.BuildSurface("plainSample", GlslOutputs.Material(plainGraph, plain));
        Check("no-hint-without-branch", ShaderGlslBranchSamples.Hint([unbranched]).Length == 0,
            "A sample outside any selection adds no hint, so other non-finite messages stay unchanged.");
        return checks.ToArray();
    }
}
