using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // The old Forward reservation admits this Plan, but its Deferred prefix pushes
    // the complete Graph beyond 64 resources. Rejection must preserve a warm owner.
    private static void DeferredGraphBudgetCheck(RenderAuthoringJob job, PipelineDevelopmentSession session,
        ShaderDevelopmentCooker cooker, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        RenderSceneFrame scene)
    {
        var profile = new RenderTargetProfile("windows-deferred-budget", 1, "windows", ["deferred-surface-v1"]);
        var build = job.Build(c =>
        {
            var sun = RenderLight.Directional("budget-sun", Vector3.UnitZ, Vector3.One, 1, castShadow: true);
            var map = c.DirectionalShadow("budget-map", "world", sun, ShadowProjection, 16, .001f, 0);
            var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
            lighting.SetLighting(new([sun]));
            var shadow = lighting.Shadow("budgetShadow", map);
            var radiance = MaterialLighting.Direct(lighting.Graph, lighting.Surface, shadow);
            for (int i = 0; i < 4; i++)
            {
                var cube = lighting.Cube("budgetCube" + i, ConstantCube(new(.01f, .02f, .03f)));
                radiance = lighting.Graph.Add(radiance, lighting.Graph.Rgb(lighting.Graph.SampleCube(cube,
                    lighting.Graph.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), lighting.Graph.Constant(0f))));
            }
            var root = c.Deferred("budget-geometry", "world", "view", lighting.BuildRadiance("budgetLighting", radiance));
            var history = c.Resources.History("budget-history");
            var output = root.Color;
            for (int i = 0; i < 15; i++)
            {
                var b = new RenderShaderBuilder();
                var value = b.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
                if (i < 13)
                {
                    var uv = b.Graph.Input<ShaderFloat2>("uv");
                    var texture = b.Texture("budgetTexture", new Texture2DAsset(1, 1, [(byte)(i + 1), 2, 3, 255]));
                    value = b.Graph.Multiply(value, b.Graph.Sample(texture, uv, b.Graph.Constant(0f)));
                    if (i == 0)
                        value = b.Graph.Lerp(value, b.Graph.Sample(b.History("previous", history), uv,
                            b.Graph.Constant(0f)), b.Graph.Constant(.1f));
                }
                output = c.Color("budget" + i, output, b.Build("budgetColor", value));
            }
            c.Resources.StoreHistory(history, output);
            return output;
        }, profile, session.Capabilities, defaultSurface: session.MaterialPackage!.Fragment);
        Check("df-graph-budget-public-plan", build.Succeeded, "Public Job builds fifteen Shader passes, thirteen independent Textures, one History and a Tone-only profile. "+string.Join("; ",build.Diagnostics.Select(d=>d.Code+": "+d.Message)));
        var plan = build.RequirePlan();
        var passes = plan.Inspect();
        int shaders = passes.Count(p => p.ShaderCacheKey is not null);
        int textures = passes.SelectMany(p => p.Samples).Where(s => s.Kind == "texture2D").Select(s => s.Resource).Distinct(StringComparer.Ordinal).Count();
        int histories = plan.InspectHistory().Length;
        int oldReservation = 18 + passes.Length + shaders + 2 * histories + textures;
        var deferred = plan.Deferred!;
        int postResources = 6 + passes.Length + shaders + 2 * histories + textures;
        int prefixResources = deferred.Layout.ColorAttachmentCount + 2 + 2 + (deferred.Binding.Lighting is null ? 0 : 1)
            + deferred.Binding.Cubes.Count + (deferred.Binding.Shadows.Count == 0 ? 0 : 2);
        Check("df-graph-budget-old-boundary", passes.Length == 16 && shaders == 15 && textures == 13 && histories == 1
            && oldReservation == 64 && postResources + prefixResources == 66,
            "The legal old reservation is exactly 64; the complete Deferred Graph requires 66 resources.");

        long revision = session.Revision;
        var oldResources = session.Resources();
        var oldGeometry = session.InspectDeferredGeometry();
        var oldLighting = session.InspectDeferredLighting();
        var oldHistory = session.InspectColorHistory();
        Check("df-graph-budget-warm-owner", oldHistory.Length > 0 && oldHistory.All(h => h.Valid && h.Frames > 0),
            "The rejected candidate is tested against an already warm accepted renderer.");
        int cooked = cooker.CookCount;
        var rejected = session.TryApplyAuthoring(revision, plan, settings, effects, scene, "world", build.MaterialPrograms);
        Check("df-graph-budget-constructor-refusal", !rejected.Applied && rejected.Code == "GRAPH_BOUNDS" && cooker.CookCount == cooked,
            "The complete Graph is refused during candidate construction; applying owned products performs no Cook.");
        var keptGeometry = session.InspectDeferredGeometry();
        Check("df-graph-budget-keeps-owner", session.Revision == revision && session.Resources() == oldResources
            && keptGeometry.Id == oldGeometry.Id && keptGeometry.SceneId == oldGeometry.SceneId && keptGeometry.ViewId == oldGeometry.ViewId
            && keptGeometry.Width == oldGeometry.Width && keptGeometry.Height == oldGeometry.Height && keptGeometry.LayoutSha256 == oldGeometry.LayoutSha256
            && keptGeometry.LogicalBytes == oldGeometry.LogicalBytes && keptGeometry.AllocationBytes == oldGeometry.AllocationBytes
            && keptGeometry.MemoryBudget == oldGeometry.MemoryBudget && keptGeometry.DrawRevision == oldGeometry.DrawRevision
            && keptGeometry.DrawCalls == oldGeometry.DrawCalls && keptGeometry.CompletedSubmission == oldGeometry.CompletedSubmission
            && keptGeometry.Images.SequenceEqual(oldGeometry.Images) && keptGeometry.ProgramCacheKeys.SequenceEqual(oldGeometry.ProgramCacheKeys)
            && session.InspectDeferredLighting() == oldLighting
            && session.InspectColorHistory().SequenceEqual(oldHistory),
            "Revision, native producer identities, resource accounting and warm History remain exactly unchanged without capturing the old renderer.");
        Check("df-graph-budget-constructor-teardown-unobserved", rejected.CandidateTeardown is null && rejected.PreviousTeardown is null,
            "A constructor failure returns no candidate object, so its teardown is explicitly unobserved here; static review confirms the constructor Dispose path.");

        var draw = session.Draw(scene.ToForwardFrameInput());
        var continuedHistory = session.InspectColorHistory();
        Check("df-graph-budget-old-draw-continues", draw.ColorRgba.Length == 0 && !session.Resources().Poisoned
            && continuedHistory.Length == oldHistory.Length && continuedHistory.Zip(oldHistory, (current, previous) => current.Frames == previous.Frames + 1).All(v => v)
            && session.InspectDeferredLighting().Revision == oldLighting.Revision + 1 && session.Revision == revision,
            "After rejection the accepted renderer still draws with no image readback and advances its own History once.");
    }
}
