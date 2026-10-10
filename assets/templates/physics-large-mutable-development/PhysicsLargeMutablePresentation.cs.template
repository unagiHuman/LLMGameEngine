using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

public enum LargeMutableProjectionKind { Bootstrap, Delta, Reuse }

/// <summary>A derived pose/lifetime cache. Preparing a frame never accepts its
/// projection; Commit is the sole publication point. Load, missed steps and a
/// different Fork branch bootstrap from the complete accepted ECS state.</summary>
public sealed class PhysicsLargeMutablePresentation
{
    internal sealed record Row(LargeMutableBodyLifetime Body, EcsComponent Pose);
    private readonly string build;
    private readonly ForwardMesh[] meshes = [ForwardGeometry.Cube("large/cube"), ForwardGeometry.Sphere("large/sphere")];
    private readonly ForwardMaterial[] materials;
    private readonly ForwardCamera camera = ForwardCamera.Create(new(23, 27, 23), new(0, 3, 0), new(9, 18, 7), new(0, 1, 0));
    private readonly string assets;
    private Dictionary<EntityId, Row> accepted = [];
    private LargeMutableDisplayToken? acceptedToken;
    private bool leased;
    public LargeMutableDisplayToken? AcceptedToken => acceptedToken;
    public LargeMutableProjectionKind? LastCommittedProjection { get; private set; }
    public int AcceptedBodyCount => accepted.Count;

    public PhysicsLargeMutablePresentation(string buildIdentity)
    {
        build = buildIdentity;
        Vector4[] colors = [new(.88f, .35f, .17f, 1), new(.2f, .6f, .94f, 1), new(.42f, .44f, .47f, 1), new(1, .83f, .1f, 1), new(.27f, .68f, .38f, 1)];
        materials = colors.Select((color, index) => new ForwardMaterial("large/material/" + index, color, 0, .65f,
            [255, 255, 255, 255], Hash(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{color.X:R},{color.Y:R},{color.Z:R},{color.W:R}"))),
            "PhysicsLargeMutablePresentation")).ToArray();
        assets = Hash(Encoding.UTF8.GetBytes(string.Join('|', meshes.Select(m => m.Id + ":" + m.AssetSha256)
            .Concat(materials.Select(m => m.Id + ":" + m.AssetSha256)))));
    }

    public PreparedFrame Prepare(PhysicsLargeMutableGame game, string canonical, long epoch)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (leased) throw new InvalidOperationException("LARGE_MUTABLE_PRESENTATION_LEASE");
        ArgumentNullException.ThrowIfNull(canonical);
        if (DevelopmentFormat.Utf8.GetByteCount(canonical) > 4 * 1024 * 1024)
            throw new DevelopmentException("LARGE_MUTABLE_FRAME_COMMITMENT_SIZE");
        var token = game.DisplayToken;
        LargeMutableProjectionKind kind;
        Dictionary<EntityId, Row> rows;
        if (ReferenceEquals(acceptedToken, token)) { kind = LargeMutableProjectionKind.Reuse; rows = accepted; }
        else if (acceptedToken is not null && ReferenceEquals(acceptedToken, game.DisplayPredecessorToken)
            && game.DisplayChanges() is { } delta)
        {
            kind = LargeMutableProjectionKind.Delta; rows = new(accepted);
            foreach (var removed in delta.DestroyedEntities)
            {
                if (!rows.TryGetValue(removed.EntityId, out var row) || row.Body.Handle != removed.Handle || !rows.Remove(removed.EntityId))
                    throw new DevelopmentException("LARGE_MUTABLE_DISPLAY_LIFETIME");
            }
            foreach (var created in delta.CreatedEntities) rows.Add(created.Id, ReadRow(game, created));
            foreach (var changed in delta.ComponentChanges)
            {
                if (!rows.TryGetValue(changed.EntityId, out var row) || row.Body.Handle != changed.Handle)
                    throw new DevelopmentException("LARGE_MUTABLE_DISPLAY_LIFETIME");
                if (changed.ComponentId != EcsPhysicsSession.PoseComponentId || changed.Component is null)
                    throw new DevelopmentException("LARGE_MUTABLE_DISPLAY_COMPONENT");
                rows[changed.EntityId] = row with { Pose = changed.Component };
            }
        }
        else
        {
            kind = LargeMutableProjectionKind.Bootstrap; rows = [];
            foreach (var entity in game.DisplayBootstrap())
            {
                var binding = entity.Components.Single(c => c.ComponentId == EcsPhysicsSession.BindingComponentId);
                if (binding.Get(EcsPhysicsSession.ColliderIdField).Raw == LargeMutableScene.FloorColliderId) continue;
                rows.Add(entity.Id, ReadRow(game, entity));
            }
        }
        if (rows.Count != game.BodyCount || rows.Count + 1 > 4096)
            throw new DevelopmentException("LARGE_MUTABLE_DISPLAY_COUNT");
        var selected = game.SelectedBody;
        var instances = new List<ForwardInstance>(rows.Count + 1);
        foreach (var row in rows.Values.OrderBy(r => r.Body.Slot))
        {
            var body = row.Body; var pose = row.Pose;
            var p = new PhysicsVector3(pose.Get(EcsPhysicsSession.PositionXField).Raw, pose.Get(EcsPhysicsSession.PositionYField).Raw, pose.Get(EcsPhysicsSession.PositionZField).Raw);
            var q = new PhysicsQuaternion(pose.Get(EcsPhysicsSession.OrientationXField).Raw, pose.Get(EcsPhysicsSession.OrientationYField).Raw,
                pose.Get(EcsPhysicsSession.OrientationZField).Raw, pose.Get(EcsPhysicsSession.OrientationWField).Raw);
            int mesh = body.Shape == RigidShape.Sphere ? 1 : 0;
            int material = selected == body ? 3 : body.Slot == 0 ? 2 : game.DisplaySleeping(body.ColliderId) ? 4 : mesh;
            var transform = Matrix4x4.CreateScale(.125f) * Matrix4x4.CreateFromQuaternion(Q(q)) * Matrix4x4.CreateTranslation(V(p));
            instances.Add(new(body.ColliderId, mesh, material, transform, true,
                $"large/entity/{body.Entity}/handle/{body.Handle.Index}/{body.Handle.Generation}/collider/{body.ColliderId}/birth/{body.BirthOrdinal}"));
        }
        // The visual slab is derived only. The authoritative floor remains Plane.
        var floor = game.DisplayFloor();
        instances.Add(new(LargeMutableScene.FloorColliderId, 0, 2,
            Matrix4x4.CreateScale(17, .025f, 17) * Matrix4x4.CreateTranslation(0, -.025f, 0), true,
            $"large/plane/{floor.Id}/handle/{floor.Handle.Index}/{floor.Handle.Generation}/collider/{LargeMutableScene.FloorColliderId}"));
        float fullness = Math.Max(.002f, .25f * game.BodyCount / game.BodyCapacity);
        var frame = new ForwardFrameInput(new("physics-large-mutable", build, canonical, DevelopmentFormat.Hash(canonical), assets,
            checked((int)game.Tick), checked((uint)epoch), 1), new(meshes, materials, instances.ToArray(), camera), "Desktop", true, true,
            [new(.03f, .03f, fullness, .018f, new(.2f, .8f, .3f, 1))]);
        ForwardFrameValidation.Validate(frame);
        leased = true;
        return new(this, frame, token, rows, kind);
    }

    private static Row ReadRow(PhysicsLargeMutableGame game, EcsEntityState entity)
    {
        var binding = entity.Components.Single(c => c.ComponentId == EcsPhysicsSession.BindingComponentId);
        uint collider = checked((uint)binding.Get(EcsPhysicsSession.ColliderIdField).Raw);
        return new(game.DisplayLifetime(entity.Id, entity.Handle, collider), entity.Components.Single(c => c.ComponentId == EcsPhysicsSession.PoseComponentId));
    }
    private static Vector3 V(PhysicsVector3 value) => new((float)((double)value.XRaw / Fix64.Scale), (float)((double)value.YRaw / Fix64.Scale), (float)((double)value.ZRaw / Fix64.Scale));
    private static Quaternion Q(PhysicsQuaternion value) => new((float)((double)value.XRaw / Fix64.Scale), (float)((double)value.YRaw / Fix64.Scale),
        (float)((double)value.ZRaw / Fix64.Scale), (float)((double)value.WRaw / Fix64.Scale));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static ForwardFrameInput CopyFrame(ForwardFrameInput frame) => frame with
    {
        Scene = frame.Scene with
        {
            Meshes = frame.Scene.Meshes.Select(m => m with { Vertices = m.Vertices.ToArray(), Indices = m.Indices.ToArray() }).ToArray(),
            Materials = frame.Scene.Materials.Select(m => m with { BaseColorSrgbRgba = m.BaseColorSrgbRgba.ToArray() }).ToArray(),
            Instances = frame.Scene.Instances.ToArray()
        }, Ui = frame.Ui.ToArray()
    };

    public sealed class PreparedFrame : IDisposable
    {
        private readonly PhysicsLargeMutablePresentation owner;
        private readonly ForwardFrameInput frame;
        private readonly Dictionary<EntityId, Row> rows;
        private bool committed, disposed;
        internal PreparedFrame(PhysicsLargeMutablePresentation owner, ForwardFrameInput frame, LargeMutableDisplayToken token,
            Dictionary<EntityId, Row> rows, LargeMutableProjectionKind kind)
        { this.owner = owner; this.frame = frame; CurrentToken = token; this.rows = rows; Projection = kind; }
        public ForwardFrameInput Frame { get { ObjectDisposedException.ThrowIf(disposed, this); return CopyFrame(frame); } }
        internal ForwardFrameInput OwnedFrame => frame;
        public LargeMutableDisplayToken CurrentToken { get; }
        public LargeMutableProjectionKind Projection { get; }
        public void Commit()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (committed) throw new InvalidOperationException("LARGE_MUTABLE_PRESENTATION_COMMIT");
            owner.accepted = rows; owner.acceptedToken = CurrentToken; owner.LastCommittedProjection = Projection; committed = true;
        }
        public void Dispose() { if (disposed) return; disposed = true; owner.leased = false; }
    }
}
