#if SHADER_DEVELOPMENT_WORKER
namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    public Engine.Three.DevelopmentGui? SceneGui { get; internal set; }
    internal Engine.Three.THREE.WebGLRenderer? DevelopmentScene { get; set; }

    public sealed record DevelopmentReuse(int Meshes, int Materials, int Textures, int Instances, long ComparedBytes);

    public string? DevelopmentSceneDifference(RenderSceneBuilder previous, DevelopmentReuse? reuse,
        RenderSceneFrame current, RenderSceneFrame accepted)
    {
        // ReuseDevelopmentRegistrations compared the individual rows, including
        // matrix, attribute and texture bits. Also check removals and additions.
        if (reuse is null) return "registrations";
        if (reuse.Meshes != meshes.Count || reuse.Meshes != previous.meshes.Count) return "meshes";
        if (reuse.Materials != materials.Count || reuse.Materials != previous.materials.Count) return "materials";
        if (reuse.Textures != textures.Count || reuse.Textures != previous.textures.Count) return "textures";
        if (reuse.Instances != instances.Count || reuse.Instances != previous.instances.Count) return "instances";
        var a = current.OwnedScene;
        var b = accepted.OwnedScene;
        if (!SameCamera(a.Camera, b.Camera) || !SameCamera(a.DirectionalShadowSelectionCamera, b.DirectionalShadowSelectionCamera))
            return "camera";
        if (a.Environment != b.Environment && !(a.Environment is { } e && b.Environment is { } f &&
            e.Lighting.ContentSha256 == f.Lighting.ContentSha256 && (e with { Lighting = f.Lighting }) == f)) return "environment";
        if (a.EnvironmentBackground != b.EnvironmentBackground && !(a.EnvironmentBackground is { } g && b.EnvironmentBackground is { } h &&
            g.Cube.ContentSha256 == h.Cube.ContentSha256 && (g with { Cube = h.Cube }) == h)) return "background";
        if (a.Lighting != b.Lighting && !(a.Lighting is { } l && b.Lighting is { } m &&
            l.BufferData.SequenceEqual(m.BufferData) && l.LocalShadows.SequenceEqual(m.LocalShadows) &&
            l.SpotCookies.Count == m.SpotCookies.Count && l.SpotCookies.All(pair =>
                m.SpotCookies.TryGetValue(pair.Key, out var cookie) && pair.Value.ContentSha256 == cookie.ContentSha256))) return "lighting";
        if (a.Views == b.Views) return null;
        if (a.Views is not { } x || b.Views is not { } y || x.MainLayers != y.MainLayers ||
            x.RetainInactiveViews != y.RetainInactiveViews || x.CubeCapture != y.CubeCapture ||
            !x.MaterialInputs.SequenceEqual(y.MaterialInputs) || !x.PostInputs.SequenceEqual(y.PostInputs) ||
            !x.InstanceLayers.SequenceEqual(y.InstanceLayers) || !x.CubeMaterialInputs.SequenceEqual(y.CubeMaterialInputs) ||
            x.Views.Count != y.Views.Count || x.OutputViews.Count != y.OutputViews.Count) return "view-layout";
        foreach (var (u, v) in x.Views.Zip(y.Views))
            if (!SameCamera(u.Camera, v.Camera) || !SameClear(u.Clear, v.Clear) ||
                (u with { Camera = v.Camera, Clear = v.Clear }) != v) return "view-" + u.Id;
        foreach (var (u, v) in x.OutputViews.Zip(y.OutputViews))
            if (!SameCamera(u.Camera, v.Camera) || (u with { Camera = v.Camera }) != v) return "output-" + u.Id;
        if (x.ColorSchedule != y.ColorSchedule && !(x.ColorSchedule is { } p && y.ColorSchedule is { } q &&
            p.BypassedPasses.SequenceEqual(q.BypassedPasses) && p.Samples.SequenceEqual(q.Samples) &&
            p.TargetExtents.SequenceEqual(q.TargetExtents) && p.OmittedComputes.SequenceEqual(q.OmittedComputes) &&
            p.HeldPasses.SequenceEqual(q.HeldPasses))) return "schedule";
        return null;

        static bool SameClear(ThreeAttachmentClear? x, ThreeAttachmentClear? y) =>
            x == y || x is not null && y is not null && x.Depth == y.Depth && x.Colors.SequenceEqual(y.Colors);
        static bool SameCamera(ForwardCamera? x, ForwardCamera? y) =>
            x == y || x?.ThreeSequence is { } s && y?.ThreeSequence is { } t &&
            (x with { ThreeSequence = t }) == y && s.Masks.SequenceEqual(t.Masks) && s.Layers.SequenceEqual(t.Layers) &&
            (s.Clears == t.Clears || s.Clears is { } c && t.Clears is { } d && c.Length == d.Length &&
                c.Zip(d).All(pair => SameClear(pair.First, pair.Second)));
    }

    // Repeated Setup on the same Three renderer allocates new object IDs. The
    // next private renderer starts from the first IDs again. Keep only that
    // first table across view changes, never a chain of builders or frames.
    private SortedDictionary<string, InstanceEntry>? initialDevelopmentInstances;

    // Only the capture nested in the successful combined update may see this
    // builder. It owns the validated, immutable meshes from the first Setup.
    [ThreadStatic] private static CaptureGeometry? captureGeometry;

    public sealed class CaptureGeometry : IDisposable
    {
        internal readonly RenderSceneBuilder Source;
        internal CaptureGeometry(RenderSceneBuilder source) => Source = source;
        public int Reused { get; internal set; }
        public void Dispose()
        {
            if (ReferenceEquals(captureGeometry, this)) captureGeometry = null;
        }
    }

    public CaptureGeometry? BeginDevelopmentCaptureGeometry()
    {
        // Legacy validation deliberately builds an unretained frame.
        if (captureGeometry is not null || transactionActive || staged || retainedFrame is null)
            return null;
        return captureGeometry = new(this);
    }

    internal bool TryAddCaptureGeometry(string id, Engine.Three.THREE.BufferGeometry geometry)
    {
        if (captureGeometry is not { Source: var source } scope ||
            !Equals(deviceBudget, source.deviceBudget) || legacyBuilderValidation != source.legacyBuilderValidation ||
            !source.meshes.TryGetValue(id, out var mesh) || !geometry.MatchesDevelopmentMesh(mesh)) return false;

        // Run normal registration (including the aggregate budget and ID checks).
        AddMeshCore(mesh, retained: true);
        scope.Reused++;
        return true;
    }

    /// <summary>After private Setup and Update, before the first frame, borrow only
    /// identical immutable registrations. The new builder owns its order, handles,
    /// removals, camera and all mutable state. No reference to the old builder escapes.</summary>
    public DevelopmentReuse? ReuseDevelopmentRegistrations(RenderSceneBuilder previous, bool sameOwner)
    {
        if (transactionActive || staged || retainedFrame is not null || previous.transactionActive || previous.staged ||
            ReferenceEquals(previous, this) || !Equals(deviceBudget, previous.deviceBudget) ||
            legacyBuilderValidation != previous.legacyBuilderValidation) return null;

        int geometry = 0, surface = 0, image = 0, rows = 0;
        long before = passComparedBytes;
        foreach (string id in meshes.Keys.ToArray())
        {
            if (!previous.meshes.TryGetValue(id, out var mesh) || !SameMesh(mesh, meshes[id])) continue;
            meshes[id] = mesh;
            if (previous.meshValidationReceipts.Contains(mesh)) meshValidationReceipts.Add(mesh);
            geometry++;
        }
        foreach (string id in textures.Keys.ToArray())
            if (previous.textures.TryGetValue(id, out var texture) && SameTexture(texture, textures[id]))
            {
                textures[id] = texture;
                image++;
            }
        foreach (string id in materials.Keys.ToArray())
        {
            var next = materials[id];
            if (!previous.materials.TryGetValue(id, out var old) || old.TextureId != next.TextureId ||
                old.GeneratedIdentity != next.GeneratedIdentity || !SameMaterial(old.Material, next.Material)) continue;
            materials[id] = old;
            surface++;
        }
        var source = previous.initialDevelopmentInstances ?? previous.instances;
        if (sameOwner) initialDevelopmentInstances = source;
        var current = instances;
        foreach (var (id, old) in source)
        {
            if (!current.TryGetValue(id, out var next) ||
                old.MeshId != next.MeshId || old.MaterialId != next.MaterialId || old.ObjectId != next.ObjectId ||
                old.CastShadow != next.CastShadow || old.ReceiveShadow != next.ReceiveShadow ||
                old.DisableFrustumCulling != next.DisableFrustumCulling || old.TransparentBatch != next.TransparentBatch ||
                !Bits(old.RenderOrder, next.RenderOrder) || !Bits(old.World, next.World) ||
                !SameInstanceValues(old, next.Color, next.Attributes, next.Batch)) continue;
            current[id] = old;
            // Matches() still checks the camera and world before using a receipt.
            if (previous.initialDevelopmentInstances is null &&
                previous.vertexValidationReceipts.TryGetValue(id, out var proof) &&
                meshes.TryGetValue(next.MeshId, out var mesh) && ReferenceEquals(mesh, proof.Mesh))
                vertexValidationReceipts[id] = proof;
            rows++;
        }
        return new(geometry, surface, image, rows, passComparedBytes - before);
    }
}
#endif
