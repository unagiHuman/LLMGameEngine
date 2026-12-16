using Engine.Rendering;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeTransforms()
    {
        CheckThreeAllocationTargets();
        CheckThreeScreenSamples();
        CheckThreeMixedValues();
        CheckThreeMorphValues();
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

    private static void CheckThreeMorphValues()
    {
        var renderer = new T.WebGLRenderer();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 6;
        var scene = new T.Scene();
        var geometry = new T.BoxGeometry { morphTargetsRelative = true };
        var target = new T.Float32BufferAttribute(new float[3 * geometry.getAttribute("position")!.count], 3);
        geometry.morphAttributes.position = [target];
        var mesh = new T.Mesh(geometry, new T.MeshBasicMaterial());
        scene.add(mesh);
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var builder = new RenderSceneBuilder();
        builder.AddCamera("view", renderer.Setup(builder));
        var binding = SceneBuilderBinding(new string('0', 64));
        RenderGpuMorph Update()
        {
            renderer.Update(builder, 0, (_, _, _) => { });
            var frame = builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
            return frame.OwnedScene.Meshes.Single(m => m.GpuMorph is not null).GpuMorph!;
        }
        var first = Update();
        mesh.morphTargetInfluences[0] = .5;
        var weighted = Update();
        target.array[0] = .25f;
        target.needsUpdate = true;
        var replaced = Update();
        Check("three-morph-values", first.SameBinding(weighted) &&
            !first.WeightBytes.SequenceEqual(weighted.WeightBytes) && !weighted.SameBinding(replaced) &&
            weighted.Deltas[0].X == 0 && replaced.Deltas[0].X == .25f,
            "Weight edits share the immutable deltas, while a changed target rebuilds the binding.");
    }

    private static void CheckThreeMixedValues()
    {
        var renderer = new T.WebGLRenderer();
        var camera = new T.PerspectiveCamera();
        camera.position.z = 6;
        var scene = new T.Scene();
        var geometry = new T.BoxGeometry();
        int vertices = geometry.getAttribute("position")!.count;
        var weights = new float[vertices * 4];
        for (int i = 0; i < vertices; i++) weights[i * 4] = 1;
        geometry.setAttribute("skinIndex", new T.Uint16BufferAttribute(new int[weights.Length], 4));
        geometry.setAttribute("skinWeight", new T.Float32BufferAttribute(weights, 4));
        var skin = new T.SkinnedMesh(geometry, new T.MeshBasicMaterial());
        var bone = new T.Bone();
        skin.add(bone);
        skin.bind(new T.Skeleton([bone]));
        var copies = new T.InstancedMesh(new T.BoxGeometry(), new T.MeshBasicMaterial(), 3);
        scene.add(skin, copies);
        renderer.setAnimationLoop(() => renderer.render(scene, camera));
        var builder = new RenderSceneBuilder();
        var binding = SceneBuilderBinding(new string('0', 64));
        builder.AddCamera("view", renderer.Setup(builder));
        RenderSceneFrame Frame() => builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
        void Update() => renderer.Update(builder, 0, (_, _, _) => { });
        Update();
        var first = Frame();
        var revision = builder.Revision;
        var subjects = builder.LastChange!.Subjects;
        static RenderGpuSkinning Skin(RenderSceneFrame frame) =>
            frame.OwnedScene.Meshes.Single(m => m.GpuSkinning is not null).GpuSkinning!;
        static ForwardInstance[] Rows(RenderSceneFrame frame) =>
            frame.OwnedScene.Instances.Where(r => r.BatchInstance).OrderBy(r => r.ObjectId).ToArray();
        var before = Rows(first);
        bone.position.y = .5;
        skin.position.x = 1;
        copies.setMatrixAt(0, new T.Matrix4().makeTranslation(2, 0, 0));
        copies.instanceMatrix.array[16] = float.NaN;
        copies.instanceMatrix.needsUpdate = true;
        ExpectRetainedFailure("three-mixed-nan", "INSTANCE_INVALID", Update);
        Check("three-mixed-rollback", builder.Revision == revision && ReferenceEquals(Frame(), first) &&
            subjects.SequenceEqual(builder.LastChange!.Subjects) &&
            Rows(builder.BuildFrame(binding, "view", shadowEnabled: false))[0].World.M41 == 0,
            "The second matrix rejected the transform, palette and first row without changing registrations.");
        copies.instanceMatrix.array[16] = 1;
        copies.instanceMatrix.needsUpdate = true;
        Update();
        var next = Frame();
        ForwardFrameValidation.Validate(next.ToForwardFrameInput());
        var after = Rows(next);
        Check("three-mixed-retry", builder.Revision == revision + 1 &&
            Skin(first).SameBinding(Skin(next)) && !Skin(first).PaletteBytes.SequenceEqual(Skin(next).PaletteBytes) &&
            next.OwnedScene.Instances.Single(r => !r.BatchInstance).World.M41 == 1 &&
            before[0].World.M41 == 0 && after[0].World.M41 == 2 &&
            ReferenceEquals(before[2], after[2]) && before[0].MotionIdentity == after[0].MotionIdentity,
            "Retry publishes the previously rejected palette and pose once, sharing unchanged rows and skin binding.");
    }
}
