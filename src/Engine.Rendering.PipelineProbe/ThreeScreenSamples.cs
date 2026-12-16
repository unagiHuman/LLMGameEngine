using System.Text.Json;
using Engine.Three.Addons;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeAlphaToCoverage()
    {
        var renderer = new T.WebGLRenderer(new() { antialias = true, samples = 4 });
        var scene = new T.Scene();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 4;
        var quad = new T.PlaneGeometry();
        var hard = new T.MeshLambertMaterial(new() { alphaTest = .4 });
        var soft = new T.MeshLambertMaterial(new() { alphaTest = .4 }) { alphaToCoverage = true };
        const string source = "void main(){ if(gl_FragCoord.x<5.)discard; gl_FragColor=vec4(1.,1.,1.,.5); }";
        var blend = new T.RawShaderMaterial(new() { transparent = true, alphaToCoverage = true, fragmentShader = source });
        scene.add(new T.Mesh(quad, hard), new T.Mesh(quad, soft), new T.Mesh(quad, blend),
            new T.Sprite(new()), new T.Sprite(new(new() { alphaTest = .5, alphaToCoverage = true })));
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var recipes = renderer.CapturePrograms();
        var shaders = recipes.Select(r => ShaderJson.Read(r.Cook().Fragment.CanonicalJson)).ToArray();
        Check("three-coverage-raster", !hard.alphaToCoverage && !new T.ShaderMaterial().alphaToCoverage &&
            recipes[1].Standard!.Raster().ThreeAlphaToCoverage && blend.Forward("raw").RasterState.ThreeAlphaToCoverage,
            "Mesh and raw materials opt in independently of the renderer.");
        Check("three-coverage-variants", !MaterialShaderAuthoring.UsesThreeCoverageCutoff(shaders[0]) &&
            MaterialShaderAuthoring.UsesThreeCoverageCutoff(shaders[1]) && MaterialShaderAuthoring.CastsMaskedShadow(shaders[1]) &&
            !MaterialShaderAuthoring.UsesThreeCoverageCutoff(shaders[3]) && MaterialShaderAuthoring.UsesThreeCoverageCutoff(shaders[4]),
            "Sharing keeps distinct threshold variants for meshes and sprites. Shadow maps retain the hard cutoff.");
        Check("three-coverage-blend", MaterialShaderAuthoring.IsThreeBlendCutout(shaders[2]) &&
            MaterialShaderAuthoring.IsPremultiplied(shaders[2]) && !MaterialShaderAuthoring.CastsMaskedShadow(shaders[2]),
            "A transparent discard retains its test separately from the blended alpha after IR round-trip.");
    }

    private static void CheckThreeScreenSamples()
    {
        CheckThreeAlphaToCoverage();
        static T.WebGLRenderer Scene(T.WebGLRenderer renderer)
        {
            renderer.render(new T.Scene(), new T.PerspectiveCamera());
            return renderer;
        }

        var plain = Scene(new());
        var off = Scene(new(new() { antialias = false }));
        Check("three-screen-default", plain.MainSamples == 0 && !plain.ImplicitFxaa &&
            off.MainSamples == 0 && !off.ImplicitFxaa, "Neither constructor enables AA by default.");

        var profile = new Engine.Three.ThreeCapabilityProfile(2048, 2048, 16, 16, 8, 256, 15, 0);
        foreach (uint count in new uint[] { 1, 2, 4 })
        {
            var budget = new RenderBudgetPolicy { ThreeCapabilities = profile with { ScreenSamples = count } };
            using var scope = T.UseDataBudget(budget);
            var screen = Scene(new(new() { antialias = true }));
            Check($"three-screen-{count}", screen.MainSamples == (count == 1 ? 0 : count) && !screen.ImplicitFxaa,
                "The device chooses the default count independently of maxSamples.");
        }

        foreach (int count in new[] { 0, 2 })
        {
            var renderer = new T.WebGLRenderer(new() { antialias = true, samples = 4 });
            var composer = new EffectComposer(renderer, count == 0 ? null : new T.WebGLRenderTarget(1280, 720, new() { samples = count }));
            composer.addPass(new RenderPass(new T.Scene(), new T.PerspectiveCamera()));
            composer.addPass(new ShaderPass(PostShaders.FXAAShader));
            composer.addPass(new OutputPass());
            composer.render();
            Check($"three-composer-{count}", renderer.MainSamples == count && renderer.ScreenSamples == 4 && !renderer.ImplicitFxaa,
                "Only the target controls the RenderPass input. FXAA remains an explicit pass.");
        }

        static byte[] Save(RenderBudgetPolicy budget)
        {
            using var bytes = new MemoryStream();
            using (var writer = new Utf8JsonWriter(bytes)) budget.WriteTo(writer);
            return bytes.ToArray();
        }
        var old = Save(new RenderBudgetPolicy { ThreeCapabilities = profile });
        using var document = JsonDocument.Parse(old);
        var restored = RenderBudgetPolicy.Read(document.RootElement);
        using var legacy = T.UseDataBudget(restored);
        var explicitMsaa = Scene(new(new() { antialias = true, samples = 4 }));
        Check("three-screen-legacy", old.SequenceEqual(Save(restored)) && Scene(new()).ImplicitFxaa &&
            Scene(new(new() { antialias = true })).ImplicitFxaa && !Scene(new(new() { antialias = false })).ImplicitFxaa &&
            explicitMsaa.MainSamples == 4 && !explicitMsaa.ImplicitFxaa, "Saved v1 plans retain their AA decisions and wire format.");
    }
}
