using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class Vector2(float x = 0, float y = 0)
    {
        public float x { get; set; } = x;
        public float y { get; set; } = y;
        internal N.Vector2 value => new(x, y);
        public Vector2 set(float x, float y)
        {
            (this.x, this.y) = (x, y);
            return this;
        }
        public Vector2 normalize()
        {
            float length = value.Length();
            return length == 0 ? this : set(x / length, y / length);
        }
    }

    public static class MathUtils
    {
        public static float lerp(float x, float y, float t) => (1 - t) * x + t * y;
        public static float randFloat(float low, float high) => low + (high - low) * Random.Shared.NextSingle();
        public static float randFloatSpread(float range) => range * (.5f - Random.Shared.NextSingle());
    }

    /// <summary>A mutable XYZ vector. Matrix elements follow the Three.js column order.</summary>
    public sealed class Vector3(float x = 0, float y = 0, float z = 0)
    {
        public float x { get; set; } = x;
        public float y { get; set; } = y;
        public float z { get; set; } = z;
        internal N.Vector3 value => new(x, y, z);

        internal Vector3 set(N.Vector3 v) => set(v.X, v.Y, v.Z);
        public Vector3 set(float x, float y, float z)
        {
            (this.x, this.y, this.z) = (x, y, z);
            return this;
        }

        public Vector3 copy(Vector3 v) => set(v.value);
        public Vector3 setScalar(float scalar) => set(scalar, scalar, scalar);
        public Vector3 clone() => new(x, y, z);
        public Vector3 add(Vector3 v) => set(value + v.value);
        public Vector3 sub(Vector3 v) => set(value - v.value);
        public Vector3 addScaledVector(Vector3 v, float s) => set(value + v.value * s);
        public Vector3 multiplyScalar(float s) => set(value * s);
        public Vector3 normalize()
        {
            float len = length();
            return len == 0 ? this : multiplyScalar(1 / len);
        }

        public Vector3 cross(Vector3 v) => crossVectors(this, v);
        public Vector3 crossVectors(Vector3 a, Vector3 b) => set(N.Vector3.Cross(a.value, b.value));
        public float dot(Vector3 v) => N.Vector3.Dot(value, v.value);
        public float length() => value.Length();
        public float distanceTo(Vector3 v) => N.Vector3.Distance(value, v.value);
        public Vector3 applyMatrix4(Matrix4 m)
        {
            var p = N.Vector4.Transform(new N.Vector4(value, 1), m.value);
            return set(p.X / p.W, p.Y / p.W, p.Z / p.W);
        }

        public Vector3 applyQuaternion(Quaternion q) => set(N.Vector3.Transform(value, q.value));
        public Vector3 lerp(Vector3 v, float alpha) => set(value + (v.value - value) * alpha);
    }

    /// <summary>A mutable matrix with column-major elements and column-vector semantics.</summary>
    public sealed class Matrix4
    {
        public float[] elements { get; } = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

        // A row-vector numerics matrix is the transpose of the Three.js matrix.
        internal N.Matrix4x4 value => new(
            elements[0], elements[1], elements[2], elements[3],
            elements[4], elements[5], elements[6], elements[7],
            elements[8], elements[9], elements[10], elements[11],
            elements[12], elements[13], elements[14], elements[15]);

        internal Matrix4 set(N.Matrix4x4 m)
        {
            (elements[0], elements[1], elements[2], elements[3]) = (m.M11, m.M12, m.M13, m.M14);
            (elements[4], elements[5], elements[6], elements[7]) = (m.M21, m.M22, m.M23, m.M24);
            (elements[8], elements[9], elements[10], elements[11]) = (m.M31, m.M32, m.M33, m.M34);
            (elements[12], elements[13], elements[14], elements[15]) = (m.M41, m.M42, m.M43, m.M44);
            return this;
        }

        public Matrix4 set(float n11, float n12, float n13, float n14, float n21, float n22, float n23, float n24,
            float n31, float n32, float n33, float n34, float n41, float n42, float n43, float n44)
            => set(new N.Matrix4x4(n11, n21, n31, n41, n12, n22, n32, n42,
                n13, n23, n33, n43, n14, n24, n34, n44));

        public Matrix4 identity() => set(N.Matrix4x4.Identity);
        public Matrix4 copy(Matrix4 m) => set(m.value);
        public Matrix4 clone() => new Matrix4().copy(this);
        public Matrix4 makeRotationY(float radians) => set(N.Matrix4x4.CreateRotationY(radians));
        public Matrix4 multiply(Matrix4 m) => set(m.value * value);
        public Matrix4 premultiply(Matrix4 m) => set(value * m.value);
        public Matrix4 compose(Vector3 position, Quaternion quaternion, Vector3 scale)
            => set(Compose(position, quaternion, scale));

        internal static N.Matrix4x4 Compose(Vector3 position, Quaternion quaternion, Vector3 scale)
        {
            var matrix = N.Matrix4x4.CreateScale(scale.value) * N.Matrix4x4.CreateFromQuaternion(quaternion.value);
            matrix.Translation = position.value;
            return matrix;
        }
    }

    /// <summary>A mutable quaternion. Rotations are radians and use a right-handed coordinate system.</summary>
    public sealed class Quaternion
    {
        private N.Quaternion current;
        internal Action? Changed;
        internal N.Quaternion value => current;

        public Quaternion(float x = 0, float y = 0, float z = 0, float w = 1) => current = new(x, y, z, w);
        public float x { get => current.X; set => set(value, y, z, w); }
        public float y { get => current.Y; set => set(x, value, z, w); }
        public float z { get => current.Z; set => set(x, y, value, w); }
        public float w { get => current.W; set => set(x, y, z, value); }

        internal Quaternion set(N.Quaternion q, bool notify = true)
        {
            current = q;
            if (notify) Changed?.Invoke();
            return this;
        }

        public Quaternion set(float x, float y, float z, float w) => set(new N.Quaternion(x, y, z, w));
        public Quaternion copy(Quaternion q) => set(q.value);
        public Quaternion clone() => new(x, y, z, w);
        public Quaternion identity() => set(N.Quaternion.Identity);
        public Quaternion setFromEuler(Euler e) => set(e.ToQuaternion());
        public Quaternion setFromAxisAngle(Vector3 axis, float angle) => set(N.Quaternion.CreateFromAxisAngle(axis.value, angle));
        public Quaternion multiply(Quaternion q) => set(current * q.value);
        public Quaternion premultiply(Quaternion q) => set(q.value * current);
        public Quaternion normalize() => set(current.LengthSquared() == 0 ? N.Quaternion.Identity : N.Quaternion.Normalize(current));
    }

    /// <summary>Mutable intrinsic Euler angles in radians.</summary>
    public sealed class Euler
    {
        private float ax, ay, az;
        private string axes;
        internal Action? Changed;

        public Euler(float x = 0, float y = 0, float z = 0, string order = "XYZ")
        {
            axes = ValidateOrder(order);
            (ax, ay, az) = (x, y, z);
        }

        public float x { get => ax; set => set(value, ay, az); }
        public float y { get => ay; set => set(ax, value, az); }
        public float z { get => az; set => set(ax, ay, value); }
        public string order { get => axes; set => set(ax, ay, az, value); }

        public Euler set(float x, float y, float z, string? order = null)
        {
            axes = ValidateOrder(order ?? axes);
            (ax, ay, az) = (x, y, z);
            Changed?.Invoke();
            return this;
        }

        public Euler copy(Euler e) => set(e.x, e.y, e.z, e.order);
        public Euler clone() => new(ax, ay, az, axes);

        private static string ValidateOrder(string order) => order is "XYZ" or "YXZ" or "ZXY" or "ZYX" or "YZX" or "XZY"
            ? order : throw new ArgumentException("THREE_UNSUPPORTED: Euler.order " + order, nameof(order));

        internal N.Quaternion ToQuaternion()
        {
            var qx = N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitX, ax);
            var qy = N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY, ay);
            var qz = N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitZ, az);
            return axes switch
            {
                "XYZ" => qx * qy * qz,
                "YXZ" => qy * qx * qz,
                "ZXY" => qz * qx * qy,
                "ZYX" => qz * qy * qx,
                "YZX" => qy * qz * qx,
                _ => qx * qz * qy
            };
        }

        // Extract from the column-vector rotation matrix. At gimbal lock one angle is taken as zero.
        internal void Read(N.Quaternion q)
        {
            var m = N.Matrix4x4.Transpose(N.Matrix4x4.CreateFromQuaternion(q));
            const float singular = .9999999f;
            static float Arc(float v) => MathF.Asin(Math.Clamp(v, -1, 1));
            (ax, ay, az) = axes switch
            {
                "XYZ" => MathF.Abs(m.M13) < singular
                    ? (MathF.Atan2(-m.M23, m.M33), Arc(m.M13), MathF.Atan2(-m.M12, m.M11))
                    : (MathF.Atan2(m.M32, m.M22), Arc(m.M13), 0),
                "YXZ" => MathF.Abs(m.M23) < singular
                    ? (Arc(-m.M23), MathF.Atan2(m.M13, m.M33), MathF.Atan2(m.M21, m.M22))
                    : (Arc(-m.M23), MathF.Atan2(-m.M31, m.M11), 0),
                "ZXY" => MathF.Abs(m.M32) < singular
                    ? (Arc(m.M32), MathF.Atan2(-m.M31, m.M33), MathF.Atan2(-m.M12, m.M22))
                    : (Arc(m.M32), 0, MathF.Atan2(m.M21, m.M11)),
                "ZYX" => MathF.Abs(m.M31) < singular
                    ? (MathF.Atan2(m.M32, m.M33), Arc(-m.M31), MathF.Atan2(m.M21, m.M11))
                    : (0, Arc(-m.M31), MathF.Atan2(-m.M12, m.M22)),
                "YZX" => MathF.Abs(m.M21) < singular
                    ? (MathF.Atan2(-m.M23, m.M22), MathF.Atan2(-m.M31, m.M11), Arc(m.M21))
                    : (0, MathF.Atan2(m.M13, m.M33), Arc(m.M21)),
                _ => MathF.Abs(m.M12) < singular
                    ? (MathF.Atan2(m.M32, m.M22), MathF.Atan2(m.M13, m.M11), Arc(-m.M12))
                    : (MathF.Atan2(-m.M23, m.M33), 0, Arc(-m.M12))
            };
        }
    }

    /// <summary>A mutable linear RGB color. The hexadecimal constructor and setter decode sRGB.</summary>
    public sealed class Color
    {
        public float r { get; set; } = 1;
        public float g { get; set; } = 1;
        public float b { get; set; } = 1;

        public Color() { }
        public Color(int hex) => set(hex);
        public Color(float r, float g, float b) => setRGB(r, g, b);

        public Color set(int hex) => setRGB(Linear(hex >> 16), Linear(hex >> 8), Linear(hex));
        public Color set(Color color) => copy(color);

        public Color setRGB(float r, float g, float b)
        {
            (this.r, this.g, this.b) = (r, g, b);
            return this;
        }

        public Color copy(Color color) => setRGB(color.r, color.g, color.b);
        public Color setHSL(float h, float s, float l)
        {
            h -= MathF.Floor(h);
            s = Math.Clamp(s, 0, 1);
            l = Math.Clamp(l, 0, 1);
            float chroma = (1 - MathF.Abs(2 * l - 1)) * s;
            float sector = h * 6;
            float second = chroma * (1 - MathF.Abs(sector % 2 - 1));
            float offset = l - chroma * .5f;
            var (r, g, b) = ((int)sector) switch
            {
                0 => (chroma, second, 0f), 1 => (second, chroma, 0f),
                2 => (0f, chroma, second), 3 => (0f, second, chroma),
                4 => (second, 0f, chroma), _ => (chroma, 0f, second)
            };
            return setRGB(r + offset, g + offset, b + offset);
        }
        public Color clone() => new(r, g, b);
        public Color lerp(Color color, float alpha)
            => setRGB(r + (color.r - r) * alpha, g + (color.g - g) * alpha, b + (color.b - b) * alpha);

        private static float Linear(int channel)
        {
            float v = (channel & 255) / 255f;
            return v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f);
        }
    }
}
