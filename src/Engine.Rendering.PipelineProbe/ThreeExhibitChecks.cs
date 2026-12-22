using System.Numerics;
using Engine.Three.Addons;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeExhibitMaterials()
    {
        CheckThreeScreenEffects(false);
        CheckThreeScreenEffects(true);
        CheckThreeSampling();
        CheckThreeAnisotropy();
        CheckThreePerCallQuads();
        CheckThreeSkippedChain();
        CheckThreeSceneMove();
        RectAreaLightUniformsLib.init();
        var renderer = new T.WebGLRenderer();
        renderer.shadowMap.enabled = true;
        var scene = new T.Scene();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 6;
        var panel = new T.RectAreaLight(0xffffff, 2, 3, 1);
        panel.position.set(0, 3, -4);
        panel.lookAt(0, 0, 0);
        var glass = new T.MeshPhysicalMaterial(new() { transmission = 1, thickness = .36, ior = 1.52 });
        var thin = new T.MeshPhysicalMaterial(new() { transmission = 1 });
        scene.add(panel, new T.Mesh(new T.BoxGeometry(), glass), new T.Mesh(new T.BoxGeometry(), thin));
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var programs = renderer.CapturePrograms().Select(r => r.Cook().Fragment).ToArray();
        var thick = programs.Single(MaterialSceneSampling.ReadsColor);
        Check("three-volume-ir", programs.Length == 2 && !MaterialSceneSampling.UsesFrame(thick) &&
            ShaderJson.Read(thick.CanonicalJson).IrSha256 == thick.IrSha256,
            "Only positive thickness reads opaque HDR color, with one environment push block.");
        var read = thick.Nodes.Single(n => n.Name == MaterialSceneSampling.Color);
        Check("three-volume-mips", MaterialSceneSampling.UsesVolumeMips(thick) &&
            thick.Nodes[read.Arguments[1]].Name == MaterialSceneSampling.VolumeBlur &&
            programs.Count(MaterialSceneSampling.UsesVolumeMips) == 1,
            "The refracted read retains the mapped roughness and IOR dependency. Thin glass has no snapshot.");
        var restored = ShaderJson.Read(thick.CanonicalJson);
        Check("three-volume-resolve", MaterialSceneSampling.UsesResolvedVolume(restored) &&
            programs.Count(MaterialSceneSampling.UsesResolvedVolume) == 1 &&
            restored.Nodes.Any(n => n.Name == "threeVolumeDfg") &&
            MaterialSceneSampling.ResolvedVolumeBinding != MaterialSceneSampling.ColorBinding,
            "Thick glass selects its own multisampled background and split-sum reflection after IR round-trip.");
        var profile = new T.LatheGeometry([new(1, 0), new(1, 3), new(5, 3)], 8);
        var normal = profile.attributes.normal!;
        Check("three-lathe-profile", Math.Abs(normal.getY(1) + .8) < 1e-6 && Math.Abs(normal.getZ(1) - .6) < 1e-6,
            "The slope of a profile with unequal adjacent edges follows its centered tangent.");
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        void Update() => renderer.Update(builder, 0, (_, _, _) => { });
        Update();
        var first = renderer.SceneLighting!.RectAreaLights.Single();
        Check("three-rectangle-facing", panel.isRectAreaLight && first.Width == 3 && first.Height == 1 &&
            Vector3.Distance(Vector3.Cross(first.Up, first.Right), new Vector3(0, -.6f, .8f)) < 1e-5f,
            "Local -Z points to the lookAt target.");
        panel.width = 4;
        panel.rotation.y += .3;
        glass.thickness = .2;
        Update();
        var changed = renderer.SceneLighting!.RectAreaLights.Single();
        Check("three-rectangle-update", first.Width == 3 && changed.Width == 4 && changed.Right != first.Right,
            "Size and orientation invalidate the retained light without mutating the previous frame.");
        void Reject(string test, string code)
        {
            long rejected = renderer.rejectedFrames;
            Update();
            Check(test, renderer.lastDiagnostic?.Contains(code, StringComparison.Ordinal) == true &&
                ReferenceEquals(changed, renderer.SceneLighting!.RectAreaLights.Single()), renderer.lastDiagnostic ?? "No rejection");
            // Hosts print the rejection (GAME_RENDER_REJECTED) from frameRejection and count rejectedFrames.
            Check(test + "-reported", renderer.frameRejection?.StartsWith(code, StringComparison.Ordinal) == true &&
                renderer.rejectedFrames == rejected + 1, renderer.frameRejection ?? "frameRejection is null");
        }
        panel.width = 0;
        Reject("three-rectangle-size", "FORWARD_RECT_AREA_VALUE");
        panel.width = 3;
        panel.castShadow = true;
        Reject("three-rectangle-shadow", "THREE_UNSUPPORTED");
        panel.castShadow = false;
        glass.thickness = -1;
        Reject("three-volume-negative", "THREE_MATERIAL_VALUE");
        glass.thickness = 0;
        Reject("three-volume-variant", "THREE_MATERIAL_VARIANT");
        glass.thickness = .36;
        glass.attenuationDistance = 2;
        Reject("three-volume-attenuation", "THREE_MATERIAL_PARAMETER");
        glass.attenuationDistance = double.PositiveInfinity;
        Update();
        Check("three-frame-rejection-cleared", renderer.frameRejection is null && renderer.rejectedFrames == 5,
            $"An accepted frame clears frameRejection and keeps the count: {renderer.frameRejection} / {renderer.rejectedFrames}");

        var soft = new T.WebGLRenderer();
        soft.shadowMap.enabled = true;
        soft.shadowMap.type = T.PCFSoftShadowMap;
        var cloth = new T.MeshPhysicalMaterial(new() { sheen = 1, side = T.DoubleSide });
        var light = new T.SpotLight(0xffffff, 1) { castShadow = true };
        light.position.set(0, 4, 1);
        light.shadow.bias = -.00025;
        light.shadow.normalBias = .012;
        var room = new T.Scene();
        room.add(light, new T.Mesh(new T.PlaneGeometry(), cloth));
        soft.setAnimationLoop(() => soft.render(room, camera));
        var receiver = soft.CapturePrograms().Single().Cook().Fragment;
        var lights = MaterialShaderAuthoring.ThreePhysicalLights(
            MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-scene-lights.slang"), rectArea: true);
        Check("three-physical-irradiance", MaterialShaderAuthoring.UsesThreePhysicalLighting(receiver) &&
            lights.Contains("source.w == 3 && noIbl", StringComparison.Ordinal) &&
            lights.Contains("forwardRectAreaContribution(base * ((1 - metalness) * diffuseScale)", StringComparison.Ordinal),
            "The Three light variant separates sky irradiance from IBL and scales the area light diffuse term by transmission.");
        var setup = new RenderSceneBuilder();
        setup.AddCamera("soft", soft.Setup(setup));
        soft.Update(setup, 0, (_, _, _) => { });
        var shadow = soft.SceneLighting!.LocalShadows.Values.Single();
        Check("three-soft-spot", receiver.EntryPoint.Contains(MaterialShaderAuthoring.ThreeSoftSpotMarker, StringComparison.Ordinal)
            && shadow.Bias == -.00025f && shadow.NormalBias == .012f &&
            programs.All(p => !p.EntryPoint.Contains(MaterialShaderAuthoring.ThreeSoftSpotMarker, StringComparison.Ordinal)),
            "Spot depth bias and world-space normal offset reach the soft receiver independently.");
    }

    private static void CheckThreeAnisotropy()
    {
        var renderer = new T.WebGLRenderer();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 5;
        var scene = new T.Scene();
        var geometry = new T.PlaneGeometry();
        var map = new T.DataTexture(new byte[] { 128, 255, 128, 0 }, 1, 1);
        var plain = new T.MeshPhysicalMaterial();
        var brushed = new T.MeshPhysicalMaterial(new() { anisotropy = 1, anisotropyRotation = -.25 });
        var fibre = new T.MeshPhysicalMaterial(new() { sheen = .6, anisotropyMap = map });
        foreach (var material in new[] { plain, brushed, fibre }) scene.add(new T.Mesh(geometry, material));
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var recipes = renderer.CapturePrograms();
        var programs = recipes.Select(r => r.Cook()).ToArray();
        Check("three-anisotropy-shapes", programs.Length == 3 &&
            !programs[0].InitialUniforms.ContainsKey("threeMapFactors") &&
            programs[1].InitialUniforms["threeCoat"][3] == 1 &&
            programs[1].InitialUniforms["threeAnisotropyFactors"][3] == -.25f &&
            programs[2].Fragment.Nodes.Any(n => n.Operation == nameof(ShaderOperation.Atan2)) &&
            ShaderJson.Read(programs[2].Fragment.CanonicalJson).IrSha256 == programs[2].Fragment.IrSha256,
            "Isotropic, uniform and mapped physical materials keep distinct shader shapes.");
        var (lights, extras) = MaterialShaderAuthoring.ThreeAnisotropicLighting(
            MaterialEnvironmentShader.LoadEnvironmentBrdf("scene-environment-bindings.slang") +
            MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-scene-lights.slang"),
            MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-physical-extras.slang"));
        Check("three-anisotropy-visibility", lights.Contains("max(gv + gl, 1e-6)", StringComparison.Ordinal) &&
            lights.Contains("any(extras.tangent", StringComparison.Ordinal) &&
            extras.Contains("max(gv + gl, .5)", StringComparison.Ordinal),
            "Only the anisotropic lobe caps grazing visibility. Zero blue still uses the material's tangent frame.");
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        var uniforms = new Dictionary<string, Vector4>();
        void Update() => renderer.Update(builder, 0, (id, name, uniform) =>
        {
            if (id == recipes[2].Id) uniforms[name] = uniform.Value;
        });
        brushed.anisotropy = 0;
        fibre.anisotropy = .75;
        fibre.anisotropyRotation = Math.Tau + .5;
        Update();
        Check("three-anisotropy-values", renderer.lastDiagnostic is null &&
            uniforms["threeCoat"].W == .75f && uniforms["threeAnisotropyFactors"].W == .5f,
            renderer.lastDiagnostic ?? "Strength and rotation update without recooking.");
        void Reject(string name, string code)
        {
            Update();
            Check("three-anisotropy-" + name, renderer.lastDiagnostic?.Contains(code, StringComparison.Ordinal) == true,
                renderer.lastDiagnostic ?? "No rejection");
        }
        brushed.anisotropy = -1;
        Reject("negative", "THREE_MATERIAL_VALUE");
        brushed.anisotropy = 1.01;
        Reject("excess", "THREE_MATERIAL_VALUE");
        brushed.anisotropy = double.NaN;
        Reject("nan", "THREE_MATERIAL_VALUE");
        brushed.anisotropy = 1;
        brushed.anisotropyRotation = double.PositiveInfinity;
        Reject("rotation", "THREE_MATERIAL_VALUE");
        brushed.anisotropyRotation = 0;
        fibre.anisotropyMap = null;
        Reject("removed", "THREE_MATERIAL_VARIANT");
        fibre.anisotropyMap = new T.DataTexture(new byte[4], 1, 1) { colorSpace = T.SRGBColorSpace };
        Reject("srgb", "THREE_MATERIAL_MAP_COLOR_SPACE");
        fibre.anisotropyMap = map;
        plain.anisotropy = .25;
        Reject("variant", "THREE_MATERIAL_VARIANT");
    }

    // One blur material drawn three times per frame, each call with its own input and step (WebGL reads uniforms at the draw).
    private sealed class PerCallQuadScene : T.IScene
    {
        internal static T.Uniform Input = null!;
        internal static T.Vector2 Step = null!;
        internal static T.WebGLRenderTarget? Swapped;
        internal static bool Clears;
        public static T.WebGLRenderer Create()
        {
            var renderer = new T.WebGLRenderer();
            var scene = new T.Scene();
            scene.add(new T.Mesh(new T.BoxGeometry(), new T.MeshBasicMaterial()));
            var camera = new T.PerspectiveCamera(50, 16.0 / 9, .1, 10);
            camera.position.z = 3;
            var main = new T.WebGLRenderTarget(1280, 720, new() { type = T.HalfFloatType });
            T.WebGLRenderTarget Reduced() => new(320, 180, new() { type = T.HalfFloatType, depthBuffer = false });
            var (a, b, c) = (Reduced(), Reduced(), Reduced());
            Input = new T.Uniform(null);
            Step = new T.Vector2();
            var blur = new T.FullScreenQuad(new T.ShaderMaterial(new()
            {
                uniforms = new() { ["tex"] = Input, ["stepUV"] = new(Step), ["unbound"] = new T.Uniform(null) },
                fragmentShader = """
                    uniform sampler2D tex, unbound;
                    uniform vec2 stepUV;
                    void main() { gl_FragColor = texture2D(tex, vUv + stepUV) + texture2D(unbound, vUv); }
                    """
            }));
            var final = new T.FullScreenQuad(new T.ShaderMaterial(new()
            {
                uniforms = new() { ["tColor"] = new(main.texture), ["tGlow"] = new(c.texture) },
                fragmentShader = """
                    uniform sampler2D tColor, tGlow;
                    void main() { gl_FragColor = texture2D(tColor, vUv) + texture2D(tGlow, vUv); }
                    """
            }));
            renderer.setAnimationLoop(milliseconds =>
            {
                renderer.setRenderTarget(main);
                if (Clears) renderer.clear(true, true, false);
                renderer.render(scene, camera);
                double scale = milliseconds == 0 ? 1 : 2;
                foreach (var (input, output, x) in new[] { (main, a, 1.0), (a, b, 2.0), (b, c, 3.0) })
                {
                    Input.value = output == c && Swapped is not null ? Swapped.texture : input.texture;
                    Step.set(x * scale, -x);
                    renderer.setRenderTarget(output);
                    blur.render(renderer);
                }
                renderer.setRenderTarget(null);
                final.render(renderer);
            });
            return renderer;
        }
    }

    private static void CheckThreeScreenEffects(bool ground)
    {
        var renderer = new T.WebGLRenderer();
        var scene = new T.Scene();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 6;
        var mesh = new T.Mesh(new T.BoxGeometry(), new T.MeshBasicMaterial());
        scene.add(mesh);
        var composer = new EffectComposer(renderer);
        var ao = new GTAOPass(scene, camera);
        ReflectorForSSRPass? mirror = null;
        string suffix = ground ? "-ground" : "";
        if (ground)
        {
            camera.position.y = 2;
            mirror = new(new T.PlaneGeometry(8, 8), new() { useDepthTexture = true, resolution = new(1280, 720) }) { visible = false };
            mirror.rotation.x = -Math.PI / 2;
            scene.add(mirror);
        }
        var ssr = new SSRPass(new() { renderer = renderer, scene = scene, camera = camera, selects = [mesh], groundReflector = mirror });
        composer.addPass(new RenderPass(scene, camera));
        composer.addPass(ao);
        composer.addPass(ssr);
        composer.addPass(new OutputPass());
        renderer.setAnimationLoop(() => composer.render());
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        var binding = SceneBuilderBinding(new string('0', 64));
        float gain = -1, opacity = -1;
        SSRPass.Work work = default;
        Action<string?, string, T.ThreeUniformValue> submit = (_, name, v) =>
        {
            if (name == "aoOutput") gain = v.Value.Y;
            if (name == "ray") opacity = v.Value.X;
            if (name == "modeInfo") work = SSRPass.Work.From(v.Value.X, v.Value.Y, v.Value.Z, v.Value.W);
        };
        long Frame(int i)
        {
            ao.blendIntensity = i * .01;
            ssr.opacity = i * .005;
            long start = GC.GetAllocatedBytesForCurrentThread();
            renderer.Update(builder, i * 16, static (_, _, _) => { });
            renderer.UpdateTextures(static (_, _) => { });
            renderer.UpdatePostValues(submit);
            _ = renderer.SceneViews();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
            return bytes;
        }
        for (int i = 0; i < 32; i++) Frame(i);
        long replans = renderer.threeReplans, total = 0;
        for (int i = 1; i <= 64; i++) total += Frame(i);
        Check("three-effects-uniforms" + suffix, gain == .64f && opacity == .32f && renderer.threeReplans == replans &&
            renderer.rejectedFrames == 0, renderer.frameRejection ?? "GTAO and SSR update the existing composer.");
        Check("three-effects-steady" + suffix, total == 0, $"64 updates including composer.render, scene views and post uniforms: {total} B.");
        T.Object3D[] selection = [mesh];
        T.Object3D[] empty = [];
        long edits = renderer.topologyEdits;
        long switchedBytes = 0;
        bool correct = true;
        for (int i = 0; i < 64; i++)
        {
            selection[0] = (i & 8) == 0 ? mesh : camera;
            ssr.selects = (i & 7) switch { 2 or 3 => empty, 4 => null, _ => selection };
            ssr.output = (i & 7) switch
            {
                1 or 3 => SSRPass.OUTPUT.SSR, 5 => SSRPass.OUTPUT.Beauty,
                6 => SSRPass.OUTPUT.Normal, 7 => SSRPass.OUTPUT.Metalness, _ => SSRPass.OUTPUT.Default
            };
            ssr.blur = (i & 1) == 0;
            ssr.bouncing = (i & 3) != 2;
            switchedBytes += Frame(i);
            bool reflects = ssr.selects is null || ssr.selects == selection && selection[0] == mesh;
            correct &= ssr.Normals[mesh].uniforms["normalScale"].rawValue is double scale &&
                scale == (reflects ? .5 : .25);
            correct &= work == ((i & 7) switch
            {
                0 or 4 => new SSRPass.Work(true, true, true, true),
                1 => new SSRPass.Work(true, false, true, true),
                3 => new SSRPass.Work(false, false, true, false),
                6 or 7 => new SSRPass.Work(false, false, false, true),
                _ => default
            });
        }
        Check("three-ssr-switch" + suffix, correct && switchedBytes == 0 && renderer.threeReplans == replans &&
            renderer.topologyEdits == edits && renderer.rejectedFrames == 0,
            $"64 blur/bounce/output/selects changes: {switchedBytes} B, {renderer.threeReplans - replans} replans, {renderer.topologyEdits - edits} edits, {renderer.rejectedFrames} rejected.");
        if (ground) return;
        ao.setSize(640, 360);
        ssr.setSize(640, 360);
        Frame(65);
        Check("three-effects-size", ao.width == 640 && ssr.height == 360 && renderer.rejectedFrames == 0,
            renderer.frameRejection ?? "Resize both normal views after Cook.");

        void Reject(string name, string code, string hint, Action action)
        {
            try { action(); }
            catch (RenderContractException e)
            {
                Check(name, e.Code == code && e.Message.Contains(hint, StringComparison.Ordinal), e.Message);
                return;
            }
            Check(name, false, $"Expected {code}.");
        }
        Reject("three-gtao-variant", "THREE_GTAO_SAMPLES", "Create()", () => ao.updateGtaoMaterial(new() { samples = 32 }));
        Reject("three-gtao-filter", "THREE_GTAO_SAMPLES", "updatePdMaterial", () => ao.updatePdMaterial(new() { samples = 24 }));
        Reject("three-gtao-gbuffer", "THREE_GTAO_GBUFFER", "Omit depthTexture",
            () => new GTAOPass(scene, camera, parameters: new() { depthTexture = new T.DepthTexture(16, 16) }));
        Reject("three-ssr-reflector", "THREE_SSR_GROUND_REFLECTOR_UNSUPPORTED", "groundReflector = null", () => ssr.groundReflector = mesh);
        Reject("three-effects-invalid-size", "THREE_COMPOSER_SIZE", "positive", () => ssr.setSize(0, 720));

        void InvalidChain(bool wrongCamera, bool wrongOwner)
        {
            var owner = new T.WebGLRenderer();
            var chain = new EffectComposer(owner);
            chain.addPass(new RenderPass(scene, camera));
            chain.addPass(new SSRPass(new()
            {
                renderer = wrongOwner ? renderer : owner, scene = scene, camera = wrongCamera ? new T.PerspectiveCamera() : camera
            }));
            owner.setAnimationLoop(() => chain.render());
            owner.Setup(new RenderSceneBuilder());
        }
        Reject("three-effects-camera", "THREE_COMPOSER_CAMERA", "same scene and camera", () => InvalidChain(true, false));
        Reject("three-ssr-owner", "THREE_COMPOSER_OWNER", "EffectComposer renderer", () => InvalidChain(false, true));
    }

    private static void CheckThreePerCallQuads()
    {
        var renderer = T.WebGLRenderer.CreateScene<PerCallQuadScene>();
        var draws = renderer.CaptureDraws();
        var calls = draws.Where(draw => draw.Material is not null && draw.Material.uniforms.ContainsKey("stepUV")).ToArray();
        var reads = calls.Select(draw => renderer.TextureSource(renderer.PassTexture(draw, "tex"), draw)).ToArray();
        var empty = calls.Select(draw => renderer.TextureSource(renderer.PassTexture(draw, "unbound"), draw)).ToArray();
        Check("three-per-call-cook", calls.Length == 3 && reads[0].Kind == T.SourceKind.Main &&
            reads[1].Id == calls[0].Id && reads[2].Id == calls[1].Id && empty.All(source => source.Kind == T.SourceKind.Data),
            "A sampler that is null at the end of Create() binds the texture each call holds in the recording frame; one that stays null keeps the 1x1 default: " +
            string.Join(", ", reads.Select(source => source.Kind + ":" + source.Id)));
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        var values = new Dictionary<(string?, string), Vector4>();
        void Update(double milliseconds)
        {
            renderer.Update(builder, milliseconds, (_, _, _) => { });
            values.Clear();
            renderer.UpdatePostValues((pass, name, value) => values[(pass, name)] = value.Value);
        }
        Update(16);
        bool Steps(float scale) => calls.Select((draw, i) => values.TryGetValue((draw.Id, "stepUV"), out var v) &&
            v.X == (i + 1) * scale && v.Y == -(i + 1)).All(ok => ok);
        Check("three-per-call-values", renderer.frameRejection is null && Steps(2),
            renderer.frameRejection ?? "Each call of one material submits the stepUV it had at its draw: " +
            string.Join(", ", calls.Select(draw => values.GetValueOrDefault((draw.Id, "stepUV")))));
        PerCallQuadScene.Swapped = calls.Select(draw => draw.Target!).First();
        Update(32);
        Check("three-per-call-rebind", renderer.frameRejection?.StartsWith("THREE_COLOR_TARGET_CHAIN", StringComparison.Ordinal) == true &&
            renderer.frameRejection.Contains("'tex'", StringComparison.Ordinal),
            renderer.frameRejection ?? "A call that samples another producer than its cooked call is rejected.");
        PerCallQuadScene.Swapped = null;
        Update(48);
        Check("three-per-call-restored", renderer.frameRejection is null && Steps(2), renderer.frameRejection ?? "Restored calls are accepted.");

        // An explicit clear() resolves the target order at Cook; the calls still keep their own values.
        PerCallQuadScene.Clears = true;
        try
        {
            renderer = T.WebGLRenderer.CreateScene<PerCallQuadScene>();
            calls = renderer.CaptureDraws().Where(draw => draw.Material is not null && draw.Material.uniforms.ContainsKey("stepUV")).ToArray();
            builder = new RenderSceneBuilder();
            builder.AddCamera("view", renderer.Setup(builder));
            Update(16);
            Check("three-per-call-values-after-clear", calls.Length == 3 && renderer.frameRejection is null && Steps(2),
                renderer.frameRejection ?? string.Join(", ", calls.Select(draw => values.GetValueOrDefault((draw.Id, "stepUV")))));
        }
        finally { PerCallQuadScene.Clears = false; }
    }

    // A numerical alternating chain drawn only in the first frame (a bake), then skipped: readers keep the last result.
    private sealed class SkippedChainScene : T.IScene
    {
        public static T.WebGLRenderer Create()
        {
            var renderer = new T.WebGLRenderer();
            var a = new T.WebGLRenderTarget(64, 64, new() { type = T.FloatType });
            var b = new T.WebGLRenderTarget(64, 64, new() { type = T.FloatType });
            var stage = new T.Uniform(0.0);
            var src = new T.Uniform(b.texture);
            var bake = new T.FullScreenQuad(new T.ShaderMaterial(new()
            {
                uniforms = new() { ["src"] = src, ["stage"] = stage },
                fragmentShader = """
                    uniform sampler2D src;
                    uniform float stage;
                    void main() { gl_FragColor = stage < 0.5 ? vec4(vUv, 0.0, 1.0) : texture2D(src, vUv) * 0.5; }
                    """
            }));
            var scene = new T.Scene();
            var camera = new T.PerspectiveCamera(50, 16.0 / 9, .1, 10);
            camera.position.z = 2;
            scene.add(new T.Mesh(new T.PlaneGeometry(2, 1), new T.ShaderMaterial(new()
            {
                uniforms = new() { ["baked"] = new(a.texture) },
                fragmentShader = "uniform sampler2D baked; void main() { gl_FragColor = texture2D(baked, vUv); }"
            })));
            bool dirty = true;
            renderer.setAnimationLoop(() =>
            {
                if (dirty)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        stage.value = i;
                        src.value = i == 1 ? a.texture : b.texture;
                        renderer.setRenderTarget(i == 1 ? b : a);
                        bake.render(renderer);
                    }
                    dirty = false;
                }
                renderer.setRenderTarget(null);
                renderer.render(scene, camera);
            });
            return renderer;
        }
    }

    // A group moved into an override scene for one render each frame and added back (a Three.js shadow pass:
    // shadowScene.add(group); renderer.render(shadowScene, camera); scene.add(group)) keeps the retained scene.
    private sealed class SceneMoveScene : T.IScene
    {
        [ThreadStatic] internal static SceneMoveRig? Building;
        public static T.WebGLRenderer Create() => Building!.Create();
    }

    private sealed class SceneMoveRig
    {
        internal T.WebGLRenderer Renderer = null!;
        internal T.Scene Scene = null!, ShadowScene = null!;
        internal T.Group Group = null!;
        internal readonly RenderSceneBuilder Builder = new();
        private readonly bool move;
        internal T.Object3D? Extra;
        internal int Frame;
        private readonly ForwardBinding binding = SceneBuilderBinding(new string('0', 64));

        internal SceneMoveRig(bool move)
        {
            this.move = move;
            SceneMoveScene.Building = this;
            try { Renderer = T.WebGLRenderer.CreateScene<SceneMoveScene>(); }
            finally { SceneMoveScene.Building = null; }
            Builder.AddCamera("view", Renderer.Setup(Builder));
        }

        internal T.WebGLRenderer Create()
        {
            var renderer = new T.WebGLRenderer();
            (Scene, ShadowScene, Group) = (new() { name = "main" }, new() { name = "shadow" }, new() { name = "group" });
            var depth = new T.MeshBasicMaterial();
            var geometry = new T.BoxGeometry();
            var material = new T.MeshBasicMaterial();
            for (int i = 0; i < 3; i++)
            {
                var mesh = new T.Mesh(geometry, material) { name = "m" + i };
                mesh.position.x = i - 1;
                Group.add(mesh);
            }
            Scene.add(Group);
            ShadowScene.overrideMaterial = depth;
            var target = new T.WebGLRenderTarget(64, 64, new() { depthTexture = new T.DepthTexture(64, 64) });
            var light = new T.OrthographicCamera(-4, 4, 4, -4, .1, 20);
            light.position.set(0, 8, 0);
            light.lookAt(0, 0, 0);
            var camera = new T.PerspectiveCamera();
            camera.position.z = 6;
            renderer.setAnimationLoop(() =>
            {
                Group.rotation.y = .01 * Frame;
                renderer.setRenderTarget(target);
                if (move)
                {
                    ShadowScene.add(Group);
                    if (Extra is not null) ShadowScene.add(Extra);
                    renderer.render(ShadowScene, light);
                    Scene.add(Group);
                    if (Extra is not null) Scene.add(Extra);
                }
                else
                {
                    Scene.overrideMaterial = depth;
                    renderer.render(Scene, light);
                    Scene.overrideMaterial = null;
                }
                renderer.setRenderTarget(null);
                renderer.render(Scene, camera);
            });
            return renderer;
        }

        internal RenderSceneFrame Update()
        {
            Frame++;
            Renderer.Update(Builder, 16.0 * Frame, (_, _, _) => { });
            return Builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
        }

        /// <summary>Engine bytes of one update outside the author callback, as ENGINE_ALLOC counts them.</summary>
        internal long EngineBytes()
        {
            long callback = 0;
            using var observe = RenderCpuPreparationDiagnostics.Observe((phase, _, bytes) =>
            {
                if (phase == RenderCpuPreparationPhase.ThreeAnimationCallback) callback += bytes ?? 0;
            });
            Frame++;
            long before = GC.GetAllocatedBytesForCurrentThread();
            Renderer.Update(Builder, 16.0 * Frame, (_, _, _) => { });
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before - callback;
            // A host submits each accepted frame; the next update patches its rows.
            Builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
            return bytes;
        }
    }

    private static string DrawnRows(RenderSceneFrame frame)
    {
        var scene = frame.ToForwardFrameInput().Scene;
        return string.Join(";", scene.Instances.Select(row => $"{scene.Materials[row.MaterialIndex].Id}@{row.World.M41:F4},{row.World.M43:F4},{row.World.M11:F4}")
            .Order(StringComparer.Ordinal));
    }

    private static void CheckThreeSceneMove()
    {
        var moving = new SceneMoveRig(move: true);
        var still = new SceneMoveRig(move: false);
        for (int i = 0; i < 4; i++) { moving.Update(); still.Update(); }
        long replans = moving.Renderer.threeReplans, edits = moving.Renderer.topologyEdits;
        string movedRows = DrawnRows(moving.Update()), stillRows = DrawnRows(still.Update());
        Check("three-scene-move-same", movedRows == stillRows && moving.Renderer.frameRejection is null,
            moving.Renderer.frameRejection ?? $"The moved group draws the rows of an unmoved scene: {movedRows} / {stillRows}");
        for (int i = 0; i < 16; i++) { moving.EngineBytes(); still.EngineBytes(); }
        long bytes = 0, unmoved = 0;
        for (int i = 0; i < 64; i++) { bytes += moving.EngineBytes(); unmoved += still.EngineBytes(); }
        // Bytes are recorded, not yet required to be 0: this rig's pose updates allocate also without the move (P104 report).
        Check("three-scene-move-steady", moving.Renderer.threeReplans == replans &&
            moving.Renderer.topologyEdits == edits && moving.Renderer.rejectedFrames == 0,
            $"64 frames that move the group out and back: {bytes} engine bytes (unmoved: {unmoved}), replans +{moving.Renderer.threeReplans - replans}, topology edits +{moving.Renderer.topologyEdits - edits}.");
        still.Frame = moving.Frame;
        Check("three-scene-move-world", DrawnRows(moving.Update()) == DrawnRows(still.Update()),
            "A group rotated every frame keeps following its parent after the move back.");
        var extra = new T.Mesh(new T.BoxGeometry(), moving.Group.children.OfType<T.Mesh>().First().material) { name = "extra" };
        moving.Scene.add(extra);
        moving.Extra = extra;
        var added = moving.Update();
        Check("three-scene-move-content", moving.Renderer.topologyEdits > edits && moving.Renderer.frameRejection is null &&
            added.ToForwardFrameInput().Scene.Instances.Count(row => row.SourceEntityId.StartsWith("threeMesh", StringComparison.Ordinal)) >
                DrawnRowsCount(still.Update()),
            moving.Renderer.frameRejection ?? "A mesh added to the moved content rebuilds the retained topology as before.");
        moving.Extra = null;
        moving.Scene.remove(extra);
        moving.Renderer.setAnimationLoop(() =>
        {
            moving.Renderer.setRenderTarget(null);
            moving.ShadowScene.add(moving.Group);
            moving.Renderer.render(moving.Scene, new T.PerspectiveCamera());
        });
        string? rejection = null;
        try { moving.Update(); rejection = moving.Renderer.frameRejection; }
        catch (RenderContractException error) { rejection = error.Message; }
        Check("three-scene-move-changed", rejection is not null, "Content that really changes is still checked: " + rejection);
    }

    private static int DrawnRowsCount(RenderSceneFrame frame) => frame.ToForwardFrameInput().Scene.Instances.Length;

    private static void CheckThreeSkippedChain()
    {
        var renderer = T.WebGLRenderer.CreateScene<SkippedChainScene>();
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        string? rejection = null;
        for (int frame = 1; frame <= 4 && rejection is null; frame++)
        {
            renderer.Update(builder, 16 * frame, (_, _, _) => { });
            rejection = renderer.frameRejection;
        }
        Check("three-skipped-chain", rejection is null && renderer.rejectedFrames == 0,
            rejection ?? "An alternating chain drawn once and then skipped keeps its last result for the readers.");
    }
}
