using Engine.Rendering;
using System.Text.RegularExpressions;

namespace Engine.Three;

public static partial class THREE
{
    internal static partial class ThreeGlsl3
    {
        // Leave the output declarations and their identifiers intact for the typed GLSL compiler.
        internal static string MultipleFragment(string source)
            => Varyings(source, "in");

        [GeneratedRegex(@"\blayout\s*\(\s*location\s*=\s*(\d+)\s*\)\s*out\s+(?:(?:highp|mediump|lowp)\s+)?vec4\s+(\w+)\s*;")]
        private static partial Regex LocatedOutput();

        internal static string[] MultipleOutputs(string source)
        {
            if (!source.Contains("layout", StringComparison.Ordinal)) return [];
            var code = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\n]*", " ");
            var outputs = LocatedOutput().Matches(code);
            if (outputs.Count < 2) return [];
            var names = new string[outputs.Count];
            foreach (Match output in outputs)
            {
                if (outputs.Count > 4 || !int.TryParse(output.Groups[1].Value, out int location) ||
                    (uint)location >= names.Length || names[location] != null)
                    throw new RenderContractException("THREE_GLSL3_OUTPUT",
                        "Use two to four distinct layout(location=i) out vec4 declarations, starting at zero without gaps. Set WebGLRenderTarget count to the same number.");
                names[location] = output.Groups[2].Value;
            }
            return names;
        }
    }

    public sealed partial class WebGLRenderer
    {
        internal string[] RasterNames { get; private set; } = [];

        private static void CheckAttachments(WebGLRenderTarget target)
        {
            foreach (var color in target.textures)
            {
                color.CheckSampler("WebGLRenderTarget.textures");
                if (color.Layout != target.texture.Layout)
                    throw new RenderContractException("THREE_TARGET_MRT_SAMPLER",
                        "Use the same filter, wrapping and mip settings on every color attachment.");
            }
        }

        // Color schedules can redirect the primary attachment, but cannot rebind a
        // compiled RasterOutput or change a compute output set during playback.
        private void CheckMrtPlan(ThreeDraw[] draws)
        {
            foreach (var draw in draws)
                if (draw.Target is { textures.Count: > 1 } target &&
                    !cookDraws.Any(original => CanonTarget(original.Target) == CanonTarget(target) && original.Material == draw.Material))
                    throw new RenderContractException("THREE_TARGET_MRT_VIEW",
                        "Keep the cooked MRT producer. Use a single-output target for optional fullscreen passes.");
            foreach (var slot in samplerSlots)
            {
                var (_, name, texture, _) = slot;
                var current = SlotValue(slot);
                if (CanonTexture(current) != CanonTexture(texture) && (texture is RenderTargetTexture { Target.textures.Count: > 1 } ||
                    current is RenderTargetTexture { Target.textures.Count: > 1 }))
                    throw new RenderContractException("THREE_TARGET_MRT_SAMPLER",
                        $"Keep the cooked attachment for '{name}'. Bind textures[i] to separate uniforms and select in the shader.");
            }
        }

        private void CheckMultipleOutputs()
        {
            RasterNames = [];
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                int count = draw.Target?.textures.Count ?? 1;
                if (draw.Material is { } quad && Math.Max(1, quad.OutputNames.Length) != count)
                    throw OutputCount(draw.Id, count, quad);
                if (count == 1) continue;
                var target = draw.Target!;
                CheckAttachments(target);
                if (target.format != RGBAFormat ||
                    draw.Material != null && i >= mainDraw)
                    throw new RenderContractException("THREE_TARGET_MRT_FORMAT",
                        $"{draw.Id}: use RGBAFormat. Draw FullScreenQuad MRT before scene draws, or render MRT in the main scene.");
                if (draw.Scene is not null && draw.AttachmentGroup is null && (i < mainDraw || usesOffscreenCameras || cookedCube != null))
                    throw new RenderContractException("THREE_TARGET_MRT_VIEW",
                        "Draw raster MRT in one opaque main scene without additional views or cube capture. Read its textures in a following FullScreenQuad.");
            }

            int expected = declaration[mainDraw].Target?.textures.Count ?? 1;
            foreach (var recipe in recipeOrder)
            {
                var names = recipe.Material.OutputNames;
                if (names.Length == 0) continue;
                if (expected == 1 && declaration.Any(d => d.AttachmentGroup != null && d.Target!.textures.Count == names.Length))
                {
                    if (recipe.Material.UsesTranslucentProgram)
                        throw new RenderContractException("THREE_TARGET_MRT_MATERIAL", "Use an opaque shader for multiple color outputs.");
                    continue;
                }
                if (names.Length != expected) throw OutputCount(recipe.Id, expected, recipe.Material);
                if (recipe.Material.UsesTranslucentProgram || RasterNames.Length != 0 && !RasterNames.Skip(1).SequenceEqual(names.Skip(1)))
                    throw new RenderContractException("THREE_TARGET_MRT_MATERIAL",
                        "Use opaque materials and the same output names at locations 1 and above in the main view.");
                RasterNames = names;
            }
            if (expected > 1 && RasterNames.Length == 0)
                throw new RenderContractException("THREE_TARGET_MRT_OUTPUT",
                    $"The main target has count = {expected}. Supply a GLSL3 ShaderMaterial with layout(location=0) through {expected - 1} out vec4, or set count = 1.");
        }

        private static RenderContractException OutputCount(string id, int count, ShaderMaterial shader)
            => new("THREE_TARGET_MRT_OUTPUT",
                $"{id} writes {Math.Max(1, shader.OutputNames.Length)} outputs but the target has {count}. " +
                "Match WebGLRenderTarget count to GLSL3 layout(location=i) out vec4 declarations. Read textures[i] in a separate draw and use one output for the screen.");
    }
}
