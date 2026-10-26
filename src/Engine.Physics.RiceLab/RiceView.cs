using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Grains;
using Engine.Rendering;

namespace Engine.Physics.Lab;

/// <summary>One-way rendering of fixed-point grain axes and the authored moving bowl.</summary>
internal sealed class RiceView
{
    private readonly ForwardMesh[] meshes;
    private readonly ForwardMaterial[] materials;
    private readonly string build, runId, assetHash;
    private readonly float rimRadius, depth;
    private float yaw = .68f, zoom = 1;
    internal RiceView(RiceGrainWorld world, string build, string runId)
    {
        this.build = build; this.runId = runId;
        float radius = Float(world.BowlRadiusRaw); depth = Float(world.BowlDepthRaw);
        rimRadius = MathF.Sqrt(2 * radius * depth - depth * depth);
        meshes = [Capsule(Float(world.RadiusRaw), Float(world.HalfSegmentRaw)),
            Bowl(radius, depth, false), Bowl(radius, depth, true), ForwardGeometry.Cube("rice/cube"), Rim(radius, depth)];
        materials = [Material(0, new(.96f, .87f, .65f), 0, .66f), Material(1, new(.99f, .92f, .74f), 0, .62f),
            Material(2, new(.94f, .87f, .73f), 0, .67f), Material(3, new(.28f, .31f, .34f), .72f, .31f),
            Material(4, new(.055f, .065f, .075f), .25f, .62f), Material(5, new(.12f, .07f, .035f), 0, .75f),
            Material(6, new(.14f, .18f, .20f), .02f, .85f)];
        assetHash = Hash(Encoding.UTF8.GetBytes(string.Join('|', meshes.Select(m => m.Id + ":" + m.AssetSha256)
            .Concat(materials.Select(m => m.Id + ":" + m.AssetSha256)))));
    }
    internal void Orbit(float radians) => yaw = MathF.IEEERemainder(yaw + radians, 2 * MathF.PI);
    internal void Zoom(float increment) => zoom = Math.Clamp(zoom * MathF.Exp(-increment * .12f), .5f, 1.8f);
    internal ForwardFrameInput Initial(RiceGrainWorld world)
    {
        var frame = Frame(world);
        return new(frame.Binding, new(meshes, materials, frame.Instances, frame.Camera), frame.Profile, frame.ShadowEnabled, frame.Instanced, frame.Ui);
    }
    internal ForwardPreviewFrameInput Frame(RiceGrainWorld world)
    {
        var grains = world.Grains; var bowl = world.Bowl;
        var q = bowl.Orientation;
        var bowlMatrix = Matrix4x4.CreateFromQuaternion(new(Float(q.XRaw), Float(q.YRaw), Float(q.ZRaw), Float(q.WRaw)))
            * Matrix4x4.CreateTranslation(Vector(bowl.Position));
        var instances = new ForwardInstance[grains.Length + 5];
        instances[0] = new(0x80000000, 1, 3, bowlMatrix, true, "rice/bowl/inner");
        instances[1] = new(0x80000001, 2, 4, bowlMatrix, true, "rice/bowl/outer");
        instances[2] = new(0x80000002, 4, 3, bowlMatrix, true, "rice/bowl/rim");
        instances[3] = new(0x80000003, 3, 5, Matrix4x4.CreateScale(3, .18f, .55f)
            * Matrix4x4.CreateTranslation(-rimRadius - 2.85f, depth - .10f, 0) * bowlMatrix, true, "rice/bowl/handle");
        instances[4] = new(0x80000004, 3, 6, Matrix4x4.CreateScale(19, .12f, 14) * Matrix4x4.CreateTranslation(-1.5f, -4.12f, 0), true, "rice/visual-table");
        for (int i = 0; i < grains.Length; i++)
        {
            var grain = grains[i]; var axis = Vector3.Normalize(Vector(grain.Axis));
            if (!RenderMath.Finite(axis)) throw new RenderContractException("RICE_VIEW_AXIS");
            float dot = Math.Clamp(axis.Y, -1, 1);
            Quaternion rotation = dot < -.999999f ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI)
                : Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY, axis), 1 + dot));
            instances[i + 5] = new((uint)i + 1, 0, i % 3, Matrix4x4.CreateFromQuaternion(rotation)
                * Matrix4x4.CreateTranslation(Vector(grain.Position)), true, "rice/grain/" + i.ToString(CultureInfo.InvariantCulture));
        }
        Array.Sort(instances, static (a, b) => { int c = a.MeshIndex.CompareTo(b.MeshIndex); if (c == 0) c = a.MaterialIndex.CompareTo(b.MaterialIndex); return c == 0 ? a.ObjectId.CompareTo(b.ObjectId) : c; });
        string canonical = "RICELAB1/" + world.Tick.ToString(CultureInfo.InvariantCulture) + "/" + PoseHash(grains, bowl);
        var binding = new ForwardBinding(runId, build, canonical, Hash(Encoding.UTF8.GetBytes(canonical)), assetHash, (int)(world.Tick % int.MaxValue), 1, 1);
        return new(binding, Camera(), instances, "Desktop", true, true, []);
    }
    private ForwardCamera Camera()
    {
        var target = new Vector3(-1.7f, 1.7f, 0);
        var eye = target + new Vector3(MathF.Sin(yaw) * 29, 21, MathF.Cos(yaw) * 29) * zoom;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(43 * MathF.PI / 180, 16f / 9f, .1f, 200); projection.M22 = -projection.M22;
        var lightEye = new Vector3(-15, 35, 10); var lightProjection = Matrix4x4.CreateOrthographic(45, 45, .1f, 100); lightProjection.M22 = -lightProjection.M22;
        return new(Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection, eye, Vector3.Normalize(eye - target), false,
            Matrix4x4.CreateLookAt(lightEye, new(0, 1, 0), Vector3.UnitY) * lightProjection,
            Vector3.Normalize(lightEye - new Vector3(0, 1, 0)), new(1, .97f, .91f), 2.1f, .40f, 1);
    }
    private static ForwardMaterial Material(int index, Vector3 color, float metallic, float roughness)
    {
        string id = "rice/material/" + index.ToString(CultureInfo.InvariantCulture);
        byte[] bytes = new byte[12]; MemoryMarshal.Write(bytes, in color);
        return new(id, new(color, 1), metallic, roughness, [255, 255, 255, 255], Hash(Encoding.UTF8.GetBytes(id).Concat(bytes).ToArray()), nameof(RiceView));
    }
    private static ForwardMesh Mesh(string id, List<ForwardVertex> vertices, List<uint> indices)
    {
        var v = vertices.ToArray(); var i = indices.ToArray();
        return new(id, v, i, Hash(MemoryMarshal.AsBytes(v.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(i.AsSpan()).ToArray()).ToArray()), nameof(RiceView));
    }
    private static ForwardMesh Bowl(float radius, float depth, bool outer)
    {
        const int rows = 32, columns = 128; var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        float thetaMaximum = MathF.Acos(1 - depth / radius), r = radius + (outer ? .08f : 0);
        for (int row = 0; row <= rows; row++) for (int column = 0; column <= columns; column++)
        {
            float theta = thetaMaximum * row / rows, phi = 2 * MathF.PI * column / columns;
            var radial = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), -MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
            vertices.Add(new(new Vector3(0, radius, 0) + radial * r, outer ? radial : -radial, new((float)column / columns, (float)row / rows)));
        }
        for (uint row = 0; row < rows; row++) for (uint col = 0; col < columns; col++)
        {
            uint a = row * (columns + 1) + col, b = a + columns + 1;
            indices.AddRange(outer ? [a, b, a + 1, a + 1, b, b + 1] : [a, a + 1, b, a + 1, b + 1, b]);
        }
        return Mesh(outer ? "rice/bowl/outer" : "rice/bowl/inner", vertices, indices);
    }
    private static ForwardMesh Rim(float radius, float depth)
    {
        const int columns = 128; var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        float theta = MathF.Acos(1 - depth / radius);
        for (int c = 0; c <= columns; c++)
        {
            float phi = 2 * MathF.PI * c / columns;
            var radial = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), -MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
            var normal = new Vector3(MathF.Cos(theta) * MathF.Cos(phi), MathF.Sin(theta), MathF.Cos(theta) * MathF.Sin(phi));
            vertices.Add(new(new Vector3(0, radius, 0) + radial * radius, normal, new((float)c / columns, 0)));
            vertices.Add(new(new Vector3(0, radius, 0) + radial * (radius + .08f), normal, new((float)c / columns, 1)));
        }
        for (uint c = 0; c < columns; c++) { uint a = 2 * c; indices.AddRange([a, a + 2, a + 1, a + 1, a + 2, a + 3]); }
        return Mesh("rice/bowl/rim", vertices, indices);
    }
    private static ForwardMesh Capsule(float radius, float half)
    {
        const int rings = 8, columns = 12; var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int row = 0; row <= rings + 1; row++)
        {
            int ring = row <= rings / 2 ? row : row - 1; float phi = MathF.PI * ring / rings, center = row <= rings / 2 ? half : -half;
            for (int column = 0; column <= columns; column++)
            {
                float theta = 2 * MathF.PI * column / columns;
                var n = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                vertices.Add(new(n * radius + new Vector3(0, center, 0), n, new((float)column / columns, (float)row / (rings + 1))));
            }
        }
        for (uint row = 0; row < rings + 1; row++) for (uint col = 0; col < columns; col++)
        { uint a = row * (columns + 1) + col, b = a + columns + 1; indices.AddRange([a, b, a + 1, a + 1, b, b + 1]); }
        return Mesh("rice/capsule", vertices, indices);
    }
    private static string PoseHash(RiceGrainState[] grains, RiceBowlPose bowl)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); byte[] bytes = new byte[8];
        void Append(long value) { BinaryPrimitives.WriteInt64LittleEndian(bytes, value); hash.AppendData(bytes); }
        // A tiny reusable staging array avoids any float-derived canonical state.
        long[] bowlValues = [bowl.Position.XRaw, bowl.Position.YRaw, bowl.Position.ZRaw, bowl.Orientation.XRaw, bowl.Orientation.YRaw, bowl.Orientation.ZRaw, bowl.Orientation.WRaw];
        foreach (long value in bowlValues) Append(value);
        foreach (var grain in grains)
        {
            Append(grain.Position.XRaw); Append(grain.Position.YRaw); Append(grain.Position.ZRaw);
            Append(grain.Axis.XRaw); Append(grain.Axis.YRaw); Append(grain.Axis.ZRaw);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static float Float(long raw) => (float)((double)raw / Fix64.Scale);
    private static Vector3 Vector(PhysicsVector3 value) => new(Float(value.XRaw), Float(value.YRaw), Float(value.ZRaw));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
