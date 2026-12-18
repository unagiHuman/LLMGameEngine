using System.Numerics;
using Engine.Three.Addons;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeExhibitMaterials()
    {
        CheckThreeAnisotropy();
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
}
