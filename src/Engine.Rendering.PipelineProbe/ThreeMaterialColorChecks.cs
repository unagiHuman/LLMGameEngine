using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeMaterialColors()
    {
        var renderer = new T.WebGLRenderer { toneMapping = T.ACESFilmicToneMapping };
        var camera = new T.PerspectiveCamera();
        camera.position.z = 4;
        var scene = new T.Scene { fog = new T.FogExp2(0x204060, .125) };
        var quad = new T.PlaneGeometry();
        var linear = new T.DataTexture(new byte[] { 128, 64, 32, 255 }, 1, 1);
        var srgb = new T.DataTexture(new byte[] { 128, 64, 32, 255 }, 1, 1) { colorSpace = T.SRGBColorSpace };
        var sprite = new T.SpriteMaterial(new() { fog = false, map = srgb });
        var points = new T.PointsMaterial(new() { map = linear });
        scene.add(new T.Mesh(quad, new T.MeshStandardMaterial(new() { map = linear })),
            new T.Mesh(quad, new T.MeshStandardMaterial(new() { map = srgb })),
            new T.Points(new T.BufferGeometry().setAttribute("position", new T.Float32BufferAttribute(new float[3], 3)), points),
            new T.Sprite(sprite));
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var recipes = renderer.CapturePrograms();
        var programs = recipes.Select(recipe => recipe.Cook()).ToArray();
        Check("three-map-tagged-srgb",
            !programs[0].Fragment.CanonicalJson.Contains("threePbrDecodeSrgb", StringComparison.Ordinal) &&
            programs[1].Fragment.CanonicalJson.Contains("threePbrDecodeSrgb", StringComparison.Ordinal),
            "Numeric and sRGB data maps with the same storage must not share a decoding program.");
        Check("three-billboard-exp2", programs[2].InitialUniforms["billboardFog"] is [1, 0, 1, .125f] &&
            programs[3].InitialUniforms["billboardFog"] is [1, 0, 1, 0],
            "Points use the scene density and the sprite can opt out.");

        var direct = new T.WebGLRenderer { toneMapping = T.ACESFilmicToneMapping };
        var motes = new T.PointsMaterial(new() { map = srgb, blending = T.AdditiveBlending, depthWrite = false });
        var dusk = new T.Scene { fog = scene.fog };
        dusk.add(new T.Mesh(quad, new T.MeshStandardMaterial()),
            new T.Points(new T.BufferGeometry().setAttribute("position", new T.Float32BufferAttribute(new float[3], 3)), motes));
        direct.setAnimationLoop(() => direct.render(dusk, camera));
        var layers = direct.CapturePrograms().Select(r => r.Cook()).ToArray();
        Check("three-additive-display", !renderer.Display.BlendOnScreen && direct.Display.BlendOnScreen &&
            ThreeForwardFog.Read(layers[0].Fragment.EntryPoint)?.Display == direct.Display &&
            layers[1].InitialUniforms["billboardFog"] is [1, 0, 1, .125f],
            "An additive map uses the same display transfer for the opaque destination and the fogged source.");

        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        void Update() => renderer.Update(builder, 0, (_, _, _) => { });
        sprite.fog = true;
        scene.fog = new T.Fog(0x4090aa, 1, 9);
        Update();
        Check("three-billboard-range", recipes.Skip(2).All(r => r.Cook().InitialUniforms["billboardFog"] is [0, 1, 9, 0]),
            "Switching to range fog updates both materials without changing shaders.");
        scene.fog = null;
        Update();
        Check("three-billboard-clear", recipes.Skip(2).All(r => r.Cook().InitialUniforms["billboardFog"] is [1, 0, 1, 0]),
            "Removing scene fog clears the last fog settings.");
        points.map = srgb;
        Update();
        Check("three-points-map-tag", renderer.lastDiagnostic?.StartsWith("THREE_BILLBOARD_LAYOUT:", StringComparison.Ordinal) == true,
            renderer.lastDiagnostic ?? "Missing billboard rejection.");
        points.map = linear;
        linear.colorSpace = T.SRGBColorSpace;
        Update();
        Check("three-standard-map-tag", renderer.lastDiagnostic?.StartsWith("THREE_MATERIAL_VARIANT:", StringComparison.Ordinal) == true,
            renderer.lastDiagnostic ?? "Missing material rejection.");

        var texture = new Texture2DAsset(1, 1, [128, 64, 32, 255]);
        var source = new ForwardMaterial("import", System.Numerics.Vector4.One, 0, .6f, [255, 255, 255, 255],
            new string('0', 64), "base") { BaseTexture = texture };
        T.WebGLRenderer ImportedScene(ForwardMaterial surface, bool useFog)
        {
            var imported = new T.MeshStandardMaterial(surface, "model.glb");
            var world = new T.Scene { fog = useFog ? new T.FogExp2(0x204060, .125) : null };
            world.add(new T.Mesh(quad, imported));
            var result = new T.WebGLRenderer();
            result.setAnimationLoop(() => result.render(world, camera));
            return result;
        }
        var program = ImportedScene(source, true).CapturePrograms().Single().Cook();
        Check("three-gltf-fog", program.InitialUniforms[MaterialShaderAuthoring.OutputFogSettings] is [1, 0, 1, .125f] &&
            program.Fragment.Nodes.Any(node => node.Name == "sampled"),
            "A fogged base-color import keeps the Forward sample and the scene density.");
        var extra = source with { PbrMaps = new ForwardPbrMaps { Unlit = true } };
        Check("three-gltf-native", ImportedScene(extra, false).CapturePrograms().Single().Id == "threeUnusedSurface",
            "An import without fog keeps its native material.");
        ExpectRetainedFailure("three-gltf-fog-extra", "THREE_GLTF_FOG", () => ImportedScene(extra, true).CapturePrograms());
    }
}
