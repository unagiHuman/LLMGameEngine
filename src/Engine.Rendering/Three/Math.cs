using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    // Keep the existing float math and packed GPU representations behind the number API.
    private static float ToFloat(double value) => (float)value;
    private static int FloorToInt(double value) => checked((int)Math.Floor(value));

    /// <summary>A mutable numerical array that rounds writes to float32.</summary>
    public sealed class Float32Array(int length)
    {
        internal float[] Storage { get; } = new float[length];
        public int Length => Storage.Length;
        public double this[int index] { get => Storage[index]; set => Storage[index] = ToFloat(value); }
    }

    public sealed class Vector2(double x = 0, double y = 0)
    {
        private N.Vector2 current = new(ToFloat(x), ToFloat(y));
        public double x { get => current.X; set => current.X = ToFloat(value); }
        public double y { get => current.Y; set => current.Y = ToFloat(value); }
        public double width { get => x; set => x = value; }
        public double height { get => y; set => y = value; }
        internal N.Vector2 value => current;
        public Vector2 set(double x, double y)
        {
            current = new(ToFloat(x), ToFloat(y));
            return this;
        }
        public Vector2 normalize()
        {
            float length = current.Length();
            return length == 0 ? this : set(current.X / length, current.Y / length);
        }
    }

    public static class MathUtils
    {
        public static double lerp(double x, double y, double t)
        {
            float weight = ToFloat(t);
            return (1 - weight) * ToFloat(x) + weight * ToFloat(y);
        }

        public static double randFloat(double low, double high)
        {
            float minimum = ToFloat(low);
            return minimum + (ToFloat(high) - minimum) * Random.Shared.NextSingle();
        }

        public static double randFloatSpread(double range) => ToFloat(range) * (.5f - Random.Shared.NextSingle());
    }

    /// <summary>A mutable XYZ vector. Matrix elements follow the Three.js column order.</summary>
    public sealed class Vector3(double x = 0, double y = 0, double z = 0)
    {
        private N.Vector3 current = new(ToFloat(x), ToFloat(y), ToFloat(z));
        public double x { get => current.X; set => current.X = ToFloat(value); }
        public double y { get => current.Y; set => current.Y = ToFloat(value); }
        public double z { get => current.Z; set => current.Z = ToFloat(value); }
        internal N.Vector3 value => current;

        internal Vector3 set(N.Vector3 v)
        {
            current = v;
            return this;
        }
        public Vector3 set(double x, double y, double z) => set(new N.Vector3(ToFloat(x), ToFloat(y), ToFloat(z)));

        public Vector3 copy(Vector3 v) => set(v.value);
        public Vector3 setScalar(double scalar) => set(scalar, scalar, scalar);
        public Vector3 clone() => new(x, y, z);
        public Vector3 add(Vector3 v) => set(value + v.value);
        public Vector3 sub(Vector3 v) => set(value - v.value);
        public Vector3 addScaledVector(Vector3 v, double s) => set(value + v.value * ToFloat(s));
        public Vector3 multiplyScalar(double s) => set(value * ToFloat(s));
        public Vector3 normalize()
        {
            float len = value.Length();
            return len == 0 ? this : multiplyScalar(1 / len);
        }

        public Vector3 cross(Vector3 v) => crossVectors(this, v);
        public Vector3 crossVectors(Vector3 a, Vector3 b) => set(N.Vector3.Cross(a.value, b.value));
        public double dot(Vector3 v) => N.Vector3.Dot(value, v.value);
        public double length() => value.Length();
        public double distanceTo(Vector3 v) => N.Vector3.Distance(value, v.value);
        public Vector3 applyMatrix4(Matrix4 m)
        {
            var p = N.Vector4.Transform(new N.Vector4(value, 1), m.value);
            return set(p.X / p.W, p.Y / p.W, p.Z / p.W);
        }

        public Vector3 applyQuaternion(Quaternion q) => set(N.Vector3.Transform(value, q.value));
        public Vector3 lerp(Vector3 v, double alpha) => set(value + (v.value - value) * ToFloat(alpha));
    }

    /// <summary>A mutable matrix with column-major elements and column-vector semantics.</summary>
    public sealed class Matrix4
    {
        private readonly float[] storage = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
        public Elements elements { get; }
        internal N.Vector4 Column(int index) => new(storage[index * 4], storage[index * 4 + 1],
            storage[index * 4 + 2], storage[index * 4 + 3]);

        public Matrix4() => elements = new(storage);

        public sealed class Elements : IReadOnlyList<double>
        {
            private readonly float[] storage;
            internal Elements(float[] storage) => this.storage = storage;
            public int Length => storage.Length;
            public int Count => Length;
            public double this[int index] { get => storage[index]; set => storage[index] = ToFloat(value); }
            public IEnumerator<double> GetEnumerator()
            {
                foreach (float value in storage) yield return value;
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        // A row-vector numerics matrix is the transpose of the Three.js matrix.
        internal N.Matrix4x4 value => new(
            storage[0], storage[1], storage[2], storage[3],
            storage[4], storage[5], storage[6], storage[7],
            storage[8], storage[9], storage[10], storage[11],
            storage[12], storage[13], storage[14], storage[15]);

        internal Matrix4 set(N.Matrix4x4 m)
        {
            (storage[0], storage[1], storage[2], storage[3]) = (m.M11, m.M12, m.M13, m.M14);
            (storage[4], storage[5], storage[6], storage[7]) = (m.M21, m.M22, m.M23, m.M24);
            (storage[8], storage[9], storage[10], storage[11]) = (m.M31, m.M32, m.M33, m.M34);
            (storage[12], storage[13], storage[14], storage[15]) = (m.M41, m.M42, m.M43, m.M44);
            return this;
        }

        public Matrix4 set(double n11, double n12, double n13, double n14, double n21, double n22, double n23, double n24,
            double n31, double n32, double n33, double n34, double n41, double n42, double n43, double n44)
            => set(new N.Matrix4x4(ToFloat(n11), ToFloat(n21), ToFloat(n31), ToFloat(n41),
                ToFloat(n12), ToFloat(n22), ToFloat(n32), ToFloat(n42),
                ToFloat(n13), ToFloat(n23), ToFloat(n33), ToFloat(n43),
                ToFloat(n14), ToFloat(n24), ToFloat(n34), ToFloat(n44)));

        public Matrix4 identity() => set(N.Matrix4x4.Identity);
        public Matrix4 copy(Matrix4 m) => set(m.value);
        public Matrix4 clone() => new Matrix4().copy(this);
        public Matrix4 makeRotationY(double radians) => set(N.Matrix4x4.CreateRotationY(ToFloat(radians)));
        public Matrix4 multiply(Matrix4 m) => set(m.value * value);
        public Matrix4 premultiply(Matrix4 m) => set(value * m.value);
        public Matrix4 compose(Vector3 position, Quaternion quaternion, Vector3 scale)
            => set(Compose(position, quaternion, scale));

        /// <summary>Extract translation, rotation and scale. A reflected transform puts the negative sign on X.</summary>
        public Matrix4 decompose(Vector3 position, Quaternion quaternion, Vector3 scale)
        {
            var matrix = value;
            var x = new N.Vector3(matrix.M11, matrix.M12, matrix.M13);
            var y = new N.Vector3(matrix.M21, matrix.M22, matrix.M23);
            var z = new N.Vector3(matrix.M31, matrix.M32, matrix.M33);
            // Use double intermediates for the lengths so large or subnormal float32 scales remain representable.
            static double Length(N.Vector3 row) => Math.Sqrt((double)row.X * row.X + (double)row.Y * row.Y + (double)row.Z * row.Z);
            double sx = Length(x), sy = Length(y), sz = Length(z);
            if (sx != 0 && sy != 0 && sz != 0)
            {
                x = new(ToFloat(x.X / sx), ToFloat(x.Y / sx), ToFloat(x.Z / sx));
                y = new(ToFloat(y.X / sy), ToFloat(y.Y / sy), ToFloat(y.Z / sy));
                z = new(ToFloat(z.X / sz), ToFloat(z.Y / sz), ToFloat(z.Z / sz));
                if (N.Vector3.Dot(x, N.Vector3.Cross(y, z)) < 0)
                {
                    sx = -sx;
                    x = -x;
                }
            }
            position.set(matrix.Translation);
            quaternion.set(sx == 0 || sy == 0 || sz == 0 ? N.Quaternion.Identity : N.Quaternion.CreateFromRotationMatrix(new(
                x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
            scale.set(sx, sy, sz);
            return this;
        }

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

        public Quaternion(double x = 0, double y = 0, double z = 0, double w = 1) => current = new(ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w));
        public double x { get => current.X; set => set(value, y, z, w); }
        public double y { get => current.Y; set => set(x, value, z, w); }
        public double z { get => current.Z; set => set(x, y, value, w); }
        public double w { get => current.W; set => set(x, y, z, value); }

        internal Quaternion set(N.Quaternion q, bool notify = true)
        {
            current = q;
            if (notify) Changed?.Invoke();
            return this;
        }

        public Quaternion set(double x, double y, double z, double w) => set(new N.Quaternion(ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w)));
        public Quaternion copy(Quaternion q) => set(q.value);
        public Quaternion clone() => new(x, y, z, w);
        public Quaternion identity() => set(N.Quaternion.Identity);
        public Quaternion setFromEuler(Euler e) => set(e.ToQuaternion());
        public Quaternion setFromAxisAngle(Vector3 axis, double angle) => set(N.Quaternion.CreateFromAxisAngle(axis.value, ToFloat(angle)));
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

        public Euler(double x = 0, double y = 0, double z = 0, string order = "XYZ")
        {
            axes = ValidateOrder(order);
            (ax, ay, az) = (ToFloat(x), ToFloat(y), ToFloat(z));
        }

        public double x { get => ax; set => set(value, ay, az); }
        public double y { get => ay; set => set(ax, value, az); }
        public double z { get => az; set => set(ax, ay, value); }
        public string order { get => axes; set => set(ax, ay, az, value); }

        public Euler set(double x, double y, double z, string? order = null)
        {
            axes = ValidateOrder(order ?? axes);
            (ax, ay, az) = (ToFloat(x), ToFloat(y), ToFloat(z));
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
        private N.Vector3 current = N.Vector3.One;
        internal N.Vector3 value => current;
        public double r { get => current.X; set => current.X = ToFloat(value); }
        public double g { get => current.Y; set => current.Y = ToFloat(value); }
        public double b { get => current.Z; set => current.Z = ToFloat(value); }

        public Color() { }
        public Color(int hex) => set(hex);
        public static implicit operator Color(int hex) => new(hex);
        public Color(double r, double g, double b) => setRGB(r, g, b);

        public Color set(int hex) => setRGB(Linear(hex >> 16), Linear(hex >> 8), Linear(hex));
        public Color set(Color color) => copy(color);

        public Color setRGB(double r, double g, double b)
        {
            current = new(ToFloat(r), ToFloat(g), ToFloat(b));
            return this;
        }

        public Color copy(Color color) => setRGB(color.r, color.g, color.b);
        public Color setHSL(double h, double s, double l) => SetHsl(ToFloat(h), ToFloat(s), ToFloat(l));

        private Color SetHsl(float h, float s, float l)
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
        public Color lerp(Color color, double alpha)
        {
            float weight = ToFloat(alpha);
            var (r, g, b) = (value.X, value.Y, value.Z);
            return setRGB(r + (color.value.X - r) * weight, g + (color.value.Y - g) * weight, b + (color.value.Z - b) * weight);
        }

        private static float Linear(int channel)
        {
            float v = (channel & 255) / 255f;
            return v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f);
        }
    }
}
