using N = System.Numerics;
using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public const int WebGLCoordinateSystem = 2000;
    public const int WebGPUCoordinateSystem = 2001;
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

    public sealed partial class Vector2
    {
        private N.Vector2 current;
        public Vector2(double x = 0, double y = 0)
        {
            current = new(ToFloat(x), ToFloat(y));
            ThreeAnimationObserver.Constructed(nameof(Vector2));
        }
        public double x { get => current.X; set => current.X = ToFloat(value); }
        public double y { get => current.Y; set => current.Y = ToFloat(value); }
        public double width { get => x; set => x = value; }
        public double height { get => y; set => y = value; }
        internal N.Vector2 value => current;
        public N.Vector2 toNumerics() => current;
        public Vector2 set(N.Vector2 v) { current = v; return this; }
        public Vector2 setComponent(int index, double value)
        {
            current[index] = ToFloat(value);
            return this;
        }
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

        public const double DEG2RAD = Math.PI / 180;
        public const double RAD2DEG = 180 / Math.PI;
        public static double degToRad(double degrees) => degrees * DEG2RAD;
        public static double radToDeg(double radians) => radians * RAD2DEG;
        public static double clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
        public static double inverseLerp(double x, double y, double value) => x != y ? (value - x) / (y - x) : 0;
        public static double mapLinear(double x, double a1, double a2, double b1, double b2) => b1 + (x - a1) * (b2 - b1) / (a2 - a1);
        public static double damp(double x, double y, double lambda, double dt) => lerp(x, y, 1 - Math.Exp(-lambda * dt));
        public static double euclideanModulo(double n, double m) => ((n % m) + m) % m;
        public static double pingpong(double x, double length = 1) => length - Math.Abs(euclideanModulo(x, length * 2) - length);
        /// <summary>Hermite step: 0 at or below min, 1 at or above max.</summary>
        public static double smoothstep(double x, double min, double max)
        {
            if (x <= min) return 0;
            if (x >= max) return 1;
            x = (x - min) / (max - min);
            return x * x * (3 - 2 * x);
        }
        public static double smootherstep(double x, double min, double max)
        {
            if (x <= min) return 0;
            if (x >= max) return 1;
            x = (x - min) / (max - min);
            return x * x * x * (x * (x * 6 - 15) + 10);
        }
        public static int randInt(int low, int high) => low + Random.Shared.Next(high - low + 1);
        public static bool isPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
        public static int ceilPowerOfTwo(int value) => value <= 1 ? 1 : 1 << (32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(value - 1)));
        public static int floorPowerOfTwo(int value) => value <= 1 ? 1 : 1 << (31 - System.Numerics.BitOperations.LeadingZeroCount((uint)value));
        public static string generateUUID() => Guid.NewGuid().ToString().ToUpperInvariant();
    }

    /// <summary>A mutable XYZ vector. Matrix elements follow the Three.js column order.</summary>
    public sealed partial class Vector3
    {
        private N.Vector3 standalone;
        public Vector3(double x = 0, double y = 0, double z = 0)
        {
            standalone = new(ToFloat(x), ToFloat(y), ToFloat(z));
            ThreeAnimationObserver.Constructed(nameof(Vector3));
        }
        private N.Vector3[]? column;
        private TransformTable? table;
        private int slot;
        private ref N.Vector3 current => ref (column is null ? ref standalone : ref column[slot]);
        internal void Bind(TransformTable owner, N.Vector3[] values, int index)
        {
            values[index] = current;
            (table, column, slot) = (owner, values, index);
        }
        internal void Unbind()
        {
            standalone = current;
            table = null;
            column = null;
        }
        public double x { get => current.X; set { current.X = ToFloat(value); table?.Mark(slot); } }
        public double y { get => current.Y; set { current.Y = ToFloat(value); table?.Mark(slot); } }
        public double z { get => current.Z; set { current.Z = ToFloat(value); table?.Mark(slot); } }
        internal N.Vector3 value => current;

        public N.Vector3 toNumerics() => current;
        public Vector3 set(N.Vector3 v)
        {
            current = v;
            table?.Mark(slot);
            return this;
        }
        public Vector3 set(double x, double y, double z) => set(new N.Vector3(ToFloat(x), ToFloat(y), ToFloat(z)));

        public Vector3 copy(Vector3 v) => set(v.value);
        public Vector3 setX(double x) { this.x = x; return this; }
        public Vector3 setY(double y) { this.y = y; return this; }
        public Vector3 setZ(double z) { this.z = z; return this; }
        /// <summary>World space to normalized device coordinates (x, y, z in -1..1), from camera.matrixWorldInverse and projectionMatrix.</summary>
        public Vector3 project(Camera camera) => applyMatrix4(camera.matrixWorldInverse).applyMatrix4(camera.projectionMatrix);
        /// <summary>Normalized device coordinates to world space, from camera.projectionMatrixInverse and matrixWorld.</summary>
        public Vector3 unproject(Camera camera) => applyMatrix4(camera.projectionMatrixInverse).applyMatrix4(camera.matrixWorld);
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
        public Vector3 applyEuler(Euler euler) => set(N.Vector3.Transform(value, euler.ToQuaternion()));
        /// <summary>Rotate about a unit axis by angle radians.</summary>
        public Vector3 applyAxisAngle(Vector3 axis, double angle)
            => set(N.Vector3.Transform(value, N.Quaternion.CreateFromAxisAngle(axis.value, ToFloat(angle))));
        /// <summary>Reflect this vector about a plane with the given unit normal.</summary>
        public Vector3 reflect(Vector3 normal) => set(N.Vector3.Reflect(value, normal.value));
        public Vector3 setComponent(int index, double value)
        {
            current[index] = ToFloat(value);
            table?.Mark(slot);
            return this;
        }
        public Vector3 lerp(Vector3 v, double alpha) => set(value + (v.value - value) * ToFloat(alpha));
        public Vector3 lerpVectors(Vector3 a, Vector3 b, double alpha) => set(a.value + (b.value - a.value) * ToFloat(alpha));
        public Vector3 addVectors(Vector3 a, Vector3 b) => set(a.value + b.value);
        public Vector3 subVectors(Vector3 a, Vector3 b) => set(a.value - b.value);
        public Vector3 multiply(Vector3 v) => set(value * v.value);
        public Vector3 divideScalar(double s) => multiplyScalar(1 / s);
        public Vector3 negate() => set(-value);
        public double lengthSq() => value.LengthSquared();
        public double distanceToSquared(Vector3 v) => N.Vector3.DistanceSquared(value, v.value);
        public Vector3 setLength(double length) => normalize().multiplyScalar(length);
        public Vector3 transformDirection(Matrix4 m) => set(N.Vector3.Normalize(N.Vector3.TransformNormal(value, m.value)));
        /// <summary>Read the translation column of a matrix, such as Object3D.matrixWorld.</summary>
        public Vector3 setFromMatrixPosition(Matrix4 m) => set(m.value.Translation);
        public Vector3 setFromMatrixScale(Matrix4 m)
        {
            var v = m.value;
            return set(new N.Vector3(v.M11, v.M12, v.M13).Length(), new N.Vector3(v.M21, v.M22, v.M23).Length(), new N.Vector3(v.M31, v.M32, v.M33).Length());
        }
        public Vector3 setFromMatrixColumn(Matrix4 m, int index) => set(m.elements[index * 4], m.elements[index * 4 + 1], m.elements[index * 4 + 2]);
        /// <summary>phi is the polar angle from +Y and theta the azimuth around +Y measured from +Z.</summary>
        public Vector3 setFromSphericalCoords(double radius, double phi, double theta)
        {
            double sinPhiRadius = Math.Sin(phi) * radius;
            return set(sinPhiRadius * Math.Sin(theta), Math.Cos(phi) * radius, sinPhiRadius * Math.Cos(theta));
        }
        public Vector3 setFromCylindricalCoords(double radius, double theta, double y)
            => set(radius * Math.Sin(theta), y, radius * Math.Cos(theta));
        /// <summary>Read item index of an attribute with itemSize 2 or more (z is 0 for itemSize 2).</summary>
        public Vector3 fromBufferAttribute(BufferAttribute attribute, int index)
        {
            ArgumentNullException.ThrowIfNull(attribute);
            return set(attribute.getX(index), attribute.getY(index), attribute.itemSize > 2 ? attribute.getZ(index) : 0);
        }
        public Vector3 fromArray(IReadOnlyList<double> array, int offset = 0) => set(array[offset], array[offset + 1], array[offset + 2]);
        public double[] toArray() => [x, y, z];
        public bool equals(Vector3 v) => value == v.value;
        public double angleTo(Vector3 v)
        {
            double denominator = Math.Sqrt(lengthSq() * v.lengthSq());
            return denominator == 0 ? Math.PI / 2 : Math.Acos(Math.Clamp(dot(v) / denominator, -1, 1));
        }
    }

    /// <summary>A mutable XYZW vector with float32 components.</summary>
    public sealed partial class Vector4
    {
        private N.Vector4 current;
        public Vector4(double x = 0, double y = 0, double z = 0, double w = 1)
        {
            current = new(ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w));
            ThreeAnimationObserver.Constructed(nameof(Vector4));
        }
        public double x { get => current.X; set => current.X = ToFloat(value); }
        public double y { get => current.Y; set => current.Y = ToFloat(value); }
        public double z { get => current.Z; set => current.Z = ToFloat(value); }
        public double w { get => current.W; set => current.W = ToFloat(value); }
        public double width { get => z; set => z = value; }
        public double height { get => w; set => w = value; }
        internal N.Vector4 value => current;
        public N.Vector4 toNumerics() => current;
        public Vector4 set(N.Vector4 v) { current = v; return this; }
        public Vector4 setComponent(int index, double value)
        {
            current[index] = ToFloat(value);
            return this;
        }

        public Vector4 set(double x, double y, double z, double w)
        {
            current = new(ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w));
            return this;
        }

        public Vector4 copy(Vector4 source)
        {
            current = source.value;
            return this;
        }

        public Vector4 clone() => new(x, y, z, w);
    }

    /// <summary>A mutable 3×3 matrix with column-major elements and column-vector semantics.</summary>
    public sealed partial class Matrix3
    {
        private readonly float[] storage = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        public Matrix4.Elements elements { get; }
        public bool isMatrix3 => true;

        public Matrix3() => elements = new(storage);

        public Matrix3(double n11, double n12, double n13, double n21, double n22, double n23,
            double n31, double n32, double n33) : this() => set(n11, n12, n13, n21, n22, n23, n31, n32, n33);

        public Matrix3 set(double n11, double n12, double n13, double n21, double n22, double n23,
            double n31, double n32, double n33)
        {
            (storage[0], storage[1], storage[2]) = (ToFloat(n11), ToFloat(n21), ToFloat(n31));
            (storage[3], storage[4], storage[5]) = (ToFloat(n12), ToFloat(n22), ToFloat(n32));
            (storage[6], storage[7], storage[8]) = (ToFloat(n13), ToFloat(n23), ToFloat(n33));
            return this;
        }

        public Matrix3 identity() => set(1, 0, 0, 0, 1, 0, 0, 0, 1);
        public Matrix3 copy(Matrix3 m) { m.storage.CopyTo(storage, 0); return this; }
        public Matrix3 clone() => new Matrix3().copy(this);

        internal N.Vector3 Column(int i) => new(storage[3 * i], storage[3 * i + 1], storage[3 * i + 2]);
    }

    /// <summary>A mutable matrix with column-major elements and column-vector semantics.</summary>
    public sealed partial class Matrix4
    {
        private readonly float[] storage = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
        public Elements elements { get; }
        public bool isMatrix4 => true;
        internal N.Vector4 Column(int index) => new(storage[index * 4], storage[index * 4 + 1],
            storage[index * 4 + 2], storage[index * 4 + 3]);

        public Matrix4()
        {
            elements = new(storage);
            ThreeAnimationObserver.Constructed(nameof(Matrix4));
        }
        public Matrix4(double n11, double n12, double n13, double n14, double n21, double n22, double n23, double n24,
            double n31, double n32, double n33, double n34, double n41, double n42, double n43, double n44) : this()
            => set(n11, n12, n13, n14, n21, n22, n23, n24, n31, n32, n33, n34, n41, n42, n43, n44);

        public sealed class Elements : IReadOnlyList<double>
        {
            private readonly float[] storage;
            internal Elements(float[] storage) => this.storage = storage;
            public int Length => storage.Length;
            public int Count => Length;
            internal TransformTable? Table;
            internal int Slot;
            internal void Written() => Table?.Mark(Slot);
            public double this[int index] { get => storage[index]; set { storage[index] = ToFloat(value); Written(); } }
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

        /// <summary>Row-vector form. Translation is M41, M42, M43.</summary>
        public N.Matrix4x4 toNumerics() => value;
        public Matrix4 set(N.Matrix4x4 m)
        {
            elements.Written();
            return WriteLocal(m);
        }

        internal Matrix4 WriteLocal(N.Matrix4x4 m)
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
        public Matrix4 makeTranslation(double x, double y, double z)
            => set(N.Matrix4x4.CreateTranslation(ToFloat(x), ToFloat(y), ToFloat(z)));
        public Matrix4 makeTranslation(Vector3 translation) => set(N.Matrix4x4.CreateTranslation(translation.value));
        public Matrix4 makeRotationX(double radians) => set(N.Matrix4x4.CreateRotationX(ToFloat(radians)));
        public Matrix4 makeRotationY(double radians) => set(N.Matrix4x4.CreateRotationY(ToFloat(radians)));
        public Matrix4 makeRotationZ(double radians) => set(N.Matrix4x4.CreateRotationZ(ToFloat(radians)));
        public Matrix4 makeRotationAxis(Vector3 axis, double radians)
            => set(N.Matrix4x4.CreateFromAxisAngle(axis.value, ToFloat(radians)));
        public Matrix4 makeRotationFromEuler(Euler euler) => set(N.Matrix4x4.CreateFromQuaternion(euler.ToQuaternion()));
        public Matrix4 makeRotationFromQuaternion(Quaternion quaternion) => set(N.Matrix4x4.CreateFromQuaternion(quaternion.value));
        public Matrix4 makeScale(double x, double y, double z) => set(N.Matrix4x4.CreateScale(ToFloat(x), ToFloat(y), ToFloat(z)));
        public Matrix4 makeShear(double xy, double xz, double yx, double yz, double zx, double zy)
            => set(1, yx, zx, 0, xy, 1, zy, 0, xz, yz, 1, 0, 0, 0, 0, 1);
        public Matrix4 makePerspective(double left, double right, double top, double bottom, double near, double far,
            int coordinateSystem = WebGLCoordinateSystem, bool reversedDepth = false)
        {
            var (nearDepth, farDepth) = ClipDepths(coordinateSystem, reversedDepth);
            double width = right - left, height = top - bottom, depth = far - near;
            return set(2 * near / width, 0, (right + left) / width, 0,
                0, 2 * near / height, (top + bottom) / height, 0,
                0, 0, (near * nearDepth - far * farDepth) / depth, (nearDepth - farDepth) * near * far / depth,
                0, 0, -1, 0);
        }

        public Matrix4 makeOrthographic(double left, double right, double top, double bottom, double near, double far,
            int coordinateSystem = WebGLCoordinateSystem, bool reversedDepth = false)
        {
            var (nearDepth, farDepth) = ClipDepths(coordinateSystem, reversedDepth);
            double width = right - left, height = top - bottom;
            double scaleZ = (nearDepth - farDepth) / (far - near);
            return set(2 / width, 0, 0, -(right + left) / width,
                0, 2 / height, 0, -(top + bottom) / height,
                0, 0, scaleZ, nearDepth + near * scaleZ,
                0, 0, 0, 1);
        }

        private static (double Near, double Far) ClipDepths(int coordinateSystem, bool reversed)
            => reversed ? (1, 0) : coordinateSystem switch
            {
                WebGLCoordinateSystem => (-1, 1),
                WebGPUCoordinateSystem => (0, 1),
                _ => throw new RenderContractException("THREE_MATRIX_COORDINATE_SYSTEM", "Use WebGLCoordinateSystem or WebGPUCoordinateSystem.")
            };
        public Matrix4 multiply(Matrix4 m) => set(m.value * value);
        public Matrix4 premultiply(Matrix4 m) => set(value * m.value);
        public Matrix4 multiplyMatrices(Matrix4 a, Matrix4 b) => set(b.value * a.value);
        public Matrix4 multiplyScalar(double scalar) => set(value * ToFloat(scalar));
        public Matrix4 transpose() => set(N.Matrix4x4.Transpose(value));
        public Matrix4 invert() => set(N.Matrix4x4.Invert(value, out var inverse) ? inverse : default);
        public double determinant() => value.GetDeterminant();
        public double determinantAffine()
        {
            var matrix = value;
            return N.Vector3.Dot(new(matrix.M11, matrix.M12, matrix.M13),
                N.Vector3.Cross(new(matrix.M21, matrix.M22, matrix.M23), new(matrix.M31, matrix.M32, matrix.M33)));
        }
        public Matrix4 setPosition(double x, double y, double z)
        {
            (storage[12], storage[13], storage[14]) = (ToFloat(x), ToFloat(y), ToFloat(z));
            elements.Written();
            return this;
        }
        public Matrix4 setPosition(Vector3 position) => setPosition(position.x, position.y, position.z);
        public Matrix4 copyPosition(Matrix4 matrix) => setPosition(matrix.storage[12], matrix.storage[13], matrix.storage[14]);
        public Matrix4 scale(Vector3 axes) => set(N.Matrix4x4.CreateScale(axes.value) * value);
        public double getMaxScaleOnAxis()
            => Math.Sqrt(Math.Max(Basis(0).LengthSquared(), Math.Max(Basis(1).LengthSquared(), Basis(2).LengthSquared())));
        private N.Vector3 Basis(int column) => new(storage[column * 4], storage[column * 4 + 1], storage[column * 4 + 2]);
        public Matrix4 extractBasis(Vector3 xAxis, Vector3 yAxis, Vector3 zAxis)
        {
            bool singular = determinantAffine() == 0;
            xAxis.set(singular ? N.Vector3.UnitX : Basis(0));
            yAxis.set(singular ? N.Vector3.UnitY : Basis(1));
            zAxis.set(singular ? N.Vector3.UnitZ : Basis(2));
            return this;
        }
        public Matrix4 makeBasis(Vector3 xAxis, Vector3 yAxis, Vector3 zAxis)
            => SetBasis(xAxis.value, yAxis.value, zAxis.value, N.Matrix4x4.Identity);
        public Matrix4 extractRotation(Matrix4 matrix)
            => matrix.determinantAffine() == 0 ? identity() : SetBasis(N.Vector3.Normalize(matrix.Basis(0)),
                N.Vector3.Normalize(matrix.Basis(1)), N.Vector3.Normalize(matrix.Basis(2)), N.Matrix4x4.Identity);

        public Matrix4 lookAt(Vector3 eye, Vector3 target, Vector3 up)
        {
            var z = eye.value - target.value;
            z = z == N.Vector3.Zero ? N.Vector3.UnitZ : N.Vector3.Normalize(z);
            var x = N.Vector3.Cross(up.value, z);
            if (x == N.Vector3.Zero)
            {
                // An up vector parallel to the view direction leaves roll underdetermined.
                z = N.Vector3.Normalize(z + .0001f * (MathF.Abs(up.value.Z) == 1 ? N.Vector3.UnitX : N.Vector3.UnitZ));
                x = N.Vector3.Cross(up.value, z);
            }
            x = x == N.Vector3.Zero ? x : N.Vector3.Normalize(x);
            return SetBasis(x, N.Vector3.Cross(z, x), z, value);
        }

        private Matrix4 SetBasis(N.Vector3 x, N.Vector3 y, N.Vector3 z, N.Matrix4x4 rest)
            => set(new N.Matrix4x4(x.X, x.Y, x.Z, rest.M14, y.X, y.Y, y.Z, rest.M24,
                z.X, z.Y, z.Z, rest.M34, rest.M41, rest.M42, rest.M43, rest.M44));

        public bool equals(Matrix4 matrix) => value == matrix.value;
        public Matrix4 fromArray(IReadOnlyList<double> array, int offset = 0)
        {
            ArgumentNullException.ThrowIfNull(array);
            if (offset < 0 || offset > array.Count - 16) throw new ArgumentOutOfRangeException(nameof(offset));
            elements.Written();
            for (int i = 0; i < storage.Length; i++) storage[i] = ToFloat(array[offset + i]);
            return this;
        }

        public Matrix4 fromArray(Float32Array array, int offset = 0)
        {
            ArgumentNullException.ThrowIfNull(array);
            if (offset < 0 || offset > array.Length - 16) throw new ArgumentOutOfRangeException(nameof(offset));
            array.Storage.AsSpan(offset, storage.Length).CopyTo(storage);
            elements.Written();
            return this;
        }

        public double[] toArray(double[]? array = null, int offset = 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            array ??= new double[checked(offset + 16)];
            if (offset > array.Length - 16) throw new ArgumentOutOfRangeException(nameof(offset));
            for (int i = 0; i < storage.Length; i++) array[offset + i] = storage[i];
            return array;
        }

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
    public sealed partial class Quaternion
    {
        private N.Quaternion standalone;
        private TransformTable? table;
        private int slot;
        private ref N.Quaternion current => ref (table is null ? ref standalone : ref table.Rotation[slot]);
        internal void Bind(TransformTable owner, int index)
        {
            owner.Rotation[index] = current;
            (table, slot) = (owner, index);
        }
        internal void Unbind()
        {
            standalone = current;
            table = null;
        }
        internal Action? Changed;
        internal N.Quaternion value => current;

        public Quaternion(double x = 0, double y = 0, double z = 0, double w = 1)
        {
            current = new(ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w));
            ThreeAnimationObserver.Constructed(nameof(Quaternion));
        }
        public double x { get => current.X; set => set(value, y, z, w); }
        public double y { get => current.Y; set => set(x, value, z, w); }
        public double z { get => current.Z; set => set(x, y, value, w); }
        public double w { get => current.W; set => set(x, y, z, value); }

        public N.Quaternion toNumerics() => current;
        public Quaternion set(N.Quaternion q) => set(q, notify: true);
        internal Quaternion set(N.Quaternion q, bool notify)
        {
            current = q;
            table?.Mark(slot);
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
        public Quaternion invert() => set(N.Quaternion.Conjugate(current));
        public Quaternion conjugate() => set(N.Quaternion.Conjugate(current));
        public Quaternion multiplyQuaternions(Quaternion a, Quaternion b) => set(a.value * b.value);
        public double dot(Quaternion q) => N.Quaternion.Dot(current, q.value);
        public double angleTo(Quaternion q)
        {
            // atan2 of the relative rotation keeps small angles accurate in float storage (acos of a dot near 1 does not).
            var d = N.Quaternion.Conjugate(current) * q.value;
            return 2 * Math.Atan2(new N.Vector3(d.X, d.Y, d.Z).Length(), Math.Abs(d.W));
        }
        public Quaternion setFromRotationMatrix(Matrix4 m) => set(N.Quaternion.CreateFromRotationMatrix(m.value));
        public Quaternion setFromUnitVectors(Vector3 from, Vector3 to)
        {
            var a = from.value; var b = to.value;
            float r = N.Vector3.Dot(a, b) + 1;
            N.Vector3 axis;
            if (r < 1e-6f)
            {
                r = 0;
                axis = MathF.Abs(a.X) > MathF.Abs(a.Z) ? new(-a.Y, a.X, 0) : new(0, -a.Z, a.Y);
            }
            else axis = N.Vector3.Cross(a, b);
            return set(N.Quaternion.Normalize(new(axis, r)));
        }
        /// <summary>Spherical linear interpolation along the shorter arc from this rotation toward q.</summary>
        public Quaternion slerp(Quaternion q, double t) => set(Slerp(current, q.value, t));
        public Quaternion slerpQuaternions(Quaternion a, Quaternion b, double t) => set(Slerp(a.value, b.value, t));

        private static N.Quaternion Slerp(N.Quaternion a, N.Quaternion b, double t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            double cos = N.Quaternion.Dot(a, b);
            if (cos < 0) { b = N.Quaternion.Negate(b); cos = -cos; }
            if (cos >= 1) return a;
            double wa, wb;
            if (cos > .9995)
            {
                // Nearly parallel: a normalized linear blend has the same direction to float precision.
                (wa, wb) = (1 - t, t);
                var blend = new N.Quaternion((float)(a.X * wa + b.X * wb), (float)(a.Y * wa + b.Y * wb), (float)(a.Z * wa + b.Z * wb), (float)(a.W * wa + b.W * wb));
                return N.Quaternion.Normalize(blend);
            }
            double angle = Math.Acos(cos), sin = Math.Sin(angle);
            wa = Math.Sin((1 - t) * angle) / sin;
            wb = Math.Sin(t * angle) / sin;
            return new((float)(a.X * wa + b.X * wb), (float)(a.Y * wa + b.Y * wb), (float)(a.Z * wa + b.Z * wb), (float)(a.W * wa + b.W * wb));
        }
    }

    /// <summary>Mutable intrinsic Euler angles in radians.</summary>
    public sealed partial class Euler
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
        /// <summary>Set the angles that reproduce q in the given order (or the current order).</summary>
        public Euler setFromQuaternion(Quaternion q, string? order = null)
        {
            ArgumentNullException.ThrowIfNull(q);
            axes = ValidateOrder(order ?? axes);
            Read(q.value);
            Changed?.Invoke();
            return this;
        }
        public Euler setFromRotationMatrix(Matrix4 m, string? order = null)
            => setFromQuaternion(new Quaternion().setFromRotationMatrix(m), order);
        public Euler reorder(string order) => setFromQuaternion(new Quaternion().set(ToQuaternion()), order);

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
    public sealed partial class Color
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

        /// <summary>r, g, b in colorSpace: LinearSRGBColorSpace (the default, stored as they are) or SRGBColorSpace.</summary>
        public Color setRGB(double r, double g, double b, string colorSpace) => colorSpace switch
        {
            LinearSRGBColorSpace => setRGB(r, g, b),
            SRGBColorSpace => setRGB(FromSrgb(r), FromSrgb(g), FromSrgb(b)),
            _ => throw ThreeContract.Unsupported($"Color.setRGB color space '{colorSpace}'", "Use THREE.LinearSRGBColorSpace or THREE.SRGBColorSpace.")
        };
        private static double FromSrgb(double c) => c < 0.04045 ? c * 0.0773993808 : Math.Pow(c * 0.9478672986 + 0.0521327014, 2.4);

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
