using Engine.Rendering;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeTransforms()
    {
        CheckThreeExhibitMaterials();
        var renderer = new T.WebGLRenderer();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 6;
        var scene = new T.Scene { name = "root" };
        var group = new T.Group { name = "parent" };
        var geometry = new T.BoxGeometry();
        var material = new T.MeshBasicMaterial();
        var a = new T.Mesh(geometry, material) { name = "a" };
        var b = new T.Mesh(geometry, material) { name = "b", matrixAutoUpdate = false };
        var x = a.position;
        var elements = b.matrix.elements;
        b.position.x = 99;
        elements[12] = 1;
        scene.add(group.add(a, b));
        var order = new List<string>();
        a.onBeforeRender = (_, _, _, _, m, _) => order.Add($"a:{a.matrixWorld.elements[12]}:{ReferenceEquals(m, material)}");
        b.onBeforeRender = (_, _, _, _, m, _) => order.Add($"b:{b.matrixWorld.elements[12]}:{ReferenceEquals(m, material)}");
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var builder = new RenderSceneBuilder();
        var binding = SceneBuilderBinding(new string('0', 64));
        builder.AddCamera("view", renderer.Setup(builder));
        RenderSceneFrame Frame() => builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
        RenderSceneFrame Update()
        {
            order.Clear();
            renderer.Update(builder, 0, (_, _, _) => { });
            return Frame();
        }
        var first = Update();
        x.x = 2;
        elements[12] = 3;
        group.position.x = 4;
        var moved = Update();
        var subjects = builder.LastChange!.Subjects;
        Check("three-transform-callbacks", order.SequenceEqual(["a:6:True", "b:7:True"]) &&
            subjects.SequenceEqual(["Instance:threeMesh1", "Instance:threeMesh2"]), string.Join(",", order.Concat(subjects)));
        var fork = builder.ForkForDevelopment();
        group.position.x = 8;
        group.getWorldPosition(new());
        a.onBeforeRender = b.onBeforeRender = null;
        var next = Update();
        static float X(RenderSceneFrame f, int i) => f.ToForwardFrameInput().Scene.Instances[i].World.M41;
        Check("three-transform-snapshots", X(first, 0) == 0 && X(first, 1) == 1 && X(moved, 0) == 6 &&
            X(moved, 1) == 7 && X(next, 0) == 10 && X(next, 1) == 11 &&
            X(fork.BuildFrame(binding, "view", shadowEnabled: false), 1) == 7,
            "Direct matrix writes and an independently refreshed parent preserve earlier frames and forks.");
        a.position.y = 2;
        b.matrix.makeScale(0, 1, 1);
        ExpectRetainedFailure("three-transform-singular", "INSTANCE_INVALID", () => Update());
        Check("three-transform-rollback", ReferenceEquals(next, Frame()), "No partial acceptance on a singular second row.");
        b.matrix.makeTranslation(-2, 0, 0);
        var retry = Update();
        Check("three-transform-retry", X(retry, 1) == 6 && retry.OwnedScene.Instances[0].World.M42 == 2,
            "The retry includes the valid row from the rejected edit.");
        group.position.x = 0;
        x.x = 500;
        var outside = Update().ToForwardFrameInput().Scene;
        b.frustumCulled = false;
        elements[12] = 500;
        var unculled = Update().ToForwardFrameInput().Scene;
        Check("three-transform-frustum", !PreparedRenderWorld.IsVisible(outside, outside.Instances[0]) &&
            PreparedRenderWorld.IsVisible(unculled, unculled.Instances[1]), "Changed world and frustumCulled flag.");
        var called = new List<string>();
        a.onBeforeRender = (_, _, _, _, _, _) => called.Add("a");
        b.onBeforeRender = (_, _, _, _, _, _) => called.Add("b");
        group.visible = false;
        Update();
        group.visible = true;
        scene.add(a);
        b.visible = false;
        material.side = T.DoubleSide;
        var changed = Update();
        var names = new List<string>();
        scene.traverse(node => names.Add(node.name));
        Check("three-transform-hierarchy", names.SequenceEqual(["root", "parent", "b", "a"]) &&
            called.SequenceEqual(["a"]) && changed.OwnedScene.Materials[0].RasterState.Side == ForwardSide.Double &&
            first.OwnedScene.Materials[0].RasterState.Side == ForwardSide.Front, string.Join(",", names.Concat(called)));
        var values = new T.Float32Array(16);
        a.onBeforeRender = b.onBeforeRender = null;
        b.visible = true;
        Update();
        values[0] = values[5] = values[10] = values[15] = 1;
        values[12] = 5;
        b.matrix.fromArray(values);
        var written = Update();
        Check("three-transform-array", X(written, 1) == 5 && X(written, 0) == 500, "Typed array and detached parent.");
    }
}
