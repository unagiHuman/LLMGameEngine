using Engine.Three.Addons;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeSampling()
    {
        var scene = new T.Scene();
        var camera = new T.PerspectiveCamera(50, 1, 1, 101);
        camera.position.z = 5;
        var ssaa = new SSAARenderPass(scene, camera);
        var taa = new TAARenderPass(scene, camera);
        Check("three-aa-defaults", ssaa.sampleLevel == 4 && ssaa.unbiased && ssaa.clearAlpha == 0 &&
            taa.sampleLevel == 0 && !taa.accumulate && taa.accumulateIndex == -1, "16 spatial samples, temporal off.");
        for (int level = 0; level <= 5; level++)
        {
            ssaa.sampleLevel = level;
            var samples = ssaa.Capture();
            float sum = 0;
            for (int i = 0; i < samples.Count; ++i)
            {
                sum += samples.Weight(i);
                if (samples.Offset(i) is { X: < -.5f or >= .5f } or { Y: < -.5f or >= .5f })
                    throw new InvalidOperationException("Sample outside the pixel");
            }
            Check("three-aa-level-" + level, samples.Count == 1 << level && sum == 1, "Normalized subpixel pattern.");
        }
        ssaa.unbiased = false;
        Check("three-aa-equal", ssaa.Capture().Weight(0) == 1f / 32 && ssaa.Capture().Offset(31) == new System.Numerics.Vector2(3, 7) / 16,
            "Last point and equal weights.");
        void Reject(string code, string hint, Action action)
        {
            try { action(); }
            catch (RenderContractException error) when (error.Code == code && error.Message.Contains(hint, StringComparison.Ordinal))
            {
                Check(code, true, error.Message);
                return;
            }
            throw new InvalidOperationException("Expected " + code);
        }
        Reject("THREE_SAMPLE_CAMERA", "OrthographicCamera", () => _ = new SSAARenderPass(scene, scene));
        Reject("THREE_CLEAR_COLOR", "clearAlpha", () => new SSAARenderPass(scene, camera, 0, double.NaN).Capture());
        var ortho = new T.OrthographicCamera(-2, 2, 1, -1, .1, 100);
        var spatial = new SSAARenderPass(scene, ortho, 0x245080, .5);
        var clear = spatial.Capture() with { Srgb = true };
        Check("three-aa-clear", Math.Abs(clear.ScreenClear.Z - 64f / 255) < 1e-6f && clear.LinearClear.Z < clear.ScreenClear.Z,
            "Screen and target clear colors are premultiplied in their respective color spaces.");
        var flatRenderer = new T.WebGLRenderer();
        var flatScene = new T.Scene();
        flatScene.add(new T.Mesh(new T.PlaneGeometry(), new T.MeshBasicMaterial()));
        var flatComposer = new EffectComposer(flatRenderer);
        flatComposer.addPass(new SSAARenderPass(flatScene, ortho));
        flatComposer.addPass(new OutputPass());
        flatRenderer.setAnimationLoop(() => flatComposer.render());
        flatRenderer.CapturePrograms();
        Check("three-ssaa-orthographic", flatRenderer.Setup(new RenderSceneBuilder()).Orthographic,
            "The sample pass owns a single orthographic main draw.");
        var skipped = new ThreeSampleFrame(2, true, default, 16) { Generation = 2 };
        Check("three-taa-resume", skipped.Resume(2, 8) is { Count: 12, Start: 8, End: 20 } &&
            skipped.Resume(1, 20) is { Count: 24, Start: 0, End: 20 } &&
            skipped.Resume(2, 20).Count == 0, "Dropped updates, restarted sequence and duplicate presentation.");
        Reject("THREE_CSM_CASCADES", "1..", () => _ = new CSM(new() { camera = camera, parent = scene, cascades = int.MaxValue }));
        Reject("THREE_CSM_MODE", "practical", () => _ = new CSM(new() { camera = camera, parent = scene, mode = "invalid" }));
        Reject("THREE_CSM_SPLITS", "customSplitsCallback", () => _ = new CSM(new() { camera = camera, parent = scene, mode = "custom" }));
        Reject("THREE_CSM_RANGE", "maxFar", () => _ = new CSM(new() { camera = camera, parent = scene, maxFar = .5 }));
        Reject("THREE_CSM_CAMERA", "PerspectiveCamera", () => _ = new CSM(new() { camera = scene, parent = scene }));
        for (int n = 1; n <= 5; ++n)
        {
            var split = new CSM(new() { camera = camera, parent = scene, cascades = n, maxFar = 100 });
            double first = split.breaks[0];
            split.mode = "uniform";
            split.updateFrustums();
            double linear = split.breaks[0];
            split.mode = "logarithmic";
            split.updateFrustums();
            double log = split.breaks[0];
            split.mode = "custom";
            split.customSplitsCallback = (count, _, _, output) =>
            {
                for (int i = 1; i <= count; ++i) output.Add((double)i / count);
            };
            split.updateFrustums();
            split.update();
            Check("three-csm-splits-" + n, split.lights.Count == n && split.breaks.Count == n &&
                Math.Abs(linear - (.01 + .99 / n)) < 1e-6 && Math.Abs(log - Math.Pow(.01, 1 - 1.0 / n)) < 1e-6 &&
                Math.Abs(first - .5 * (linear + log)) < 1e-6 && split.breaks[0] == 1.0 / n, "Four split modes.");
            split.remove();
        }
        var material = new T.MeshLambertMaterial();
        var plain = new T.MeshLambertMaterial();
        var csm = new CSM(new() { camera = camera, parent = scene, cascades = 5, shadowMapSize = 128, shadowNormalBias = .01 });
        double accepted = csm.breaks[0];
        csm.mode = "custom";
        csm.customSplitsCallback = (_, _, _, output) => output.Add(.5);
        Reject("THREE_CSM_SPLITS", "increasing", csm.updateFrustums);
        Check("three-csm-split-retention", csm.breaks.Count == 5 && csm.breaks[0] == accepted, "Invalid custom splits leave the fitted intervals intact.");
        csm.mode = "practical";
        csm.setupMaterial(material);
        var imported = new T.MeshStandardMaterial(new ForwardMaterial("native", System.Numerics.Vector4.One, 0, 1,
            [255, 255, 255, 255], new string('0', 64), "native"), "native");
        csm.setupMaterial(imported);
        Reject("THREE_CSM_MATERIAL", "MeshStandardMaterial", () => _ = new T.ThreeForwardMaterial(imported, null, false));
        scene.add(new T.Mesh(new T.BoxGeometry(), material) { castShadow = true, receiveShadow = true },
            new T.Mesh(new T.PlaneGeometry(), plain));
        csm.lightDirection.set(0, 0, 0);
        Reject("THREE_CSM_DIRECTION", "lightDirection", csm.update);
        csm.lightDirection.set(1, -1, 0).normalize();
        csm.update();
        var helper = new CSMHelper(csm) { displayFrustum = false };
        helper.update();
        Check("three-csm-helper", helper.shadowLines.Length == 5 && helper.shadowLines[0].visible &&
            helper.shadowLines[0].geometry.attributes.position.count == 24 && !helper.cascadePlanes[0].visible,
            "Light volumes can be inspected without frustum planes.");
        helper.dispose();

        var renderer = new T.WebGLRenderer();
        renderer.shadowMap.enabled = true;
        var composer = new EffectComposer(renderer);
        var fallback = new RenderPass(scene, camera) { enabled = false };
        composer.addPass(fallback);
        composer.addPass(taa);
        composer.addPass(new OutputPass());
        taa.sampleLevel = 2;
        taa.accumulate = true;
        renderer.setAnimationLoop(() => { csm.update(); composer.render(); });
        var programs = renderer.CapturePrograms();
        Check("three-csm-receivers", programs.Count(p => p.Cook().Fragment.Parameters.Any(v => v.Name == "threeCascadeGroup")) == 1 &&
            renderer.SceneLighting!.LocalShadows.Count == 5 && taa.accumulateIndex == -1, "Cook distinguishes setupMaterial and consumes no samples.");
        static float OrderedSun(ForwardSceneLighting lighting) => BitConverter.ToSingle(lighting.BufferData[12..]);
        Check("three-csm-indexed", OrderedSun(renderer.SceneLighting!) == 5 &&
            programs.Count(p => p.Cook().Fragment.EntryPoint.Contains(MaterialShaderAuthoring.IndexedSunMarker, StringComparison.Ordinal)) == 1,
            "Only the registered receiver selects a single interval from a complete sun.");
        var builder = new RenderSceneBuilder();
        builder.AddCamera("main", renderer.Setup(builder));
        var host = new ThreePresentation();
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
        ThreeSampleFrame Frame(int i)
        {
            var view = host.Update(renderer, builder, i * 16, static (_, _, _) => { });
            renderer.UpdatePostValues(static (_, _, _) => { });
            var frame = host.Build(builder, view, hash, hash, i, false, false, false);
            return frame.Camera.ThreeSamples!.Value;
        }
        Check("three-taa-start", Frame(1).Count == 8 && taa.accumulateIndex == 4 && Frame(2).Count == 4 &&
            taa.accumulateIndex == 8, "Hold preview only in the first frame.");
        var old = renderer.SceneLighting;
        csm.fade = true;
        csm.updateFrustums();
        for (int i = 3; i <= 8; ++i) Frame(i);
        Check("three-taa-hold", Frame(9).Count == 0 && taa.accumulateIndex == 32 && renderer.SceneLighting != old, "Held after 32. Fade updates the light buffer.");
        Check("three-csm-overlap", OrderedSun(renderer.SceneLighting!) == 0, "Fade restores the overlapping light loop without a new Cook.");
        taa.accumulateIndex = -1;
        Check("three-taa-reset", Frame(10).Start == 0 && taa.accumulateIndex == 4, "Explicit restart.");
        taa.accumulate = false;
        Check("three-taa-off", Frame(11).Count == 4 && taa.accumulateIndex == -1, "Spatial mode resets the temporal index.");
        for (int i = 12; i < 64; ++i) Frame(i);
        for (int mode = 0; mode < 3; ++mode)
        {
            taa.accumulate = mode != 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 64; i < 192; ++i)
            {
                if (mode == 2)
                {
                    // Reuse the same cooked composer across a spatial frame, a
                    // preview, one more temporal sample and a full restart.
                    int phase = i & 3;
                    taa.accumulate = phase != 0;
                    taa.sampleLevel = phase switch { 1 => 2, 3 => 5, _ => 0 };
                    if (phase == 3) taa.accumulateIndex = -1;
                    var frame = Frame(i);
                    if (frame.Count != (phase switch { 1 => 8, 3 => 64, _ => 1 }) ||
                        taa.accumulateIndex != (phase switch { 0 => -1, 1 => 4, 2 => 5, _ => 32 }))
                        throw new InvalidOperationException("Sampling controls did not update the submitted frame.");
                    continue;
                }
                if (mode != 0 && taa.accumulateIndex == 32) taa.accumulateIndex = -1;
                Frame(i);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("three-sampling-allocation-" + mode, bytes == 0 && renderer.rejectedFrames == 0,
                $"128 warmed composer, five-cascade update, post values and presentation frames: {bytes} B.");
        }
        taa.sampleLevel = 2;
        fallback.enabled = true;
        taa.enabled = false;
        var direct = renderer.Update(builder, 3800, static (_, _, _) => { });
        Check("three-sample-switch", direct.ThreeSamples is null && taa.accumulateIndex == 32 && renderer.frameRejection is null,
            "Ordinary draw keeps the temporal count.");
        taa.enabled = true;
        fallback.enabled = false;
        Check("three-sample-restore", Frame(239).Count == 0, "Reactivating the previous draw plan preserves the sum.");
        taa.accumulateIndex = -2;
        var rejected = renderer.Update(builder, 4000, static (_, _, _) => { });
        Check("THREE_TAA_INDEX", rejected.ThreeSamples is { End: 32 } && taa.accumulateIndex == -2 &&
            renderer.frameRejection?.Contains("accumulateIndex = -1", StringComparison.Ordinal) == true,
            renderer.frameRejection ?? "missing rejection");
        taa.accumulateIndex = -1;
        csm.setupMaterial(plain);
        renderer.Update(builder, 4016, static (_, _, _) => { });
        Check("THREE_CSM_VARIANT", renderer.frameRejection?.Contains("THREE_CSM_VARIANT", StringComparison.Ordinal) == true,
            renderer.frameRejection ?? "missing rejection");
        csm.remove();
        csm.dispose();
        Check("three-csm-remove", scene.children.Count == 2 && material.CascadeOwner is null && plain.CascadeOwner is null,
            "Lights, targets and material registrations removed.");
    }
}
