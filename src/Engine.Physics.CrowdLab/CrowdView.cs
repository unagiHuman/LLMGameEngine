using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Rendering;

namespace Engine.Physics.Lab;

/// <summary>Stable primitive assets and one-way accepted Q32 poses for the crowd view.</summary>
internal sealed class CrowdView
{
    private const int FloorCells = 12;
    private const uint FloorObjectBase = 0x80000000;
    private readonly ForwardMesh[] meshes;
    private readonly ForwardMaterial[] materials;
    private readonly ForwardInstance[] floor;
    private readonly Dictionary<(long Radius, long Half), int> capsuleMeshes = [];
    private readonly string build, runId, assetHash;
    private readonly float halfExtent, aspect;
    private float yaw = .72f, zoom = 1;
    private const int RagMaterialCount = 8, BoxMaterialCount = 4;

    internal CrowdView(CrowdScene scene, string build, string runId, float aspect = 16f / 9f)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!RenderMath.Hash(build) || string.IsNullOrWhiteSpace(runId)
            || !float.IsFinite(aspect) || aspect is < .25f or > 4)
            throw new RenderContractException("CROWD_VIEW_BINDING");
        this.build = build; this.runId = runId; this.aspect = aspect;
        halfExtent = scene.ArenaHalfExtent;
        if (!float.IsFinite(halfExtent) || halfExtent is < 1 or > 256)
            throw new RenderContractException("CROWD_VIEW_EXTENT");

        var shapes = new List<ForwardMesh>
        {
            ForwardGeometry.Cube("crowd/cube"), ForwardGeometry.Sphere("crowd/sphere")
        };
        // Geometry is fixed for this Scene; unique capsule dimensions are uploaded only once.
        var initialBodies = scene.World.Bodies;
        foreach (var body in initialBodies)
        {
            var geometry = Geometry(body);
            if (geometry.ShapeKind != RigidGeometryKind.Capsule) continue;
            var key = (geometry.Dimensions.XRaw, geometry.Dimensions.YRaw);
            if (capsuleMeshes.ContainsKey(key)) continue;
            capsuleMeshes.Add(key, shapes.Count);
            shapes.Add(Capsule(key.Item1, key.Item2));
        }
        meshes = shapes.ToArray();

        Vector3[] palette =
        [
            new(.05f, .64f, .94f), new(.08f, .76f, .48f), new(.60f, .26f, .89f), new(.94f, .24f, .52f),
            new(.10f, .77f, .80f), new(.92f, .69f, .10f), new(.34f, .43f, .92f), new(.68f, .81f, .16f),
            new(.94f, .35f, .06f), new(.91f, .49f, .10f), new(.98f, .62f, .13f), new(.75f, .22f, .045f),
            new(.54f, .59f, .62f), new(.67f, .71f, .72f)
        ];
        materials = palette.Select((color, index) => Material(index, color)).ToArray();
        assetHash = Hash(Encoding.UTF8.GetBytes(string.Join('|',
            meshes.Select(mesh => mesh.Id + ":" + mesh.AssetSha256)
                .Concat(materials.Select(material => material.Id + ":" + material.AssetSha256)))));

        floor = new ForwardInstance[FloorCells * FloorCells];
        float cell = 2 * halfExtent / FloorCells;
        for (int z = 0; z < FloorCells; z++)
        for (int x = 0; x < FloorCells; x++)
        {
            int index = z * FloorCells + x;
            var model = Matrix4x4.CreateScale(cell / 2, .04f, cell / 2)
                * Matrix4x4.CreateTranslation(-halfExtent + (x + .5f) * cell, -.04f,
                    -halfExtent + (z + .5f) * cell);
            floor[index] = new(FloorObjectBase + (uint)index, 0,
                RagMaterialCount + BoxMaterialCount + ((x + z) & 1), model, false,
                "crowd/floor/" + index.ToString(CultureInfo.InvariantCulture));
        }
    }

    public void Orbit(float radians)
    {
        if (!float.IsFinite(radians)) throw new ArgumentOutOfRangeException(nameof(radians));
        yaw = MathF.IEEERemainder(yaw + radians, 2 * MathF.PI);
    }

    /// <summary>Positive increments move the camera closer without affecting any physics state.</summary>
    public void Zoom(float amount)
    {
        if (!float.IsFinite(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
        zoom = Math.Clamp(zoom * MathF.Exp(-Math.Clamp(amount, -4, 4) * .12f), .42f, 2.2f);
    }

    internal ForwardFrameInput Initial(CrowdScene scene)
    {
        var frame = Frame(scene);
        return new(frame.Binding, new(meshes, materials, frame.Instances, frame.Camera),
            frame.Profile, frame.ShadowEnabled, frame.Instanced, frame.Ui);
    }

    internal ForwardPreviewFrameInput Frame(CrowdScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        // This is the only body export in a display frame. No contacts or Save are generated.
        var bodies = scene.World.Bodies;
        if (bodies.Length + floor.Length > 4096) throw new RenderContractException("CROWD_VIEW_INSTANCE_COUNT");
        var instances = new ForwardInstance[bodies.Length + floor.Length];
        floor.CopyTo(instances, 0);
        for (int index = 0; index < bodies.Length; index++)
        {
            var body = bodies[index]; var state = body.State;
            if (state.Definition.Id >= FloorObjectBase) throw new RenderContractException("CROWD_VIEW_BODY_ID");
            var geometry = Geometry(body); int mesh; Vector3 scale;
            switch (geometry.ShapeKind)
            {
                case RigidGeometryKind.Box: mesh = 0; scale = Vector(geometry.Dimensions); break;
                case RigidGeometryKind.Sphere: mesh = 1; scale = new(Float(geometry.Dimensions.XRaw)); break;
                case RigidGeometryKind.Capsule:
                    if (!capsuleMeshes.TryGetValue((geometry.Dimensions.XRaw, geometry.Dimensions.YRaw), out mesh))
                        throw new RenderContractException("CROWD_VIEW_TOPOLOGY");
                    scale = Vector3.One; break;
                default: throw new RenderContractException("CROWD_VIEW_GEOMETRY");
            }
            int rag = scene.RagIndexByBodyId(state.Definition.Id);
            int material = rag >= 0 ? rag % RagMaterialCount
                : RagMaterialCount + (int)(state.Definition.Id % BoxMaterialCount);
            var orientation = state.Orientation;
            var rotation = new Quaternion(Float(orientation.XRaw), Float(orientation.YRaw),
                Float(orientation.ZRaw), Float(orientation.WRaw));
            var model = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation)
                * Matrix4x4.CreateTranslation(Vector(state.Position));
            string source = rag >= 0
                ? "crowd/ragdoll/" + rag.ToString(CultureInfo.InvariantCulture) + "/body/"
                : "crowd/box/";
            instances[floor.Length + index] = new(state.Definition.Id, mesh, material, model, true,
                source + state.Definition.Id.ToString(CultureInfo.InvariantCulture));
        }
        // Adjacent equal mesh/material pairs use the renderer's indexed instancing path.
        Array.Sort(instances, static (a, b) =>
        {
            int comparison = a.MeshIndex.CompareTo(b.MeshIndex);
            if (comparison == 0) comparison = a.MaterialIndex.CompareTo(b.MaterialIndex);
            return comparison == 0 ? a.ObjectId.CompareTo(b.ObjectId) : comparison;
        });
        string canonical = "CROWDLAB1/" + scene.World.Tick.ToString(CultureInfo.InvariantCulture)
            + "/" + PoseHash(bodies);
        var binding = new ForwardBinding(runId, build, canonical, Hash(Encoding.UTF8.GetBytes(canonical)),
            assetHash, (int)(scene.World.Tick % int.MaxValue), 1, 1);
        return new(binding, Camera(), instances, "Desktop", true, true, []);
    }

    private ForwardCamera Camera()
    {
        var target = new Vector3(0, .65f, 0);
        float radius = halfExtent * 3.1f * zoom;
        var eye = target + new Vector3(MathF.Sin(yaw) * radius, radius * .61f, MathF.Cos(yaw) * radius);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(50 * MathF.PI / 180, aspect, .1f,
            Math.Max(200, halfExtent * 16));
        projection.M22 = -projection.M22;
        var lightEye = target + new Vector3(-halfExtent * .85f, halfExtent * 2.2f + 5, -halfExtent * .65f);
        var lightProjection = Matrix4x4.CreateOrthographic(halfExtent * 2.65f, halfExtent * 2.65f,
            .1f, halfExtent * 6 + 20);
        lightProjection.M22 = -lightProjection.M22;
        return new(Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, eye,
            Vector3.Normalize(eye - target), false,
            Matrix4x4.CreateLookAt(lightEye, target, Vector3.UnitY) * lightProjection,
            Vector3.Normalize(lightEye - target), new(1, .98f, .92f), 2.1f, .32f, 1);
    }

    private static RigidGeometry Geometry(ContactBody body) => body.Geometry ?? body.State.Definition.Shape switch
    {
        RigidShape.Box => RigidGeometry.Box(body.State.Definition.Dimensions),
        RigidShape.Sphere => RigidGeometry.Sphere(body.State.Definition.Dimensions.XRaw),
        RigidShape.Capsule => RigidGeometry.Capsule(body.State.Definition.Dimensions.XRaw, body.State.Definition.Dimensions.YRaw),
        _ => throw new RenderContractException("CROWD_VIEW_GEOMETRY")
    };

    private static ForwardMaterial Material(int index, Vector3 color)
    {
        string id = "crowd/material/" + index.ToString(CultureInfo.InvariantCulture);
        var bytes = new byte[12];
        MemoryMarshal.Write(bytes.AsSpan(), in color);
        return new(id, new(color, 1), .02f, .68f, [255, 255, 255, 255],
            Hash(Encoding.UTF8.GetBytes(id).Concat(bytes).ToArray()), nameof(CrowdView));
    }

    private static ForwardMesh Capsule(long radius, long half)
    {
        const int rings = 12, columns = 16;
        float r = Float(radius), h = Float(half);
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        // Both hemisphere equators are present; their separation is the true straight segment.
        for (int row = 0; row <= rings + 1; row++)
        {
            int ring = row <= rings / 2 ? row : row - 1;
            float phi = MathF.PI * ring / rings, center = row <= rings / 2 ? h : -h;
            for (int column = 0; column <= columns; column++)
            {
                float theta = 2 * MathF.PI * column / columns;
                var normal = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                vertices.Add(new(normal * r + new Vector3(0, center, 0), normal,
                    new((float)column / columns, (float)row / (rings + 1))));
            }
        }
        for (uint row = 0; row < rings + 1; row++)
        for (uint column = 0; column < columns; column++)
        {
            uint a = row * (columns + 1) + column, b = a + columns + 1;
            indices.AddRange([a, b, a + 1, a + 1, b, b + 1]);
        }
        var vertexArray = vertices.ToArray(); var indexArray = indices.ToArray();
        var bytes = MemoryMarshal.AsBytes(vertexArray.AsSpan()).ToArray()
            .Concat(MemoryMarshal.AsBytes(indexArray.AsSpan()).ToArray()).ToArray();
        string id = string.Create(CultureInfo.InvariantCulture, $"crowd/capsule/{radius}/{half}");
        return new(id, vertexArray, indexArray, Hash(bytes), nameof(CrowdView) + ".Capsule");
    }

    private static string PoseHash(ContactBody[] bodies)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> bytes = stackalloc byte[60];
        foreach (var body in bodies)
        {
            var state = body.State; var position = state.Position; var q = state.Orientation;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, state.Definition.Id);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[4..], position.XRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[12..], position.YRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[20..], position.ZRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[28..], q.XRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[36..], q.YRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[44..], q.ZRaw);
            BinaryPrimitives.WriteInt64LittleEndian(bytes[52..], q.WRaw);
            hash.AppendData(bytes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static float Float(long raw) => (float)((double)raw / Fix64.Scale);
    private static Vector3 Vector(PhysicsVector3 value) => new(Float(value.XRaw), Float(value.YRaw), Float(value.ZRaw));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
