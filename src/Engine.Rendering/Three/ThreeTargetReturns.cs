using Engine.Rendering;
using System.Text.RegularExpressions;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        // Each interrupted version is a separate view. Readers bind that version, never the
        // attachment being written. The first layer on return restores both color and device
        // depth from the same pixel. The normal view graph owns, budgets and orders the images.
        private sealed record ReturnStep(ThreeDraw Original, WebGLRenderTarget? Version, Scene? Restore,
            Scene? Copy, PerspectiveCamera? CopyCamera, int LoadsFrom);
        private ReturnStep[]? returnSteps;

        private void ResolveTargetReturns()
        {
            if (returnSteps is null)
            {
                int first = commands.FindIndex(draw => draw.Scene != null);
                int last = commands.FindLastIndex(draw => draw.Scene != null);
                // Only resuming a partially drawn attachment needs the raster restore path.
                // Interleaved numerical quads otherwise stay compute passes with their own ABI.
                int i = first + 1;
                while (i <= last && (!commands[i].LoadsTarget || commands[i - 1].Target == commands[i].Target)) i++;
                if (i > last) return;
                returnSteps = BuildReturnSteps(first, last);
            }
            if (returnSteps.Length != commands.Count) throw ReturnError(0, "keep the declared draw count");
            var resolved = new List<ThreeDraw>(commands.Count);
            for (int i = 0; i < commands.Count; i++)
            {
                var step = returnSteps[i];
                var draw = commands[i];
                var original = step.Original;
                if (draw.Target != original.Target || draw.Scene != original.Scene || draw.Material != original.Material ||
                    draw.SceneCamera != original.SceneCamera || draw.LoadsTarget != original.LoadsTarget ||
                    draw.Layout?.Depth != original.Layout?.Depth || draw.Layout?.Sampler != original.Layout?.Sampler ||
                    draw.Layout?.DepthSampler != original.Layout?.DepthSampler || draw.Overlay || draw.ScreenRect != null)
                    throw ReturnError(i, "keep the cooked scene, camera, target and clear order");
                if (draw.Target is { } target)
                {
                    if (target.Disposed) throw ReturnError(i, "use a live target");
                    if (step.Version != null && (!target.depthBuffer || target.format != RGBAFormat ||
                        target.texture.wrapS != ClampToEdgeWrapping || target.texture.wrapT != ClampToEdgeWrapping))
                        throw ReturnError(i, "use a clamped RGBA scene target with depth");
                    target.texture.CheckSampler(draw.Label);
                }
                if (step.LoadsFrom >= 0) CheckLoad(commands, step.LoadsFrom, i);
                if (step.Version is { } version)
                {
                    version.setSize(draw.Layout?.Width ?? viewport.innerWidth, draw.Layout?.Height ?? viewport.innerHeight);
                    draw = draw with { Target = version, Layout = TargetLayout.Capture(version) };
                }
                if (step.Copy is { } copy)
                {
                    var material = draw.Material!;
                    material.CheckAlive();
                    material.CheckLayout();
                    foreach (var name in material.SamplerNames)
                        if (QuadSampler(draw, material, name) != QuadSampler(original, material, name))
                            throw ReturnError(i, $"keep the source of '{name}' fixed for the copy");
                    var camera = step.CopyCamera!;
                    var view = camera.View();
                    var projection = camera.projectionMatrix.value;
                    draw = draw with { Material = null, Scene = copy, FullscreenCopy = true, Camera = camera, View = view, Projection = projection,
                        RenderCamera = camera.Forward(view, projection), QuadSamplers = null, QuadValues = null };
                }
                if (step.Restore is { } restore)
                    resolved.Add(draw with { Scene = restore, LoadsTarget = false, Hidden = null, Materials = null });
                resolved.Add(draw);
            }
            for (int i = 0; i < resolved.Count; i++) resolved[i] = resolved[i] with { Id = Name("threePass", (uint)i), CookIndex = i };
            commands = resolved;
        }

        private ReturnStep[] BuildReturnSteps(int first, int last)
        {
            var steps = commands.Select(draw => new ReturnStep(draw, null, null, null, null, -1)).ToArray();
            for (int i = 1; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (!draw.LoadsTarget || commands[i - 1].Target == draw.Target) continue;
                int from = commands.FindLastIndex(i - 1, other => other.Target == draw.Target);
                if (draw.Target is { samples: > 0 })
                    throw ReturnError(i, "keep multisample scene draws consecutive. A resolved texture cannot restore per-sample color and depth");
                if (from < 0 || draw.Camera is null || draw.Target is { textures.Count: > 1 } ||
                    draw.Target?.depthTexture?.compareFunction != null)
                    throw ReturnError(i, "resume a single-color perspective scene with ordinary depth");
                CheckLoad(commands, from, i);
                var target = draw.Target;
                var version = new WebGLRenderTarget(draw.Layout?.Width ?? viewport.innerWidth,
                    draw.Layout?.Height ?? viewport.innerHeight, new()
                    {
                        type = target?.type ?? FloatType,
                        generateMipmaps = target?.texture.generateMipmaps ?? false,
                        minFilter = target?.texture.minFilter ?? NearestFilter,
                        magFilter = target?.texture.magFilter ?? NearestFilter,
                        depthTexture = new DepthTexture(1, 1, target?.depthTexture?.type ?? FloatType)
                    });
                createdResources?.Targets.Add(version);
                for (int j = from; j >= 0 && commands[j].Target == target; j--)
                {
                    steps[j] = steps[j] with { Version = version };
                    if (!commands[j].LoadsTarget) break;
                }
                string sample = version.texture.generateMipmaps
                    ? "textureLod(savedColor, vUv, 0.0)" : "texture(savedColor, vUv)";
                var restore = FullscreenScene(new()
                {
                    ["savedColor"] = new(version.texture),
                    ["savedDepth"] = new(version.depthTexture!)
                }, $$"""
                    uniform sampler2D savedColor;
                    uniform sampler2D savedDepth;
                    void main() {
                        gl_FragColor = {{sample}};
                        gl_FragDepth = texture(savedDepth, vUv).r;
                    }
                    """);
                steps[i] = steps[i] with { Restore = restore, LoadsFrom = from };
            }
            for (int i = first + 1; i < last; i++)
            {
                var draw = commands[i];
                if (draw.Material is not { } material) continue;
                if (draw.Target is not { textures.Count: 1, depthTexture: null, samples: 0 } || !material.UsesFullscreenVertex() ||
                    material.UsesTranslucentProgram || material.OutputNames.Length != 0 || WritesPartially(material))
                    throw ReturnError(i, "use an opaque single-output FullScreenQuad without discard or depthTexture for the copy");
                CheckCookMaterial(material);
                var uniforms = new Uniforms();
                foreach (var (name, value) in material.uniforms)
                {
                    if (!material.Samplers.ContainsKey(name)) { uniforms.Add(name, value); continue; }
                    var texture = QuadSampler(draw, material, name);
                    if (TextureTarget(texture) is { } input)
                    {
                        int producer = commands.FindLastIndex(i - 1, other => other.Target == input);
                        if (producer < 0 || input == draw.Target)
                            throw ReturnError(i, $"draw a different source target for '{name}' before this copy");
                        if (steps[producer].Version is { } source)
                            texture = texture is DepthTexture ? source.depthTexture! : source.texture;
                    }
                    uniforms.Add(name, new(texture));
                }
                var camera = new PerspectiveCamera(60, 1, .1, 10);
                camera.position.z = 2;
                steps[i] = steps[i] with { Copy = FullscreenScene(uniforms, material.ThreeFragmentSource(false)), CopyCamera = camera };
            }
            return steps;
        }

        private Scene FullscreenScene(Uniforms uniforms, string fragment)
        {
            bool uv = Regex.IsMatch(fragment, @"\bvUv\b");
            if (uv && !Regex.IsMatch(fragment, @"\bvarying\s+vec2\s+vUv\b"))
                fragment = "varying vec2 vUv;\n" + fragment;
            var shader = new ShaderMaterial(new()
            {
                uniforms = uniforms, side = DoubleSide,
                vertexShader = (uv ? "varying vec2 vUv; void main(){ vUv=uv;" : "void main(){") +
                    "gl_Position=vec4(position.xy,0.0,1.0);}",
                fragmentShader = fragment
            });
            createdResources?.Materials.Add(shader);
            var scene = new Scene();
            scene.add(new Mesh(new PlaneGeometry(2, 2), shader) { frustumCulled = false });
            return scene;
        }

        private static RenderContractException ReturnError(int index, string detail)
            => new("THREE_TARGET_RETURN", $"Draw {index + 1}: {detail}. Resume with autoClear = false, the same camera and no overlay background.");
    }
}
