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
            Scene? Copy, PerspectiveCamera? CopyCamera, int LoadsFrom)
        {
            public Dictionary<string, Texture>? Samples { get; init; }
        }
        private ReturnStep[]? returnSteps;
        private int presentationAfter = -1;
        private Scene? presentationScene;
        private PerspectiveCamera? presentationCamera;
        private Dictionary<(ShaderMaterial Material, string Name), Texture>? versionedInputs;
        private Dictionary<int, (string Group, bool Resume)>? attachmentGroups;

        // Keep the last version under the author's original name. Earlier
        // versions are immutable sampler destinations. Only their raster samples
        // are shared, never the resolved images.
        private bool PlanAttachments(int last)
        {
            var targets = new HashSet<WebGLRenderTarget>();
            var previous = new Dictionary<WebGLRenderTarget, int>();
            for (int i = 0; i <= last; i++)
            {
                var draw = commands[i];
                if (draw.Scene is null || draw.Target is not { } target) continue;
                if (draw.Clear is not null || target.textures.Count > 1 && (target.samples > 0 || i < last) ||
                    previous.TryGetValue(target, out int prior) && (!draw.LoadsTarget || prior + 1 != i))
                    targets.Add(target);
                previous[target] = i;
            }
            if (targets.Count == 0) return false;

            attachmentGroups = new();
            versionedInputs = new();
            returnSteps = commands.Select(draw => new ReturnStep(draw, null, null, null, null, -1)).ToArray();
            var versions = new Dictionary<WebGLRenderTarget, WebGLRenderTarget>();
            var first = new Dictionary<WebGLRenderTarget, string>();
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (draw.Material is null && draw.Target is { } target && targets.Contains(target))
                {
                    first.TryAdd(target, draw.Id);
                    attachmentGroups.Add(i, (first[target], draw.LoadsTarget));
                    var version = target;
                    if (previous[target] != i)
                    {
                        version = new(target.width, target.height, new()
                        {
                            count = target.textures.Count, samples = target.samples, type = target.type, format = target.format,
                            generateMipmaps = target.texture.generateMipmaps, minFilter = target.texture.minFilter,
                            magFilter = target.texture.magFilter, wrapS = target.texture.wrapS, wrapT = target.texture.wrapT,
                            depthTexture = target.depthTexture is { } depth ? new DepthTexture(target.width, target.height, depth.type)
                            {
                                compareFunction = depth.compareFunction, minFilter = depth.minFilter, magFilter = depth.magFilter
                            } : null
                        });
                        foreach (var color in version.textures) color.anisotropy = target.texture.anisotropy;
                        createdResources?.Targets.Add(version);
                        returnSteps[i] = returnSteps[i] with { Version = version };
                    }
                    versions[target] = version;
                }

                if (draw.Material is { } quad) Bind(quad);
                else if (draw.Scene is { } scene)
                    foreach (var mesh in scene.ForwardNodes().Meshes)
                    {
                        if (draw.Hidden?.Contains(mesh) == true) continue;
                        var material = draw.Materials?.GetValueOrDefault(mesh, mesh.material) ?? mesh.material;
                        if (material is not ShaderMaterial shader) continue;
                        if (shader.OutputNames.Length > 1 && shader.OutputNames.Length != (draw.Target?.textures.Count ?? 1))
                            throw OutputCount(draw.Id, draw.Target?.textures.Count ?? 1, shader);
                        Bind(shader);
                    }

                void Bind(ShaderMaterial material)
                {
                    foreach (var name in material.SamplerNames)
                    {
                        var texture = draw.Material is null ? material.SamplerValue(name) : QuadSampler(draw, material, name);
                        if (TextureTarget(texture) is not { } input || !targets.Contains(input)) continue;
                        if (input == draw.Target)
                            throw new RenderContractException("THREE_TARGET_FEEDBACK", $"{draw.Id}/{name} reads its active attachment.");
                        if (!versions.TryGetValue(input, out var source)) throw ReturnError(i, $"draw the source of '{name}' before reading it");
                        Texture selected = texture is RenderTargetTexture color ? source.textures[color.Location] : source.depthTexture!;
                        if (draw.Material is not null)
                        {
                            var samples = returnSteps[i].Samples ?? new Dictionary<string, Texture>();
                            samples[name] = selected;
                            returnSteps[i] = returnSteps[i] with { Samples = samples };
                        }
                        else if (!versionedInputs.TryAdd((material, name), selected) && versionedInputs[(material, name)] != selected)
                            throw ReturnError(i, $"use separate materials for distinct versions of '{name}'");
                    }
                }
            }
            // The last retained destination is still an offscreen image. Keep
            // presentation separate so its guides never overwrite saved samples.
            if (commands[last].Target is { } final && targets.Contains(final))
            {
                presentationAfter = last;
                presentationScene = new Scene();
            }
            return true;
        }

        private void ApplyAttachments()
        {
            var resolved = new List<ThreeDraw>(commands.Count + 1);
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                var step = returnSteps![i];
                if (CanonTarget(draw.Target) != CanonTarget(step.Original.Target) || draw.Scene != step.Original.Scene ||
                    draw.Material != step.Original.Material || draw.LoadsTarget != step.Original.LoadsTarget)
                    throw ReturnError(i, "keep the recorded attachment order");
                if (draw.Material is { } quad)
                {
                    foreach (var name in quad.SamplerNames)
                    {
                        var current = QuadSampler(draw, quad, name);
                        if (draw.Target is not null && TextureTarget(current) == draw.Target)
                            throw new RenderContractException("THREE_TARGET_FEEDBACK", $"{draw.Id}/{name} reads its active attachment.");
                        if (step.Samples?.ContainsKey(name) == true && current != QuadSampler(step.Original, quad, name))
                            throw ReturnError(i, $"keep the cooked version of '{name}'");
                    }
                }
                if (attachmentGroups!.TryGetValue(i, out var group))
                {
                    var version = step.Version ?? draw.Target!;
                    if (step.Version is not null) version.setSize(draw.Layout!.Value.Width, draw.Layout.Value.Height);
                    draw = draw with { Target = version, Layout = TargetLayout.Capture(version), LoadsTarget = false,
                        AttachmentGroup = group.Group, Resume = group.Resume };
                }
                resolved.Add(draw with { CookIndex = resolved.Count });
                if (presentationAfter == i)
                    resolved.Add(draw with { Id = "threePresentation", CookIndex = resolved.Count, Scene = presentationScene,
                        Target = null, Layout = null, AttachmentGroup = null, Resume = false, Clear = null, Hidden = null, Members = null, Materials = null });
            }
            commands = resolved;
        }

        internal Texture VersionedInput(ShaderMaterial shader, string name, Texture original) =>
            versionedInputs?.GetValueOrDefault((shader, name), original) ?? original;

        private Texture? VersionedQuad(ThreeDraw draw, string name)
        {
            if (attachmentGroups is null) return null;
            int slot = draw.CookIndex;
            if (presentationAfter >= 0 && slot > presentationAfter) slot--;
            return returnSteps![slot].Samples?.GetValueOrDefault(name);
        }

        private void ResolveTargetReturns()
        {
            // Quad-only frames still use the renderer's normal presentation and
            // capture path. All intermediate destinations precede that boundary.
            if (commands.Count > 0 && commands[^1].Target is null && commands.All(draw => draw.Scene is null))
            {
                returnSteps ??= commands.Select(draw => new ReturnStep(draw, null, null, null, null, -1)).ToArray();
                if (presentationScene is null)
                {
                    // Skeleton products require a named material. Register it on
                    // a hidden mesh so no background fragments precede the quad.
                    presentationScene = new Scene();
                    var placeholder = new ShaderMaterial(new() { fragmentShader = "void main(){gl_FragColor=vec4(0.0);}" });
                    createdResources?.Materials.Add(placeholder);
                    presentationScene.add(new Mesh(new PlaneGeometry(2, 2), placeholder) { visible = false });
                }
                var camera = presentationCamera ??= new PerspectiveCamera(60, 1, .1, 10);
                var view = camera.View();
                var projection = camera.projectionMatrix.value;
                commands.Insert(commands.Count - 1, new ThreeDraw("threePresentation", null, presentationScene, camera, null, null)
                {
                    CookIndex = commands.Count - 1, View = view, Projection = projection, RenderCamera = camera.Forward(view, projection),
                    Hidden = HiddenMeshes(presentationScene, camera)
                });
                commands[^1] = commands[^1] with { CookIndex = commands.Count - 1 };
                return;
            }
            if (returnSteps is null)
            {
                int first = commands.FindIndex(draw => draw.Scene != null);
                int last = commands.FindLastIndex(draw => draw.Scene != null);
                if (last >= 0 && PlanAttachments(last)) { ApplyAttachments(); return; }
                // Only the default framebuffer has no author-owned target.
                // Preserve its legacy screen restore for interrupted screen layers.
                int i = first + 1;
                while (i <= last && (!commands[i].LoadsTarget || commands[i - 1].Target == commands[i].Target)) i++;
                int overlay = commands.FindIndex(draw => draw.Overlay);
                bool screenCopy = overlay > 0 && commands[overlay - 1] is { Target: null, Material: not null };
                if (i > last && !screenCopy) return;
                returnSteps = BuildReturnSteps(first, last, screenCopy ? overlay - 1 : -1);
            }
            if (returnSteps.Length != commands.Count) throw ReturnError(0, "keep the declared draw count");
            if (attachmentGroups is not null) { ApplyAttachments(); return; }
            var resolved = new List<ThreeDraw>(commands.Count);
            for (int i = 0; i < commands.Count; i++)
            {
                var step = returnSteps[i];
                var draw = commands[i];
                var original = step.Original;
                if (draw.Target != original.Target || draw.Scene != original.Scene || draw.Material != original.Material ||
                    draw.SceneCamera != original.SceneCamera || draw.LoadsTarget != original.LoadsTarget ||
                    draw.Layout?.Depth != original.Layout?.Depth || draw.Layout?.Sampler != original.Layout?.Sampler ||
                    draw.Layout?.DepthSampler != original.Layout?.DepthSampler || draw.Overlay != original.Overlay || draw.ScreenRect != null)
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
                    resolved.Add(draw with { Scene = restore, LoadsTarget = false, Hidden = null, Members = null, Materials = null });
                resolved.Add(draw);
            }
            for (int i = 0; i < resolved.Count; i++) resolved[i] = resolved[i] with { Id = Name("threePass", (uint)i), CookIndex = i };
            commands = resolved;
        }

        private ReturnStep[] BuildReturnSteps(int first, int last, int screenCopy)
        {
            var steps = commands.Select(draw => new ReturnStep(draw, null, null, null, null, -1)).ToArray();
            for (int i = 1; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (!draw.LoadsTarget || commands[i - 1].Target == draw.Target) continue;
                int from = commands.FindLastIndex(i - 1, other => other.Target == draw.Target);
                if (from < 0 || draw.Camera is null || draw.Target is not null)
                    throw ReturnError(i, "resume a single-color perspective scene with ordinary depth");
                CheckLoad(commands, from, i);
                var version = new WebGLRenderTarget(viewport.innerWidth, viewport.innerHeight, new()
                    {
                        type = FloatType, minFilter = NearestFilter, magFilter = NearestFilter,
                    depthTexture = new DepthTexture(1, 1, FloatType)
                    });
                createdResources?.Targets.Add(version);
                for (int j = from; j >= 0 && commands[j].Target is null; j--)
                {
                    steps[j] = steps[j] with { Version = version };
                    if (!commands[j].LoadsTarget) break;
                }
                var restore = FullscreenScene(new()
                {
                    ["savedColor"] = new(version.texture),
                    ["savedDepth"] = new(version.depthTexture!)
                }, $$"""
                    uniform sampler2D savedColor;
                    uniform sampler2D savedDepth;
                    void main() {
                        gl_FragColor = texture(savedColor, vUv);
                        gl_FragDepth = texture(savedDepth, vUv).r;
                    }
                    """);
                steps[i] = steps[i] with { Restore = restore, LoadsFrom = from };
            }
            for (int i = first + 1; i < last; i++)
            {
                var draw = commands[i];
                if (draw.Material is not { } material) continue;
                // Once another camera draws over the composite, the fullscreen
                // color is the initial value of each screen sample. Rasterize it
                // in that same pass so a HUD edge can cover only some samples.
                if ((i != screenCopy && draw.Target is not { textures.Count: 1, depthTexture: null, samples: 0 }) || !material.UsesFullscreenVertex() ||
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
                steps[i] = steps[i] with { Copy = FullscreenScene(uniforms, material.ThreeFragmentSource(i == screenCopy)), CopyCamera = camera };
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
