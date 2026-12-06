using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void RetainedShadowContractChecks()
    {
        const int count = RenderDirectionalShadow.MaximumInstanceLayers + 1;
        var worlds = Enumerable.Repeat(Matrix4x4.Identity, count).ToArray();
        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("tree"))
            .AddMesh(ForwardGeometry.Quad("proxy"))
            .AddOpaqueMaterial("leaves", Vector4.One)
            .AddOpaqueMaterial("depth", Vector4.One)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstance("ordinary", "tree", "leaves", Matrix4x4.Identity, 1);

        var set = new RetainedInstanceSet("forest", "tree", "leaves", worlds, 10)
        {
            Layers = 2,
            ShadowCaster = new("depth", "proxy")
        };
        var invalid = builder.TryEdit(builder.Revision, draft => draft.AddRetainedInstances(
            new RetainedInstanceSet("bad", "tree", "leaves", worlds, 10) { ShadowCaster = new("missing") }));
        Check("retained-shadow-missing-material", !invalid.Applied && invalid.Diagnostics[0].Code == "RETAINED_SHADOW_REFERENCE",
            "A missing caster material is rejected before accepting the set.");
        builder.AddRetainedInstances(set);
        var view = new RenderView2D("secondary", ForwardCamera.Patch, RenderViewExtent.Fixed(16, 16), Layers: 2);
        var views = new RenderViews([view], instanceLayers: [new(10, 1)]).WithMainLayers(1);
        var frame = builder.BuildRetainedFrame(Input(new string('0', 64)).Binding, "main").WithViews(views).ToForwardFrameInput();
        var rows = frame.Scene.Instances;
        var world = new PreparedRenderWorld(count + 1);
        world.Extract(frame.Scene);
        Check("retained-layers-color", world.VisibleCount == 2 &&
            rows.Count(row => views.Includes(view, frame.Scene.Materials[row.MaterialIndex].Id, row)) == count - 1,
            "The main view draws the ordinary row and the override; the extra view draws the rest of the set.");

        var light = RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 1, castShadow: true);
        var lens = Matrix4x4.CreateOrthographic(3, 3, .1f, 20);
        var projection = Matrix4x4.CreateLookAt(light.DirectionToLight * 10, Vector3.Zero, Vector3.UnitY) * lens;
        var map = new RenderShadowCascade("map", projection, 128, 0, 100) { Layers = 2 };
        var shadow = new RenderDirectionalShadow("sun-maps", "scene", light, ForwardCamera.Patch, [map]);
        Check("retained-layers-shadow-capacity", shadow.InstanceLayers.Count == 0 &&
            rows.Count(row => (shadow.ShadowLayersOf(row) & map.Layers) != 0) == count,
            "A single retained mask selects 1,025 shadow rows without entries in the per-object table.");
        var overridden = shadow.WithInstanceLayers([new(10, 0)]);
        Check("retained-layers-shadow-precedence", rows.Count(row => (overridden.ShadowLayersOf(row) & map.Layers) != 0) == count - 1,
            "A cascade object override replaces the shared mask.");
        Check("retained-shadow-webgpu", RenderSceneDocument.Check(frame.Scene, "webgpu").Diagnostics
            .Any(error => error.Code == "TARGET_WEBGPU_RETAINED_SHADOW_UNSUPPORTED"),
            "WebGPU reports an explicit diagnostic for the shadow override.");
    }
}
