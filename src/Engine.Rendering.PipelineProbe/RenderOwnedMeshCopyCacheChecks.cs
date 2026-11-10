using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void RenderOwnedMeshCopyCacheChecks()
    {
        OwnedMeshCopyIsolationChecks();
        OwnedMeshCopyPendingAndFailureChecks();
        OwnedMeshCopyOrderingAndBoundsChecks();
        OwnedMaterialCopyChecks();
    }

    private static void OwnedMaterialCopyChecks()
    {
        var material=Input(Hash("owned-material-copy"u8)).Scene.Materials[0];
        var cache=new RenderOwnedMaterialCopyCache();var first=cache.Prepare([material]);cache.Commit(first);
        var same=material with{BaseColorSrgbRgba=material.BaseColorSrgbRgba.ToArray()};
        var hit=cache.Prepare([same]);
        Check("owned-material-exact-copy-hit",ReferenceEquals(hit.Copies[0],first.Copies[0])&&cache.Hits==1,
            "A private material with identical metadata, bits, pixels and immutable binding references reuses the completed copy.");
        cache.Discard(hit);
        var changed=same with{BaseColorSrgbRgba=[1,2,3,255]};var miss=cache.Prepare([changed]);
        Check("owned-material-byte-change-misses",!ReferenceEquals(miss.Copies[0],first.Copies[0]),
            "Changed material bytes require a new private copy even with the same declared identity.");
        cache.Discard(miss);var retained=cache.Prepare([same]);
        Check("owned-material-discard-keeps-old",ReferenceEquals(retained.Copies[0],first.Copies[0]),
            "A rejected candidate cannot replace the last committed material copy.");
        cache.Discard(retained);cache.Clear();
    }

    private static void OwnedMeshCopyReject(string name, string code, Action action)
    {
        try { action(); }
        catch (RenderContractException error) when (error.Code == code) { Check(name, true, code); return; }
        throw new RenderContractException("VERIFY_" + name);
    }

    private static RenderSceneBuilder OwnedMeshBuilder(ForwardMesh mesh, bool second = false)
    {
        var builder = new RenderSceneBuilder().AddMesh(mesh)
            .AddMaterial(Input(Hash("owned-mesh-copy"u8)).Scene.Materials[0] with { Id = "material" })
            .AddInstance("first", mesh.Id, "material", Matrix4x4.Identity, 1, false)
            .AddCamera("view", ForwardCamera.Patch);
        if (second) builder.AddMesh(ForwardGeometry.Quad("second-mesh"))
            .AddInstance("second", "second-mesh", "material", Matrix4x4.Identity, 2, false);
        return builder;
    }

    private static RenderSceneFrame OwnedMeshFrame(RenderSceneBuilder builder)
        => builder.BuildFrame(Input(Hash("owned-mesh-copy"u8)).Binding, "view", shadowEnabled: false);

    private static byte[] OwnedMeshVertices(ForwardMesh mesh)
        => MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray();

    private static ForwardMesh[] OwnedMeshDeepCopy(ForwardMesh[] meshes)
        => meshes.Select(mesh => mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() }).ToArray();

    private static void OwnedMeshCopyIsolationChecks()
    {
        var caller = ForwardGeometry.Quad("mesh");
        var expectedVertices = OwnedMeshVertices(caller); var expectedIndices = caller.Indices.ToArray();
        var builder = OwnedMeshBuilder(caller); var original = OwnedMeshFrame(builder);
        var cache = new RenderOwnedMeshCopyCache();
        using var service = new RenderCpuJobService(new(2, 0, 1));
        var cold = cache.Prepare(original, service.CopyFrames);
        Check("owned-mesh-copy-private-bridge", cold.Copies.Length == 1
            && !ReferenceEquals(cold.Sources[0], cold.Copies[0])
            && !ReferenceEquals(cold.Sources[0].Vertices, cold.Copies[0].Vertices)
            && !ReferenceEquals(cold.Sources[0].Indices, cold.Copies[0].Indices)
            && OwnedMeshVertices(cold.Copies[0]).AsSpan().SequenceEqual(expectedVertices)
            && cold.Copies[0].Indices.SequenceEqual(expectedIndices),
            "CopyForRendering joins the configured copier and receives exact private mesh storage.");
        Check("owned-mesh-copy-not-success-proof", cache.Inspect().Count == 0 && cache.Inspect().Commits == 0
            && cache.Inspect().Misses == 1 && cache.Inspect().CopiedPayloadBytes == 152,
            "CPU preparation measures its owned payload but cannot adopt it before successful completion.");
        caller.Vertices[0].Position.X = float.NaN; caller.Indices[0] = uint.MaxValue;
        var exported = original.ToForwardFrameInput();
        exported.Scene.Meshes[0].Vertices[0].Position.Z = float.NaN;
        exported.Scene.Meshes[0].Indices[0] = uint.MaxValue;
        exported.Scene.Meshes[0] = ForwardGeometry.Quad("export-replaced");
        Check("owned-mesh-copy-export-and-registration-isolated",
            OwnedMeshVertices(cold.Copies[0]).AsSpan().SequenceEqual(expectedVertices)
            && cold.Copies[0].Indices.SequenceEqual(expectedIndices)
            && OwnedMeshFrame(builder).ToForwardFrameInput().Scene.Meshes[0].Indices.SequenceEqual(expectedIndices),
            "Registration and public export edits cannot reach the source frame or prepared private copy.");
        cache.Commit(cold);
        var warm = cache.Prepare(OwnedMeshFrame(builder), service.CopyFrames);
        Check("owned-mesh-copy-exact-reference-hit", !ReferenceEquals(cold.Copies, warm.Copies)
            && ReferenceEquals(cold.Copies[0], warm.Copies[0]) && cache.Inspect().Hits == 1
            && service.Inspect().MeshCopyCalls == 1,
            "A new private frame array reuses only the committed exact immutable mesh incarnation.");
        cache.Commit(warm);
        var equalBuilder = OwnedMeshBuilder(ForwardGeometry.Quad("mesh"));
        var equalFrame = OwnedMeshFrame(equalBuilder);
        var equal = cache.Prepare(equalFrame, service.CopyFrames);
        Check("owned-mesh-copy-equal-content-hit", !ReferenceEquals(equal.Sources[0], cold.Sources[0])
            && ReferenceEquals(equal.Copies[0], cold.Copies[0]) && service.Inspect().MeshCopyCalls == 1,
            "A different private source reuses the accepted copy only after exact metadata and vertex/index byte comparison.");
        cache.Discard(equal);
        var topologyBuilder = OwnedMeshBuilder(ForwardGeometry.Quad("mesh") with { FixedTopologyMotion = true });
        var topology = cache.Prepare(OwnedMeshFrame(topologyBuilder), service.CopyFrames);
        Check("owned-mesh-copy-metadata-change-misses", !ReferenceEquals(topology.Copies[0],cold.Copies[0]),
            "Changing the topology-motion contract invalidates the cached copy even when all vertex and index bytes match.");
        cache.Discard(topology);
        var replacement = ForwardGeometry.Quad("mesh", .5f) with { AssetSha256 = cold.Sources[0].AssetSha256 };
        builder.SetGeometry("mesh", replacement); var changed = OwnedMeshFrame(builder);
        var staged = cache.Prepare(changed, service.CopyFrames);
        Check("owned-mesh-copy-same-id-hash-is-not-proof", !ReferenceEquals(staged.Copies[0], cold.Copies[0])
            && staged.Copies[0].Vertices[0].Position.Z == .5f && cache.Inspect().Count == 1,
            "Identical Id and declared hash cannot substitute for exact private source reference identity.");
        cache.Discard(staged);
        var retained = cache.Prepare(original, service.CopyFrames);
        Check("owned-mesh-copy-discard-retains-old", ReferenceEquals(retained.Copies[0], cold.Copies[0])
            && cache.Inspect().Commits == 2 && original.ToForwardFrameInput().Scene.Meshes[0].Vertices[0].Position.Z == .25f,
            "Discarded replacement leaves the committed cache and old immutable frame unchanged.");
        cache.Discard(retained);
        var accepted = cache.Prepare(changed, service.CopyFrames); cache.Commit(accepted);
        var newest = cache.Prepare(changed, service.CopyFrames);
        Check("owned-mesh-copy-success-replacement", ReferenceEquals(newest.Copies[0], accepted.Copies[0])
            && !ReferenceEquals(newest.Copies[0], cold.Copies[0])
            && original.ToForwardFrameInput().Scene.Meshes[0].Vertices[0].Position.Z == .25f,
            "Successful replacement adopts its new storage while already built old frames keep their contents.");
        cache.Discard(newest); cache.Clear();
    }

    private static void OwnedMeshCopyPendingAndFailureChecks()
    {
        var frame = OwnedMeshFrame(OwnedMeshBuilder(ForwardGeometry.Quad("pending")));
        var cache = new RenderOwnedMeshCopyCache(); int calls = 0;
        ForwardMesh[] Copy(ForwardMesh[] meshes) { calls++; return OwnedMeshDeepCopy(meshes); }
        var first = cache.Prepare(frame, Copy); var second = cache.Prepare(frame, Copy);
        Check("owned-mesh-copy-two-uncommitted-private", calls == 2 && cache.Inspect().Count == 0
            && !ReferenceEquals(first.Copies[0], second.Copies[0])
            && !ReferenceEquals(first.Copies[0].Vertices, second.Copies[0].Vertices),
            "Two pending frames independently own cold copies; preparation cannot reuse another uncommitted candidate.");
        cache.Commit(first);
        var afterFirst = cache.Prepare(frame, Copy);
        Check("owned-mesh-copy-first-completion-published", calls == 2 && ReferenceEquals(afterFirst.Copies[0], first.Copies[0]),
            "Only the successfully committed pending batch becomes a reusable CPU storage entry.");
        cache.Discard(afterFirst); cache.Commit(second);
        var afterSecond = cache.Prepare(frame, Copy);
        Check("owned-mesh-copy-same-source-storage-stable", ReferenceEquals(afterSecond.Copies[0], first.Copies[0])
            && !ReferenceEquals(afterSecond.Copies[0], second.Copies[0]) && cache.Inspect().Commits == 2,
            "Later completion of an independent copy of the same source preserves the first accepted cache storage.");
        cache.Discard(afterSecond);

        var replacementBuilder = OwnedMeshBuilder(ForwardGeometry.Quad("pending", .75f));
        var replacement = OwnedMeshFrame(replacementBuilder);
        OwnedMeshCopyReject("owned-mesh-copy-copier-failure", "OWNED_MESH_EXPECTED_FAILURE", () =>
            cache.Prepare(replacement, _ => throw new RenderContractException("OWNED_MESH_EXPECTED_FAILURE")));
        var afterFailure = cache.Prepare(frame, Copy);
        Check("owned-mesh-copy-failed-copy-retains", ReferenceEquals(afterFailure.Copies[0], first.Copies[0])
            && cache.Inspect().Count == 1 && cache.Inspect().Commits == 2,
            "A failed joined copier cannot mutate committed storage or publish a partial candidate.");
        cache.Discard(afterFailure);
        OwnedMeshCopyReject("owned-mesh-copy-alias-rejected", "OWNED_MESH_COPY_PROOF", () => cache.Prepare(replacement, meshes => meshes));
        OwnedMeshCopyReject("owned-mesh-copy-storage-alias-rejected", "OWNED_MESH_COPY_PROOF",
            () => cache.Prepare(replacement, meshes => meshes.Select(mesh => mesh with { }).ToArray()));
        var rejected = cache.Prepare(replacement, Copy); cache.Discard(rejected);
        var recovered = cache.Prepare(replacement, Copy); cache.Commit(recovered);
        Check("owned-mesh-copy-failure-gap-accepted", cache.Inspect().Commits == 3
            && ReferenceEquals(cache.Prepare(replacement, Copy).Copies[0], recovered.Copies[0]),
            "Discarded batch sequence gaps do not prevent the next successful candidate from committing.");
        cache.Clear();
    }

    private static void OwnedMeshCopyOrderingAndBoundsChecks()
    {
        var builder = OwnedMeshBuilder(ForwardGeometry.Quad("first-mesh"), second: true);
        var frame = OwnedMeshFrame(builder); var cache = new RenderOwnedMeshCopyCache();
        var cold = cache.Prepare(frame, OwnedMeshDeepCopy); cache.Commit(cold);
        var reordered = cache.Prepare(cold.Sources.Reverse().ToArray(), OwnedMeshDeepCopy);
        Check("owned-mesh-copy-order-preserved", reordered.Copies.Select(mesh => mesh.Id).SequenceEqual(new[] { "second-mesh", "first-mesh" })
            && ReferenceEquals(reordered.Copies[0], cold.Copies[1]) && ReferenceEquals(reordered.Copies[1], cold.Copies[0]),
            "Exact source hits retain the requesting frame's order independently of cache insertion order.");
        cache.Commit(reordered);
        builder.RemoveInstance("second"); builder.RemoveGeometry("second-mesh");
        var removed = cache.Prepare(OwnedMeshFrame(builder), OwnedMeshDeepCopy); cache.Commit(removed);
        var reintroduced = cache.Prepare(frame, OwnedMeshDeepCopy);
        Check("owned-mesh-copy-deletion-pruned", cache.Inspect().Count == 1
            && ReferenceEquals(reintroduced.Copies[0], cold.Copies[0])
            && !ReferenceEquals(reintroduced.Copies[1], cold.Copies[1]),
            "Commit retains only current source IDs; reintroducing a deleted mesh must create a fresh private copy.");
        cache.Discard(reintroduced);
        var before = cache.Prepare(OwnedMeshFrame(builder), OwnedMeshDeepCopy);
        var later = cache.Prepare(OwnedMeshFrame(builder), OwnedMeshDeepCopy); cache.Commit(later);
        OwnedMeshCopyReject("owned-mesh-copy-out-of-order-rejected", "OWNED_MESH_COPY_COMMIT_ORDER", () => cache.Commit(before));
        cache.Discard(before);
        OwnedMeshCopyReject("owned-mesh-copy-commit-once", "OWNED_MESH_COPY_BATCH", () => cache.Commit(later));
        var foreign = new RenderOwnedMeshCopyCache();
        var pending = cache.Prepare(OwnedMeshFrame(builder), OwnedMeshDeepCopy);
        OwnedMeshCopyReject("owned-mesh-copy-renderer-isolation", "OWNED_MESH_COPY_BATCH", () => foreign.Commit(pending));
        cache.Clear();
        OwnedMeshCopyReject("owned-mesh-copy-cleared-batch-rejected", "OWNED_MESH_COPY_BATCH", () => cache.Commit(pending));
        var restarted = cache.Prepare(OwnedMeshFrame(builder), OwnedMeshDeepCopy);
        Check("owned-mesh-copy-clear-releases-cache", cache.Inspect().Count == 0
            && !ReferenceEquals(restarted.Copies[0], cold.Copies[0]),
            "Retirement Clear releases committed references and invalidates old pending batches.");
        cache.Discard(restarted);
        int oversizedCalls = 0;
        var oversized = Enumerable.Range(0, 129).Select(index => ForwardGeometry.Quad("mesh-" + index)).ToArray();
        OwnedMeshCopyReject("owned-mesh-copy-capacity-rejected", "OWNED_MESH_COPY_CAPACITY", () =>
            cache.Prepare(oversized, meshes => { oversizedCalls++; return OwnedMeshDeepCopy(meshes); }));
        Check("owned-mesh-copy-capacity-before-copier", oversizedCalls == 0 && cache.Inspect().Count == 0,
            "More than 128 private source meshes are rejected before copier work or cache adoption.");
        string? ownerError = null;
        var worker = new Thread(() => { try { cache.Inspect(); } catch (RenderContractException error) { ownerError = error.Code; } });
        worker.Start(); if (!worker.Join(TimeSpan.FromSeconds(10))) throw new TimeoutException("VERIFY_OWNED_MESH_OWNER_TIMEOUT");
        Check("owned-mesh-copy-owner-required", ownerError == "OWNED_MESH_COPY_OWNER_THREAD",
            "Cache inspection and mutation remain on one renderer's permanent render owner.");
        foreign.Clear(); cache.Clear();
    }
}
