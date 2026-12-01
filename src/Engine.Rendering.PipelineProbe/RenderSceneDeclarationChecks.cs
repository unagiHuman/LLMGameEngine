using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU checks of RenderSceneBuilder.Declare: per-frame re-declaration keeps identical elements and their
/// validation receipts, replaces changed ones through full validation, removes omitted ones, and leaves the builder
/// unchanged when a declaration fails.</summary>
internal static class RenderSceneDeclarationChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("scene-declaration-" + name, passed, detail)); if (!passed) throw new RenderContractException("SCENE_DECLARATION_VERIFY_" + name); }
        string Code(Action action)
        {
            try { action(); } catch (RenderContractException error) { return error.Code; }
            return "accepted";
        }
        var binding = new ForwardBinding("scene-declaration", new string('1', 64), "{}",
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}"))), new string('2', 64), 0, 1, 1);
        var budget = new RenderBudgetPolicy(nativeBytes: 512L << 20, inputBytes: 64L << 20);
        var camera = ForwardCamera.Patch;
        var moved = ForwardCamera.Patch with { Exposure = 1.5f };

        // Caller-owned meshes, re-declared every frame from the same arrays (the usual skeleton Describe pattern).
        var big = Grid("terrain", 300, 300);            // 90,000 vertices: above the Standard 65,536 limit.
        var quad = ForwardGeometry.Quad("quad");
        var program = new MaterialProgramBinding("paintProgram", new Dictionary<string, float[]> { ["gain"] = [1] });
        bool withQuad = true, bindProgram = true; float gain = 1; var bigWorld = Matrix4x4.Identity;
        void Describe(RenderSceneBuilder b, ForwardCamera cam)
        {
            b.AddOpaqueMaterial("sand", new(.6f, .5f, .4f, 1), roughness: .9f).AddOpaqueMaterial("paint", new(.8f, .5f, .25f, 1));
            if (bindProgram) b.BindMaterialProgram("paint", gain == 1 ? program : program.WithUniforms(new Dictionary<string, float[]> { ["gain"] = [gain] }));
            b.AddMesh(big).AddInstance("terrain", "terrain", "sand", bigWorld, 1, false);
            if (withQuad) b.AddMesh(quad).AddInstance("quad", "quad", "paint", Matrix4x4.CreateTranslation(.1f, 0, 0), 2, false);
            b.AddCamera("main", cam);
        }

        var scene = new RenderSceneBuilder(budget);
        var first = scene.Declare(b => Describe(b, camera));
        var frame1 = scene.BuildFrame(binding, "main");
        Check("first-adds", first.Added == 7 && first.Reused == 0 && !first.Unchanged && frame1.InstanceCount == 2 && frame1.MeshCount == 2,
            $"First declaration registers 2 materials, 2 meshes, 2 instances and the camera ({first}).");

        long revision = scene.Revision;
        var same = scene.Declare(b => Describe(b, camera));
        var frame2 = scene.BuildFrame(binding, "main");
        var observed = scene.InspectValidation();
        Check("identical-kept", same.Unchanged && same.Reused == 7 && same.Added == 0 && same.Replaced == 0 && same.Removed == 0 && scene.Revision == revision
            && same.ComparedBytes == big.Vertices.Length * 32L + big.Indices.Length * 4L + quad.Vertices.Length * 32L + quad.Indices.Length * 4L,
            $"An identical declaration keeps every element and the revision; the mesh payload was compared byte for byte ({same}).");
        Check("receipts-reused", observed.MeshScanReuses == 2 && observed.VertexScanReuses == 2 && observed.DeclarationReuses == 7,
            $"BuildFrame after an identical declaration reuses the mesh and vertex validation receipts ({observed}).");
        Check("frame-equal", SameFrame(frame1.ToForwardFrameInput(), frame2.ToForwardFrameInput()), "The reused frame equals the first frame.");

        // Camera-only change: the camera is replaced; meshes keep their receipts.
        var cameraOnly = scene.Declare(b => Describe(b, moved));
        scene.BuildFrame(binding, "main");
        Check("camera-replaced", cameraOnly.Replaced == 1 && cameraOnly.Reused == 6 && scene.InspectValidation().MeshScanReuses == 4,
            $"Only the camera is replaced; mesh receipts are still reused ({cameraOnly}).");

        // In-place caller mutation (valid): detected by the byte comparison; only that mesh is validated and copied again.
        var before = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        big.Vertices[7].Position.Y += .25f;
        var mutated = scene.Declare(b => Describe(b, moved));
        var after = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("mutation-replaced", mutated.Replaced == 1 && mutated.Reused == 6
            && after.Scene.Meshes.Single(m => m.Id == "terrain").Vertices[7].Position.Y == big.Vertices[7].Position.Y
            && before.Scene.Meshes.Single(m => m.Id == "terrain").Vertices[7].Position.Y == big.Vertices[7].Position.Y - .25f,
            $"An in-place edit of the caller's array is found and replaces only that mesh ({mutated}).");

        // In-place caller mutation (invalid): the same code as validating that mesh directly; builder state unchanged.
        long kept = scene.Revision; var keptObservation = scene.InspectValidation();
        float savedY = big.Vertices[9].Position.Y; big.Vertices[9].Position.Y = float.NaN;
        string expected = Code(() => (big with { Vertices = big.Vertices.ToArray() }).Validate(budget));
        string actual = Code(() => scene.Declare(b => Describe(b, moved)));
        var stillOld = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("invalid-mutation-rejected", expected != "accepted" && actual == expected && scene.Revision == kept
            && float.IsFinite(stillOld.Scene.Meshes.Single(m => m.Id == "terrain").Vertices[9].Position.Y)
            && scene.InspectValidation().DeclarationReplacements == keptObservation.DeclarationReplacements,
            $"Invalid in-place content is rejected with {expected} (observed {actual}); the previous declaration and revision stay.");
        big.Vertices[9].Position.Y = savedY;

        var retainedMesh = new RetainedForwardMesh(big);
        var retainedScene = new RenderSceneBuilder(budget);
        void DescribeRetained(RenderSceneBuilder b, RetainedForwardMesh mesh) => b.AddRetainedMesh(mesh)
            .AddOpaqueMaterial("sand", Vector4.One).AddInstance("terrain", "terrain", "sand", Matrix4x4.Identity, 1)
            .AddCamera("main", camera);
        retainedScene.Declare(b => DescribeRetained(b, retainedMesh));
        var retainedBefore = retainedScene.BuildFrame(binding, "main").ToForwardFrameInput();
        big.Vertices[9].Position.Y = float.NaN;
        var reusedSnapshot = retainedScene.Declare(b => DescribeRetained(b, retainedMesh));
        var budgetFailure = Code(() => new RenderSceneBuilder().Declare(b => DescribeRetained(b, retainedMesh)));
        var expectedBudgetFailure = Code(() => retainedBefore.Scene.Meshes[0].Validate());
        Check("private-snapshot-reused", reusedSnapshot.Unchanged && reusedSnapshot.ComparedBytes == 0L
            && expectedBudgetFailure != "accepted" && budgetFailure == expectedBudgetFailure,
            "Retaining a private snapshot skips byte comparison; another owner still checks its budget.");
        string rejectedSnapshot = Code(() => retainedScene.Declare(b => DescribeRetained(b, new RetainedForwardMesh(big))));
        Check("invalid-snapshot-rejected", rejectedSnapshot == expected && retainedScene.Revision == reusedSnapshot.Revision
            && SameFrame(retainedBefore, retainedScene.BuildFrame(binding, "main").ToForwardFrameInput()),
            "A newly submitted invalid snapshot leaves the old frame and revision intact.");
        big.Vertices[9].Position.Y = savedY + .125f;
        var replacedSnapshot = retainedScene.Declare(b => DescribeRetained(b, new RetainedForwardMesh(big)));
        var retainedAfter = retainedScene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("valid-snapshot-replaced", replacedSnapshot.Replaced == 1
            && retainedAfter.Scene.Meshes[0].Vertices[9].Position.Y == big.Vertices[9].Position.Y,
            "A changed snapshot installs the new geometry through ordinary replacement.");
        big.Vertices[9].Position.Y = savedY;

        var clusterMesh = new RetainedForwardMesh(ForwardGeometry.Quad("cluster"));
        Matrix4x4[] clusterWorlds = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(.25f, 0, 0)];
        var cluster = new RetainedInstanceSet("cluster", "cluster", "sand", clusterWorlds, 200,
            [Vector3.One, new Vector3(.6f)], [new ForwardAttribute("wind", [.1f, .2f])],
            bounds: new RetainedInstanceBounds(new(-2), new(2)));
        var grouped = new RenderSceneBuilder();
        void DeclareCluster(RenderSceneBuilder builder, RetainedInstanceSet set, bool badMaterial = false)
        {
            var color = badMaterial ? new Vector4(float.NaN) : Vector4.One;
            builder.AddRetainedMesh(clusterMesh).AddOpaqueMaterial("sand", color).AddCamera("main", camera)
                .AddRetainedInstances(set);
        }
        grouped.Declare(builder => DeclareCluster(builder, cluster));
        var originalRows = grouped.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Instances;
        clusterWorlds[0] = Matrix4x4.CreateTranslation(10, 1, 0);
        var unchanged = grouped.Declare(builder => DeclareCluster(builder, cluster));
        var retainedRows = grouped.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Instances;
        Check("retained-instances-owned", unchanged.Unchanged && unchanged.Reused == 4 &&
            retainedRows[0].World == Matrix4x4.Identity && retainedRows[1].InstanceAttributes?[0].Value.X == .2f,
            "The unchanged group keeps the private worlds, tints and streams after caller mutation.");
        long groupedRevision = grouped.Revision;
        var tooSmall = new RetainedInstanceSet("cluster", "cluster", "sand", clusterWorlds, 200,
            bounds: new RetainedInstanceBounds(new(-1), new(1)));
        var badBounds = Code(() => grouped.Declare(builder => DeclareCluster(builder, tooSmall)));
        var badPaint = Code(() => grouped.Declare(builder => DeclareCluster(builder, cluster, badMaterial: true)));
        var collision = Code(() => grouped.Declare(builder =>
        {
            DeclareCluster(builder, cluster);
            builder.AddInstance("overlap", "cluster", "sand", Matrix4x4.Identity, 200);
        }));
        var overflow = new RetainedInstanceSet("cluster", "cluster", "sand", Enumerable.Repeat(Matrix4x4.Identity, 4097).ToArray(), 200);
        var tooMany = Code(() => grouped.Declare(builder => DeclareCluster(builder, overflow)));
        Check("retained-instances-rejected-atomically", badBounds == "RETAINED_INSTANCE_BOUNDS" &&
            badPaint != "accepted" && collision == "SCENE_BUILDER_OBJECT_ID" && tooMany == "SCENE_BUILDER_CAPACITY" &&
            grouped.Revision == groupedRevision &&
            originalRows.SequenceEqual(grouped.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Instances),
            $"Rejected bounds, material, ID conflict and capacity preserve the previous version ({badBounds}/{badPaint}/{collision}/{tooMany}).");
        var replacement = new RetainedInstanceSet("cluster", "cluster", "sand", [Matrix4x4.CreateTranslation(.5f, 0, 0)], 200);
        var accepted = grouped.Declare(builder => DeclareCluster(builder, replacement));
        Check("retained-instances-replaced", accepted.Replaced == 1 &&
            grouped.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Instances.Single().World.M41 == .5f,
            "A new snapshot under the same ID atomically replaces its old group.");
        grouped.Declare(builder => builder.AddRetainedMesh(clusterMesh).AddOpaqueMaterial("sand", Vector4.One)
            .AddCamera("main", camera).AddInstance("only", "cluster", "sand", Matrix4x4.Identity, 200));
        Check("retained-instances-omitted", grouped.BuildFrame(binding, "main").ToForwardFrameInput().Scene.Instances.Single().SourceEntityId == "only",
            "Omission removes the set and releases its object ID range.");

        // Omitting elements removes them; a uniform change replaces only the binding.
        withQuad = false; gain = 2;
        var omitted = scene.Declare(b => Describe(b, moved));
        var reduced = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("omitted-removed", omitted.Removed == 2 && reduced.Scene.Instances.Length == 1 && reduced.Scene.Meshes.Length == 1
            && reduced.Scene.Materials.Single(m => m.Id == "paint").ProgramBinding!.Uniforms["gain"][0] == 2,
            $"The omitted quad instance and mesh are removed; the changed uniform is bound ({omitted}).");
        bindProgram = false;
        var unbound = scene.Declare(b => Describe(b, moved));
        var plain = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("unbound-program", !unbound.Unchanged && plain.Scene.Materials.Single(m => m.Id == "paint").ProgramBinding is null,
            $"A material no longer bound in the declaration returns to its declared value ({unbound}).");

        // Elements created outside declarations are not removed by a later declaration.
        var outside = scene.TryEdit(scene.Revision, e => e.AddMesh(ForwardGeometry.Quad("marker")).AddInstance("marker", "marker", "sand", Matrix4x4.Identity, 9, false));
        var keepOutside = scene.Declare(b => Describe(b, moved));
        var withMarker = scene.BuildFrame(binding, "main").ToForwardFrameInput();
        Check("outside-kept", outside.Applied && keepOutside.Removed == 0 && withMarker.Scene.Instances.Any(i => i.SourceEntityId == "marker"),
            "A mesh and instance added by TryEdit survive a declaration that does not mention them.");
        Check("outside-id-conflict", Code(() => scene.Declare(b => { Describe(b, moved); b.AddMesh(ForwardGeometry.Quad("marker")); })) == "SCENE_BUILDER_DUPLICATE_ID",
            "Declaring an id that another editor registered is rejected like a duplicate registration.");

        // Duplicates inside one declaration and duplicate object ids are rejected; nothing changes.
        long beforeDuplicates = scene.Revision;
        Check("duplicate-id", Code(() => scene.Declare(b => { Describe(b, moved); b.AddMesh(big); })) == "SCENE_BUILDER_DUPLICATE_ID",
            "The same mesh id twice in one declaration is rejected.");
        Check("duplicate-object-id", Code(() => scene.Declare(b => { Describe(b, moved); b.AddInstance("again", "terrain", "sand", Matrix4x4.Identity, 1, false); })) == "SCENE_BUILDER_OBJECT_ID",
            "A duplicate object id in one declaration is rejected.");
        Check("object-id-outside", Code(() => scene.Declare(b => { Describe(b, moved); b.AddInstance("again", "terrain", "sand", Matrix4x4.Identity, 9, false); })) == "SCENE_BUILDER_OBJECT_ID",
            "An object id owned by an instance created outside declarations is rejected.");
        Check("failures-atomic", scene.Revision == beforeDuplicates && scene.BuildFrame(binding, "main").InstanceCount == 2,
            "Rejected declarations leave the revision and the scene unchanged.");

        // Object ids may move between declared instances from one frame to the next.
        var swapped = scene.Declare(b => { b.AddOpaqueMaterial("sand", new(.6f, .5f, .4f, 1), roughness: .9f).AddOpaqueMaterial("paint", new(.8f, .5f, .25f, 1));
            b.AddMesh(big).AddInstance("terrain", "terrain", "sand", bigWorld, 3, false).AddInstance("terrain-b", "terrain", "sand", bigWorld, 1, false); b.AddCamera("main", moved); });
        Check("object-id-reassigned", swapped.Added == 1 && scene.BuildFrame(binding, "main").InstanceCount == 3,
            $"A freed object id can be used by another declared instance in the next declaration ({swapped}).");

        // Reentrancy and leaked candidates.
        RenderSceneBuilder? leaked = null; RenderSceneEditResult? nested = null; string outerEdit = "";
        scene.Declare(b => { leaked = b; nested = b.TryEdit(b.Revision, e => { }); outerEdit = Code(() => scene.AddCamera("other", camera)); Describe(b, moved); });
        Check("reentrancy", nested is { Applied: false } && nested.Diagnostics[0].Code == "SCENE_BUILDER_EDIT_REENTRANT" && outerEdit == "SCENE_BUILDER_EDIT_SCOPE"
            && Code(() => leaked!.AddCamera("late", camera)) == "SCENE_BUILDER_EDIT_SCOPE" && Code(() => scene.Declare(b => scene.Declare(c => { }))) == "SCENE_BUILDER_EDIT_REENTRANT",
            "Nested transactions, edits of the outer builder inside the callback and leaked staging builders are rejected.");

        // UI: declared quads are compared as a sequence; mixing with UI added outside declarations is rejected.
        var ui = new RenderSceneBuilder();
        var u1 = ui.Declare(b => { b.AddMesh(quad).AddOpaqueMaterial("m", Vector4.One).AddInstance("q", "quad", "m", Matrix4x4.Identity, 1).AddCamera("main", camera); b.AddUi(new(0, 0, .5f, .5f, new(1, 0, 0, 1))); });
        var u2 = ui.Declare(b => { b.AddMesh(quad).AddOpaqueMaterial("m", Vector4.One).AddInstance("q", "quad", "m", Matrix4x4.Identity, 1).AddCamera("main", camera); b.AddUi(new(0, 0, .5f, .5f, new(1, 0, 0, 1))); });
        var u3 = ui.Declare(b => { b.AddMesh(quad).AddOpaqueMaterial("m", Vector4.One).AddInstance("q", "quad", "m", Matrix4x4.Identity, 1).AddCamera("main", camera); });
        Check("ui-declared", !u1.Unchanged && u2.Unchanged && !u3.Unchanged && ui.BuildFrame(binding, "main").ToForwardFrameInput().Ui.Length == 0,
            "Declared UI is kept when identical and removed when omitted.");
        var mixed = new RenderSceneBuilder(); mixed.AddUi(new(0, 0, .5f, .5f, new(1, 0, 0, 1)));
        Check("ui-mixed", Code(() => mixed.Declare(b => b.AddUi(new(0, 0, .25f, .25f, new(0, 1, 0, 1))))) == "SCENE_BUILDER_DECLARATION_UI_MIXED",
            "UI declared on a builder that also has UI added outside declarations is rejected.");

        // A fresh builder given the same declaration produces the same frame as the retained builder.
        withQuad = true; bindProgram = true; gain = 1;
        var retained = new RenderSceneBuilder(budget); retained.Declare(b => Describe(b, camera)); retained.Declare(b => Describe(b, moved)); retained.Declare(b => Describe(b, camera));
        var fresh = new RenderSceneBuilder(budget); Describe(fresh, camera);
        Check("fresh-equivalent", SameFrame(retained.BuildFrame(binding, "main").ToForwardFrameInput(), fresh.BuildFrame(binding, "main").ToForwardFrameInput()),
            "The retained declaration and a fresh builder with the same registrations build equal frames.");

        // SetGeometry uses the builder's budget (previously Standard limits regardless of DeviceBudget).
        var budgeted = new RenderSceneBuilder(budget); budgeted.AddMesh(ForwardGeometry.Quad("swap"));
        var bigSwap = Grid("swap", 300, 300);
        Check("set-geometry-budget", Code(() => budgeted.SetGeometry("swap", bigSwap)) == "accepted",
            "SetGeometry accepts a 90,000-vertex mesh on a DeviceBudget builder.");
        var standard = new RenderSceneBuilder(); standard.AddMesh(ForwardGeometry.Quad("swap"));
        string standardExpected = Code(() => bigSwap.Validate());
        Check("set-geometry-standard", standardExpected != "accepted" && Code(() => standard.SetGeometry("swap", bigSwap)) == standardExpected,
            $"Without a budget SetGeometry still rejects it with {standardExpected}.");
        // TryEdit's staging builder keeps the owner's budget (previously it validated with Standard limits).
        var edited = new RenderSceneBuilder(budget);
        var editResult = edited.TryEdit(edited.Revision, e => e.AddMesh(Grid("edit-big", 300, 300)));
        var standardEdit = new RenderSceneBuilder().TryEdit(0, e => e.AddMesh(Grid("edit-big", 300, 300)));
        Check("try-edit-budget", editResult.Applied && !standardEdit.Applied && standardEdit.Diagnostics[0].Code == standardExpected,
            $"TryEdit on a DeviceBudget builder accepts a 90,000-vertex mesh; without a budget it is rejected with {standardExpected}.");
        return checks.ToArray();
    }

    private static ForwardMesh Grid(string id, int nx, int nz)
    {
        var vertices = new ForwardVertex[nx * nz];
        for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
            vertices[z * nx + x] = new(new(x * .01f - 1.5f, 0, z * .01f - 1.5f), Vector3.UnitY, new(x / (float)(nx - 1), z / (float)(nz - 1)));
        var indices = new uint[(nx - 1) * (nz - 1) * 6]; int k = 0;
        for (int z = 0; z < nz - 1; z++) for (int x = 0; x < nx - 1; x++)
        {
            uint a = (uint)(z * nx + x), b = a + (uint)nx;
            indices[k++] = a; indices[k++] = b; indices[k++] = a + 1; indices[k++] = a + 1; indices[k++] = b; indices[k++] = b + 1;
        }
        return new(id, vertices, indices, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("declaration-grid:" + id))), "RenderSceneDeclarationChecks.Grid");
    }

    private static bool SameFrame(ForwardFrameInput a, ForwardFrameInput b)
    {
        if (a.Scene.Meshes.Length != b.Scene.Meshes.Length || a.Scene.Materials.Length != b.Scene.Materials.Length || a.Scene.Instances.Length != b.Scene.Instances.Length) return false;
        for (int i = 0; i < a.Scene.Meshes.Length; i++)
        {
            var m = a.Scene.Meshes[i]; var n = b.Scene.Meshes[i];
            if (m with { Vertices = n.Vertices, Indices = n.Indices } != n
                || !System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Vertices.AsSpan()).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(n.Vertices.AsSpan()))
                || !m.Indices.AsSpan().SequenceEqual(n.Indices)) return false;
        }
        for (int i = 0; i < a.Scene.Materials.Length; i++)
        {
            var m = a.Scene.Materials[i]; var n = b.Scene.Materials[i];
            if (m.Id != n.Id || m.AssetSha256 != n.AssetSha256 || m.BaseColorLinear != n.BaseColorLinear || m.ProgramBinding?.ContentSha256 != n.ProgramBinding?.ContentSha256) return false;
        }
        for (int i = 0; i < a.Scene.Instances.Length; i++)
        {
            var m = a.Scene.Instances[i]; var n = b.Scene.Instances[i];
            if (m.ObjectId != n.ObjectId || m.MeshIndex != n.MeshIndex || m.MaterialIndex != n.MaterialIndex || m.World != n.World || m.CastShadow != n.CastShadow || m.SourceEntityId != n.SourceEntityId) return false;
        }
        return a.Scene.Camera == b.Scene.Camera && a.Ui.SequenceEqual(b.Ui);
    }
}
