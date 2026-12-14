using System.Numerics;
using Engine.Three.Addons;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeExhibitMaterials()
    {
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
            Update();
            Check(test, renderer.lastDiagnostic?.Contains(code, StringComparison.Ordinal) == true &&
                ReferenceEquals(changed, renderer.SceneLighting!.RectAreaLights.Single()), renderer.lastDiagnostic ?? "No rejection");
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
        Update();
    }
}
