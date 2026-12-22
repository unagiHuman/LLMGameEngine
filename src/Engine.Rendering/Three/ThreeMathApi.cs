using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

// The rest of the Three.js math API (r174 behaviour): component-wise vector methods, Color conversions and
// styles, Matrix3, Box3, Sphere and Plane. The storage is float32, as everywhere in Engine.Three.
public static partial class THREE
{
    public sealed partial class Vector2
    {
        public bool isVector2 => true;
        public Vector2 copy(Vector2 v) => set(v.value);
        public Vector2 clone() => new(x, y);
        public double cross(Vector2 v) => x * v.y - y * v.x;
        public double angle() => Math.Atan2(-y, -x) + Math.PI;
        public double angleTo(Vector2 v)
        {
            double denominator = Math.Sqrt(lengthSq() * v.lengthSq());
            return denominator == 0 ? Math.PI / 2 : Math.Acos(MathUtils.clamp(dot(v) / denominator, -1, 1));
        }
        public double distanceToSquared(Vector2 v) => (x - v.x) * (x - v.x) + (y - v.y) * (y - v.y);
        public double distanceTo(Vector2 v) => Math.Sqrt(distanceToSquared(v));
        public Vector2 rotateAround(Vector2 center, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle), dx = x - center.x, dy = y - center.y;
            return set(dx * c - dy * s + center.x, dx * s + dy * c + center.y);
        }
        public Vector2 applyMatrix3(Matrix3 m)
        {
            var e = m.elements;
            return set(e[0] * x + e[3] * y + e[6], e[1] * x + e[4] * y + e[7]);
        }
        public Vector2 fromBufferAttribute(BufferAttribute attribute, int index) => set(attribute.getX(index), attribute.getY(index));
        public Vector2 setScalar(double scalar) => set(scalar, scalar);
        public Vector2 setX(double x) { this.x = x; return this; }
        public Vector2 setY(double y) { this.y = y; return this; }
        public Vector2 add(Vector2 v) => set(x + v.x, y + v.y);
        public Vector2 addVectors(Vector2 a, Vector2 b) => set(a.x + b.x, a.y + b.y);
        public Vector2 addScaledVector(Vector2 v, double s) => set(x + v.x * s, y + v.y * s);
        public Vector2 sub(Vector2 v) => set(x - v.x, y - v.y);
        public Vector2 subVectors(Vector2 a, Vector2 b) => set(a.x - b.x, a.y - b.y);
        public Vector2 multiply(Vector2 v) => set(x * v.x, y * v.y);
        public Vector2 multiplyScalar(double s) => set(x * s, y * s);
        public Vector2 divideScalar(double s) => multiplyScalar(1 / s);
        public Vector2 negate() => set(-x, -y);
        public double dot(Vector2 v) => x * v.x + y * v.y;
        public double lengthSq() => x * x + y * y;
        public double length() => Math.Sqrt(lengthSq());
        public Vector2 setLength(double length) => normalize().multiplyScalar(length);
        public Vector2 lerp(Vector2 v, double alpha) => set(x + (v.x - x) * alpha, y + (v.y - y) * alpha);
        public Vector2 lerpVectors(Vector2 a, Vector2 b, double alpha) => set(a.x + (b.x - a.x) * alpha, a.y + (b.y - a.y) * alpha);
        public bool equals(Vector2 v) => v.x == x && v.y == y;
        [OverloadResolutionPriority(1)]
        public Vector2 fromArray(IReadOnlyList<double> array, int offset = 0) => set(array[offset + 0], array[offset + 1]);
        public double[] toArray() => [x, y];
        public Vector2 fromArray(float[] array, int offset = 0) => set(array[offset + 0], array[offset + 1]);
        /// <summary>Writes the components at offset and returns the array.</summary>
        public float[] toArray(float[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1]) = (ToFloat(x), ToFloat(y));
            return array;
        }
        public double[] toArray(double[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1]) = (x, y);
            return array;
        }
        public Vector2 addScalar(double s) => set(x + s, y + s);
        public Vector2 subScalar(double s) => set(x - s, y - s);
        public Vector2 divide(Vector2 v) => set(x / v.x, y / v.y);
        public Vector2 min(Vector2 v) => set(Math.Min(x, v.x), Math.Min(y, v.y));
        public Vector2 max(Vector2 v) => set(Math.Max(x, v.x), Math.Max(y, v.y));
        public Vector2 clamp(Vector2 min, Vector2 max) => set(MathUtils.clamp(x, min.x, max.x), MathUtils.clamp(y, min.y, max.y));
        public Vector2 clampScalar(double min, double max) => set(MathUtils.clamp(x, min, max), MathUtils.clamp(y, min, max));
        public Vector2 floor() => set(Math.Floor(x), Math.Floor(y));
        public Vector2 ceil() => set(Math.Ceiling(x), Math.Ceiling(y));
        public Vector2 round() => set(Math.Floor(x + 0.5), Math.Floor(y + 0.5));
        public Vector2 roundToZero() => set(Math.Truncate(x), Math.Truncate(y));
        public Vector2 random() => set(Random.Shared.NextDouble(), Random.Shared.NextDouble());
        public double manhattanLength() => Math.Abs(x) + Math.Abs(y);
        public double getComponent(int index) => index switch { 0 => x, 1 => y, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
        public double manhattanDistanceTo(Vector2 v) => Math.Abs(x - v.x) + Math.Abs(y - v.y);
        public Vector2 clampLength(double min, double max)
        {
            double length = this.length();
            return divideScalar(length == 0 ? 1 : length).multiplyScalar(MathUtils.clamp(length, min, max));
        }
    }

    public sealed partial class Vector3
    {
        public Vector3 fromArray(float[] array, int offset = 0) => set(array[offset + 0], array[offset + 1], array[offset + 2]);
        /// <summary>Writes the components at offset and returns the array.</summary>
        public float[] toArray(float[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1], array[offset + 2]) = (ToFloat(x), ToFloat(y), ToFloat(z));
            return array;
        }
        public double[] toArray(double[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1], array[offset + 2]) = (x, y, z);
            return array;
        }
        public Vector3 addScalar(double s) => set(x + s, y + s, z + s);
        public Vector3 subScalar(double s) => set(x - s, y - s, z - s);
        public Vector3 divide(Vector3 v) => set(x / v.x, y / v.y, z / v.z);
        public Vector3 min(Vector3 v) => set(Math.Min(x, v.x), Math.Min(y, v.y), Math.Min(z, v.z));
        public Vector3 max(Vector3 v) => set(Math.Max(x, v.x), Math.Max(y, v.y), Math.Max(z, v.z));
        public Vector3 clamp(Vector3 min, Vector3 max) => set(MathUtils.clamp(x, min.x, max.x), MathUtils.clamp(y, min.y, max.y), MathUtils.clamp(z, min.z, max.z));
        public Vector3 clampScalar(double min, double max) => set(MathUtils.clamp(x, min, max), MathUtils.clamp(y, min, max), MathUtils.clamp(z, min, max));
        public Vector3 floor() => set(Math.Floor(x), Math.Floor(y), Math.Floor(z));
        public Vector3 ceil() => set(Math.Ceiling(x), Math.Ceiling(y), Math.Ceiling(z));
        public Vector3 round() => set(Math.Floor(x + 0.5), Math.Floor(y + 0.5), Math.Floor(z + 0.5));
        public Vector3 roundToZero() => set(Math.Truncate(x), Math.Truncate(y), Math.Truncate(z));
        public Vector3 random() => set(Random.Shared.NextDouble(), Random.Shared.NextDouble(), Random.Shared.NextDouble());
        public double manhattanLength() => Math.Abs(x) + Math.Abs(y) + Math.Abs(z);
        public double getComponent(int index) => index switch { 0 => x, 1 => y, 2 => z, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
        public double manhattanDistanceTo(Vector3 v) => Math.Abs(x - v.x) + Math.Abs(y - v.y) + Math.Abs(z - v.z);
        public Vector3 clampLength(double min, double max)
        {
            double length = this.length();
            return divideScalar(length == 0 ? 1 : length).multiplyScalar(MathUtils.clamp(length, min, max));
        }
        public Vector3 multiplyVectors(Vector3 a, Vector3 b) => set(a.value * b.value);
        public Vector3 projectOnVector(Vector3 v)
        {
            double denominator = v.lengthSq();
            double scalar = denominator == 0 ? 0 : v.dot(this) / denominator;
            return copy(v).multiplyScalar(scalar);
        }
        public Vector3 projectOnPlane(Vector3 planeNormal) => sub(clone().projectOnVector(planeNormal));
        public Vector3 applyMatrix3(Matrix3 m) => set(m.Column(0) * current.X + m.Column(1) * current.Y + m.Column(2) * current.Z);
        public Vector3 applyNormalMatrix(Matrix3 m) => applyMatrix3(m).normalize();
        public Vector3 setFromColor(Color c) => set(c.r, c.g, c.b);
        public Vector3 setFromEuler(Euler e) => set(e.x, e.y, e.z);
        public Vector3 setFromMatrix3Column(Matrix3 m, int index) => set(m.Column(index));
        /// <summary>A uniformly distributed unit vector.</summary>
        public Vector3 randomDirection()
        {
            double theta = Random.Shared.NextDouble() * Math.PI * 2, u = Random.Shared.NextDouble() * 2 - 1, c = Math.Sqrt(1 - u * u);
            return set(c * Math.Cos(theta), u, c * Math.Sin(theta));
        }
    }

    public sealed partial class Vector4
    {
        public bool isVector4 => true;
        public Vector4 normalize() { double length = this.length(); return divideScalar(length == 0 ? 1 : length); }
        public Vector4 applyMatrix4(Matrix4 m) => set(N.Vector4.Transform(current, m.value));
        public Vector4 setFromMatrixPosition(Matrix4 m) { var e = m.elements; return set(e[12], e[13], e[14], e[15]); }
        public Vector4 fromBufferAttribute(BufferAttribute attribute, int index)
            => set(attribute.getX(index), attribute.getY(index), attribute.getZ(index), attribute.getW(index));
        public Vector4 setScalar(double scalar) => set(scalar, scalar, scalar, scalar);
        public Vector4 setX(double x) { this.x = x; return this; }
        public Vector4 setY(double y) { this.y = y; return this; }
        public Vector4 setZ(double z) { this.z = z; return this; }
        public Vector4 setW(double w) { this.w = w; return this; }
        public Vector4 add(Vector4 v) => set(x + v.x, y + v.y, z + v.z, w + v.w);
        public Vector4 addVectors(Vector4 a, Vector4 b) => set(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);
        public Vector4 addScaledVector(Vector4 v, double s) => set(x + v.x * s, y + v.y * s, z + v.z * s, w + v.w * s);
        public Vector4 sub(Vector4 v) => set(x - v.x, y - v.y, z - v.z, w - v.w);
        public Vector4 subVectors(Vector4 a, Vector4 b) => set(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w);
        public Vector4 multiply(Vector4 v) => set(x * v.x, y * v.y, z * v.z, w * v.w);
        public Vector4 multiplyScalar(double s) => set(x * s, y * s, z * s, w * s);
        public Vector4 divideScalar(double s) => multiplyScalar(1 / s);
        public Vector4 negate() => set(-x, -y, -z, -w);
        public double dot(Vector4 v) => x * v.x + y * v.y + z * v.z + w * v.w;
        public double lengthSq() => x * x + y * y + z * z + w * w;
        public double length() => Math.Sqrt(lengthSq());
        public Vector4 setLength(double length) => normalize().multiplyScalar(length);
        public Vector4 lerp(Vector4 v, double alpha) => set(x + (v.x - x) * alpha, y + (v.y - y) * alpha, z + (v.z - z) * alpha, w + (v.w - w) * alpha);
        public Vector4 lerpVectors(Vector4 a, Vector4 b, double alpha) => set(a.x + (b.x - a.x) * alpha, a.y + (b.y - a.y) * alpha, a.z + (b.z - a.z) * alpha, a.w + (b.w - a.w) * alpha);
        public bool equals(Vector4 v) => v.x == x && v.y == y && v.z == z && v.w == w;
        [OverloadResolutionPriority(1)]
        public Vector4 fromArray(IReadOnlyList<double> array, int offset = 0) => set(array[offset + 0], array[offset + 1], array[offset + 2], array[offset + 3]);
        public double[] toArray() => [x, y, z, w];
        public Vector4 fromArray(float[] array, int offset = 0) => set(array[offset + 0], array[offset + 1], array[offset + 2], array[offset + 3]);
        /// <summary>Writes the components at offset and returns the array.</summary>
        public float[] toArray(float[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1], array[offset + 2], array[offset + 3]) = (ToFloat(x), ToFloat(y), ToFloat(z), ToFloat(w));
            return array;
        }
        public double[] toArray(double[] array, int offset = 0)
        {
            (array[offset + 0], array[offset + 1], array[offset + 2], array[offset + 3]) = (x, y, z, w);
            return array;
        }
        public Vector4 addScalar(double s) => set(x + s, y + s, z + s, w + s);
        public Vector4 subScalar(double s) => set(x - s, y - s, z - s, w - s);
        public Vector4 divide(Vector4 v) => set(x / v.x, y / v.y, z / v.z, w / v.w);
        public Vector4 min(Vector4 v) => set(Math.Min(x, v.x), Math.Min(y, v.y), Math.Min(z, v.z), Math.Min(w, v.w));
        public Vector4 max(Vector4 v) => set(Math.Max(x, v.x), Math.Max(y, v.y), Math.Max(z, v.z), Math.Max(w, v.w));
        public Vector4 clamp(Vector4 min, Vector4 max) => set(MathUtils.clamp(x, min.x, max.x), MathUtils.clamp(y, min.y, max.y), MathUtils.clamp(z, min.z, max.z), MathUtils.clamp(w, min.w, max.w));
        public Vector4 clampScalar(double min, double max) => set(MathUtils.clamp(x, min, max), MathUtils.clamp(y, min, max), MathUtils.clamp(z, min, max), MathUtils.clamp(w, min, max));
        public Vector4 floor() => set(Math.Floor(x), Math.Floor(y), Math.Floor(z), Math.Floor(w));
        public Vector4 ceil() => set(Math.Ceiling(x), Math.Ceiling(y), Math.Ceiling(z), Math.Ceiling(w));
        public Vector4 round() => set(Math.Floor(x + 0.5), Math.Floor(y + 0.5), Math.Floor(z + 0.5), Math.Floor(w + 0.5));
        public Vector4 roundToZero() => set(Math.Truncate(x), Math.Truncate(y), Math.Truncate(z), Math.Truncate(w));
        public Vector4 random() => set(Random.Shared.NextDouble(), Random.Shared.NextDouble(), Random.Shared.NextDouble(), Random.Shared.NextDouble());
        public double manhattanLength() => Math.Abs(x) + Math.Abs(y) + Math.Abs(z) + Math.Abs(w);
        public double getComponent(int index) => index switch { 0 => x, 1 => y, 2 => z, 3 => w, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    }

    public sealed partial class Quaternion
    {
        public double lengthSq() => current.LengthSquared();
        public double length() => Math.Sqrt(lengthSq());
        public bool equals(Quaternion q) => q.x == x && q.y == y && q.z == z && q.w == w;
        [OverloadResolutionPriority(1)]
        public Quaternion fromArray(IReadOnlyList<double> array, int offset = 0) => set(array[offset], array[offset + 1], array[offset + 2], array[offset + 3]);
        public Quaternion fromArray(float[] array, int offset = 0) => set(array[offset], array[offset + 1], array[offset + 2], array[offset + 3]);
        public double[] toArray() => [x, y, z, w];
        public float[] toArray(float[] array, int offset = 0)
        {
            (array[offset], array[offset + 1], array[offset + 2], array[offset + 3]) = (current.X, current.Y, current.Z, current.W);
            return array;
        }
        public Quaternion fromBufferAttribute(BufferAttribute attribute, int index)
            => set(attribute.getX(index), attribute.getY(index), attribute.getZ(index), attribute.getW(index));
        public Quaternion rotateTowards(Quaternion q, double step)
        {
            double angle = angleTo(q);
            return angle == 0 ? this : slerp(q, Math.Min(1, step / angle));
        }
        public Quaternion random()
        {
            double theta1 = 2 * Math.PI * Random.Shared.NextDouble(), theta2 = 2 * Math.PI * Random.Shared.NextDouble(), x0 = Random.Shared.NextDouble();
            double r1 = Math.Sqrt(1 - x0), r2 = Math.Sqrt(x0);
            return set(r1 * Math.Sin(theta1), r1 * Math.Cos(theta1), r2 * Math.Sin(theta2), r2 * Math.Cos(theta2));
        }
    }

    public sealed partial class Euler
    {
        public bool equals(Euler e) => e.x == x && e.y == y && e.z == z && e.order == order;
    }

    public sealed partial class Matrix4
    {
        public Matrix4 fromArray(float[] array, int offset = 0)
        {
            var e = elements;
            for (int i = 0; i < 16; i++) e[i] = array[offset + i];
            return this;
        }
        public float[] toArray(float[] array, int offset = 0)
        {
            for (int i = 0; i < 16; i++) array[offset + i] = storage[i];
            return array;
        }
        /// <summary>The upper 3x3 part of m; the rest becomes the identity.</summary>
        public Matrix4 setFromMatrix3(Matrix3 m)
        {
            var e = m.elements;
            return set(e[0], e[3], e[6], 0, e[1], e[4], e[7], 0, e[2], e[5], e[8], 0, 0, 0, 0, 1);
        }
    }

    public sealed partial class Matrix3
    {
        public Matrix3 setFromMatrix4(Matrix4 m)
        {
            var e = m.elements;
            return set(e[0], e[4], e[8], e[1], e[5], e[9], e[2], e[6], e[10]);
        }
        public Matrix3 multiply(Matrix3 m) => multiplyMatrices(this, m);
        public Matrix3 premultiply(Matrix3 m) => multiplyMatrices(m, this);
        public Matrix3 multiplyMatrices(Matrix3 a, Matrix3 b)
        {
            double At(int row, int column)
            {
                double sum = 0;
                for (int i = 0; i < 3; i++) sum += (double)a.storage[i * 3 + row] * b.storage[column * 3 + i];
                return sum;
            }
            return set(At(0, 0), At(0, 1), At(0, 2), At(1, 0), At(1, 1), At(1, 2), At(2, 0), At(2, 1), At(2, 2));
        }
        public Matrix3 multiplyScalar(double s)
        {
            for (int i = 0; i < 9; i++) storage[i] = ToFloat(storage[i] * s);
            return this;
        }
        public double determinant()
        {
            double a = storage[0], b = storage[1], c = storage[2], d = storage[3], e = storage[4], f = storage[5], g = storage[6], h = storage[7], i = storage[8];
            return a * e * i - a * f * h - b * d * i + b * f * g + c * d * h - c * e * g;
        }
        /// <summary>The inverse; all zeros when the determinant is 0, as in Three.js.</summary>
        public Matrix3 invert()
        {
            double n11 = storage[0], n21 = storage[1], n31 = storage[2], n12 = storage[3], n22 = storage[4], n32 = storage[5],
                n13 = storage[6], n23 = storage[7], n33 = storage[8];
            double t11 = n33 * n22 - n32 * n23, t12 = n32 * n13 - n33 * n12, t13 = n23 * n12 - n22 * n13;
            double determinant = n11 * t11 + n21 * t12 + n31 * t13;
            if (determinant == 0) return set(0, 0, 0, 0, 0, 0, 0, 0, 0);
            double k = 1 / determinant;
            return set(t11 * k, t12 * k, t13 * k,
                (n31 * n23 - n33 * n21) * k, (n33 * n11 - n31 * n13) * k, (n21 * n13 - n23 * n11) * k,
                (n32 * n21 - n31 * n22) * k, (n31 * n12 - n32 * n11) * k, (n22 * n11 - n21 * n12) * k);
        }
        public Matrix3 transpose() => set(storage[0], storage[1], storage[2], storage[3], storage[4], storage[5], storage[6], storage[7], storage[8]);
        public Matrix3 getNormalMatrix(Matrix4 matrix) => setFromMatrix4(matrix).invert().transpose();
        public Matrix3 extractBasis(Vector3 xAxis, Vector3 yAxis, Vector3 zAxis)
        {
            xAxis.set(Column(0)); yAxis.set(Column(1)); zAxis.set(Column(2));
            return this;
        }
        public Matrix3 setUvTransform(double tx, double ty, double sx, double sy, double rotation, double cx, double cy)
        {
            double c = Math.Cos(rotation), s = Math.Sin(rotation);
            return set(sx * c, sx * s, -sx * (c * cx + s * cy) + cx + tx, -sy * s, sy * c, -sy * (-s * cx + c * cy) + cy + ty, 0, 0, 1);
        }
        public Matrix3 scale(double sx, double sy) => premultiply(new Matrix3().makeScale(sx, sy));
        public Matrix3 rotate(double theta) => premultiply(new Matrix3().makeRotation(-theta));
        public Matrix3 translate(double tx, double ty) => premultiply(new Matrix3().makeTranslation(tx, ty));
        public Matrix3 makeTranslation(Vector2 v) => makeTranslation(v.x, v.y);
        public Matrix3 makeTranslation(double x, double y) => set(1, 0, x, 0, 1, y, 0, 0, 1);
        public Matrix3 makeRotation(double theta)
        {
            double c = Math.Cos(theta), s = Math.Sin(theta);
            return set(c, -s, 0, s, c, 0, 0, 0, 1);
        }
        public Matrix3 makeScale(double x, double y) => set(x, 0, 0, 0, y, 0, 0, 0, 1);
        public bool equals(Matrix3 matrix) => storage.AsSpan().SequenceEqual(matrix.storage);
        [OverloadResolutionPriority(1)]
        public Matrix3 fromArray(IReadOnlyList<double> array, int offset = 0)
        {
            for (int i = 0; i < 9; i++) storage[i] = ToFloat(array[offset + i]);
            return this;
        }
        public Matrix3 fromArray(float[] array, int offset = 0) { array.AsSpan(offset, 9).CopyTo(storage); return this; }
        public double[] toArray() => Array.ConvertAll(storage, v => (double)v);
        public float[] toArray(float[] array, int offset = 0) { storage.CopyTo(array, offset); return array; }
    }

    /// <summary>The result of Color.getHSL: hue, saturation and lightness in 0..1.</summary>
    public sealed class HSL { public double h, s, l; }
    /// <summary>The result of Color.getRGB.</summary>
    public sealed class RGB { public double r, g, b; }

    public sealed partial class Color
    {
        public bool isColor => true;
        /// <summary>A CSS color: "#f80", "#ff8800", "rgb(255, 136, 0)", "hsl(32, 100%, 50%)" or a color name.</summary>
        public Color(string style) => setStyle(style);
        public static implicit operator Color(string style) => new(style);
        public Color set(string style) => setStyle(style);
        public Color setScalar(double scalar) => setRGB(scalar, scalar, scalar);
        public Color setHex(int hex) => set(hex);
        public Color setHex(int hex, string colorSpace)
            => setRGB((hex >> 16 & 255) / 255.0, (hex >> 8 & 255) / 255.0, (hex & 255) / 255.0, colorSpace);
        public Color setHSL(double h, double s, double l, string colorSpace) { setHSL(h, s, l); return setRGB(r, g, b, colorSpace); }

        /// <summary>CSS colors are sRGB. Three.js warns about a style it cannot read and keeps the old color; here it is an error.</summary>
        public Color setStyle(string style, string colorSpace = SRGBColorSpace)
        {
            ArgumentNullException.ThrowIfNull(style);
            static double Number(System.Text.RegularExpressions.Group group) => double.Parse(group.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (Regex.Match(style, @"^#([A-Fa-f\d]+)$") is { Success: true } hex && hex.Groups[1].Length is 3 or 6)
            {
                int value = int.Parse(hex.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return hex.Groups[1].Length == 6 ? setHex(value, colorSpace)
                    : setRGB((value >> 8) / 15.0, (value >> 4 & 15) / 15.0, (value & 15) / 15.0, colorSpace);
            }
            if (Regex.Match(style, @"^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*\d*\.?\d+\s*)?\)") is { Success: true } rgb)
                return setRGB(Math.Min(255, Number(rgb.Groups[1])) / 255, Math.Min(255, Number(rgb.Groups[2])) / 255, Math.Min(255, Number(rgb.Groups[3])) / 255, colorSpace);
            if (Regex.Match(style, @"^rgba?\(\s*(\d+)%\s*,\s*(\d+)%\s*,\s*(\d+)%\s*(?:,\s*\d*\.?\d+\s*)?\)") is { Success: true } percent)
                return setRGB(Math.Min(100, Number(percent.Groups[1])) / 100, Math.Min(100, Number(percent.Groups[2])) / 100, Math.Min(100, Number(percent.Groups[3])) / 100, colorSpace);
            if (Regex.Match(style, @"^hsla?\(\s*(\d*\.?\d+)\s*,\s*(\d*\.?\d+)%\s*,\s*(\d*\.?\d+)%\s*(?:,\s*\d*\.?\d+\s*)?\)") is { Success: true } hsl)
                return setHSL(Number(hsl.Groups[1]) / 360, Number(hsl.Groups[2]) / 100, Number(hsl.Groups[3]) / 100, colorSpace);
            return setColorName(style, colorSpace);
        }

        public Color setColorName(string style, string colorSpace = SRGBColorSpace)
            => ColorNames.TryGetValue(style.ToLowerInvariant(), out int hex) ? setHex(hex, colorSpace)
                : throw new RenderContractException("THREE_COLOR_STYLE", $"Color style '{style}' is not a CSS color that Three.js reads.")
                { Hint = "Use #rrggbb, #rgb, rgb(r, g, b), hsl(h, s%, l%) or a CSS color name." };

        private static double ToSrgb(double c) => c < 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 0.41666) - 0.055;
        private (double R, double G, double B) In(string colorSpace) => colorSpace switch
        {
            LinearSRGBColorSpace => (r, g, b),
            SRGBColorSpace => (ToSrgb(r), ToSrgb(g), ToSrgb(b)),
            _ => throw ThreeContract.Unsupported($"Color color space '{colorSpace}'", "Use THREE.LinearSRGBColorSpace or THREE.SRGBColorSpace.")
        };

        public int getHex(string colorSpace = SRGBColorSpace)
        {
            var (r, g, b) = In(colorSpace);
            static int Byte(double c) => (int)Math.Floor(MathUtils.clamp(c * 255, 0, 255) + 0.5);
            return Byte(r) << 16 | Byte(g) << 8 | Byte(b);
        }
        public string getHexString(string colorSpace = SRGBColorSpace) => getHex(colorSpace).ToString("x6", CultureInfo.InvariantCulture);
        public string getStyle(string colorSpace = SRGBColorSpace)
        {
            var (r, g, b) = In(colorSpace);
            static double Byte(double c) => Math.Floor(c * 255 + 0.5);
            return colorSpace == SRGBColorSpace ? string.Create(CultureInfo.InvariantCulture, $"rgb({Byte(r)},{Byte(g)},{Byte(b)})")
                : string.Create(CultureInfo.InvariantCulture, $"color({colorSpace} {r:F3} {g:F3} {b:F3})");
        }
        public RGB getRGB(RGB target, string colorSpace = LinearSRGBColorSpace) { (target.r, target.g, target.b) = In(colorSpace); return target; }
        public Color getRGB(Color target, string colorSpace = LinearSRGBColorSpace) { var (r, g, b) = In(colorSpace); return target.setRGB(r, g, b); }

        public HSL getHSL(HSL target, string colorSpace = LinearSRGBColorSpace)
        {
            var (r, g, b) = In(colorSpace);
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), hue = 0, saturation = 0, lightness = (min + max) / 2;
            if (min != max)
            {
                double delta = max - min;
                saturation = lightness <= 0.5 ? delta / (max + min) : delta / (2 - max - min);
                hue = (max == r ? (g - b) / delta + (g < b ? 6 : 0) : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4) / 6;
            }
            (target.h, target.s, target.l) = (hue, saturation, lightness);
            return target;
        }
        public Color offsetHSL(double h, double s, double l)
        {
            var hsl = getHSL(new HSL());
            return setHSL(hsl.h + h, hsl.s + s, hsl.l + l);
        }
        public Color lerpHSL(Color color, double alpha)
        {
            HSL a = getHSL(new HSL()), b = color.getHSL(new HSL());
            return setHSL(MathUtils.lerp(a.h, b.h, alpha), MathUtils.lerp(a.s, b.s, alpha), MathUtils.lerp(a.l, b.l, alpha));
        }

        public Color add(Color color) => setRGB(r + color.r, g + color.g, b + color.b);
        public Color addColors(Color a, Color b) => setRGB(a.r + b.r, a.g + b.g, a.b + b.b);
        public Color addScalar(double s) => setRGB(r + s, g + s, b + s);
        public Color sub(Color color) => setRGB(Math.Max(0, r - color.r), Math.Max(0, g - color.g), Math.Max(0, b - color.b));
        public Color multiply(Color color) => setRGB(r * color.r, g * color.g, b * color.b);
        public Color multiplyScalar(double s) => setRGB(r * s, g * s, b * s);
        public Color lerpColors(Color a, Color b, double alpha)
            => setRGB(a.r + (b.r - a.r) * alpha, a.g + (b.g - a.g) * alpha, a.b + (b.b - a.b) * alpha);
        public Color setFromVector3(Vector3 v) => setRGB(v.x, v.y, v.z);
        public Color applyMatrix3(Matrix3 m)
        {
            var e = m.elements;
            return setRGB(e[0] * r + e[3] * g + e[6] * b, e[1] * r + e[4] * g + e[7] * b, e[2] * r + e[5] * g + e[8] * b);
        }
        public bool equals(Color color) => color.r == r && color.g == g && color.b == b;
        public Color copySRGBToLinear(Color color) => setRGB(FromSrgb(color.r), FromSrgb(color.g), FromSrgb(color.b));
        public Color copyLinearToSRGB(Color color) => setRGB(ToSrgb(color.r), ToSrgb(color.g), ToSrgb(color.b));
        public Color convertSRGBToLinear() => copySRGBToLinear(this);
        public Color convertLinearToSRGB() => copyLinearToSRGB(this);
        [OverloadResolutionPriority(1)]
        public Color fromArray(IReadOnlyList<double> array, int offset = 0) => setRGB(array[offset], array[offset + 1], array[offset + 2]);
        public Color fromArray(float[] array, int offset = 0) => setRGB(array[offset], array[offset + 1], array[offset + 2]);
        public double[] toArray() => [r, g, b];
        public float[] toArray(float[] array, int offset = 0)
        {
            (array[offset], array[offset + 1], array[offset + 2]) = (current.X, current.Y, current.Z);
            return array;
        }
        public Color fromBufferAttribute(BufferAttribute attribute, int index)
            => setRGB(attribute.getX(index), attribute.getY(index), attribute.getZ(index));

        private static readonly Dictionary<string, int> ColorNames = new(StringComparer.Ordinal)
        {
            ["aliceblue"] = 0xF0F8FF, ["antiquewhite"] = 0xFAEBD7, ["aqua"] = 0x00FFFF, ["aquamarine"] = 0x7FFFD4, ["azure"] = 0xF0FFFF,
            ["beige"] = 0xF5F5DC, ["bisque"] = 0xFFE4C4, ["black"] = 0x000000, ["blanchedalmond"] = 0xFFEBCD, ["blue"] = 0x0000FF,
            ["blueviolet"] = 0x8A2BE2, ["brown"] = 0xA52A2A, ["burlywood"] = 0xDEB887, ["cadetblue"] = 0x5F9EA0, ["chartreuse"] = 0x7FFF00,
            ["chocolate"] = 0xD2691E, ["coral"] = 0xFF7F50, ["cornflowerblue"] = 0x6495ED, ["cornsilk"] = 0xFFF8DC, ["crimson"] = 0xDC143C,
            ["cyan"] = 0x00FFFF, ["darkblue"] = 0x00008B, ["darkcyan"] = 0x008B8B, ["darkgoldenrod"] = 0xB8860B, ["darkgray"] = 0xA9A9A9,
            ["darkgreen"] = 0x006400, ["darkgrey"] = 0xA9A9A9, ["darkkhaki"] = 0xBDB76B, ["darkmagenta"] = 0x8B008B, ["darkolivegreen"] = 0x556B2F,
            ["darkorange"] = 0xFF8C00, ["darkorchid"] = 0x9932CC, ["darkred"] = 0x8B0000, ["darksalmon"] = 0xE9967A, ["darkseagreen"] = 0x8FBC8F,
            ["darkslateblue"] = 0x483D8B, ["darkslategray"] = 0x2F4F4F, ["darkslategrey"] = 0x2F4F4F, ["darkturquoise"] = 0x00CED1, ["darkviolet"] = 0x9400D3,
            ["deeppink"] = 0xFF1493, ["deepskyblue"] = 0x00BFFF, ["dimgray"] = 0x696969, ["dimgrey"] = 0x696969, ["dodgerblue"] = 0x1E90FF,
            ["firebrick"] = 0xB22222, ["floralwhite"] = 0xFFFAF0, ["forestgreen"] = 0x228B22, ["fuchsia"] = 0xFF00FF, ["gainsboro"] = 0xDCDCDC,
            ["ghostwhite"] = 0xF8F8FF, ["gold"] = 0xFFD700, ["goldenrod"] = 0xDAA520, ["gray"] = 0x808080, ["green"] = 0x008000,
            ["greenyellow"] = 0xADFF2F, ["grey"] = 0x808080, ["honeydew"] = 0xF0FFF0, ["hotpink"] = 0xFF69B4, ["indianred"] = 0xCD5C5C,
            ["indigo"] = 0x4B0082, ["ivory"] = 0xFFFFF0, ["khaki"] = 0xF0E68C, ["lavender"] = 0xE6E6FA, ["lavenderblush"] = 0xFFF0F5,
            ["lawngreen"] = 0x7CFC00, ["lemonchiffon"] = 0xFFFACD, ["lightblue"] = 0xADD8E6, ["lightcoral"] = 0xF08080, ["lightcyan"] = 0xE0FFFF,
            ["lightgoldenrodyellow"] = 0xFAFAD2, ["lightgray"] = 0xD3D3D3, ["lightgreen"] = 0x90EE90, ["lightgrey"] = 0xD3D3D3, ["lightpink"] = 0xFFB6C1,
            ["lightsalmon"] = 0xFFA07A, ["lightseagreen"] = 0x20B2AA, ["lightskyblue"] = 0x87CEFA, ["lightslategray"] = 0x778899, ["lightslategrey"] = 0x778899,
            ["lightsteelblue"] = 0xB0C4DE, ["lightyellow"] = 0xFFFFE0, ["lime"] = 0x00FF00, ["limegreen"] = 0x32CD32, ["linen"] = 0xFAF0E6,
            ["magenta"] = 0xFF00FF, ["maroon"] = 0x800000, ["mediumaquamarine"] = 0x66CDAA, ["mediumblue"] = 0x0000CD, ["mediumorchid"] = 0xBA55D3,
            ["mediumpurple"] = 0x9370DB, ["mediumseagreen"] = 0x3CB371, ["mediumslateblue"] = 0x7B68EE, ["mediumspringgreen"] = 0x00FA9A, ["mediumturquoise"] = 0x48D1CC,
            ["mediumvioletred"] = 0xC71585, ["midnightblue"] = 0x191970, ["mintcream"] = 0xF5FFFA, ["mistyrose"] = 0xFFE4E1, ["moccasin"] = 0xFFE4B5,
            ["navajowhite"] = 0xFFDEAD, ["navy"] = 0x000080, ["oldlace"] = 0xFDF5E6, ["olive"] = 0x808000, ["olivedrab"] = 0x6B8E23,
            ["orange"] = 0xFFA500, ["orangered"] = 0xFF4500, ["orchid"] = 0xDA70D6, ["palegoldenrod"] = 0xEEE8AA, ["palegreen"] = 0x98FB98,
            ["paleturquoise"] = 0xAFEEEE, ["palevioletred"] = 0xDB7093, ["papayawhip"] = 0xFFEFD5, ["peachpuff"] = 0xFFDAB9, ["peru"] = 0xCD853F,
            ["pink"] = 0xFFC0CB, ["plum"] = 0xDDA0DD, ["powderblue"] = 0xB0E0E6, ["purple"] = 0x800080, ["rebeccapurple"] = 0x663399,
            ["red"] = 0xFF0000, ["rosybrown"] = 0xBC8F8F, ["royalblue"] = 0x4169E1, ["saddlebrown"] = 0x8B4513, ["salmon"] = 0xFA8072,
            ["sandybrown"] = 0xF4A460, ["seagreen"] = 0x2E8B57, ["seashell"] = 0xFFF5EE, ["sienna"] = 0xA0522D, ["silver"] = 0xC0C0C0,
            ["skyblue"] = 0x87CEEB, ["slateblue"] = 0x6A5ACD, ["slategray"] = 0x708090, ["slategrey"] = 0x708090, ["snow"] = 0xFFFAFA,
            ["springgreen"] = 0x00FF7F, ["steelblue"] = 0x4682B4, ["tan"] = 0xD2B48C, ["teal"] = 0x008080, ["thistle"] = 0xD8BFD8,
            ["tomato"] = 0xFF6347, ["turquoise"] = 0x40E0D0, ["violet"] = 0xEE82EE, ["wheat"] = 0xF5DEB3, ["white"] = 0xFFFFFF,
            ["whitesmoke"] = 0xF5F5F5, ["yellow"] = 0xFFFF00, ["yellowgreen"] = 0x9ACD32,
        };
    }

    public sealed partial class Box3
    {
        public bool isBox3 => true;
        public Box3 set(Vector3 min, Vector3 max) { this.min.copy(min); this.max.copy(max); return this; }
        public Box3 setFromPoints(IReadOnlyList<Vector3> points)
        {
            makeEmpty();
            for (int i = 0; i < points.Count; i++) expandByPoint(points[i]);
            return this;
        }
        public Box3 setFromArray(float[] array)
        {
            makeEmpty();
            var point = new Vector3();
            for (int i = 0; i + 2 < array.Length; i += 3) expandByPoint(point.fromArray(array, i));
            return this;
        }
        public Box3 setFromBufferAttribute(BufferAttribute attribute)
        {
            makeEmpty();
            var point = new Vector3();
            for (int i = 0; i < attribute.count; i++) expandByPoint(point.fromBufferAttribute(attribute, i));
            return this;
        }
        public Box3 setFromCenterAndSize(Vector3 center, Vector3 size)
        {
            var half = size.clone().multiplyScalar(0.5);
            min.copy(center).sub(half);
            max.copy(center).add(half);
            return this;
        }
        public bool containsBox(Box3 box) => min.x <= box.min.x && box.max.x <= max.x && min.y <= box.min.y && box.max.y <= max.y &&
            min.z <= box.min.z && box.max.z <= max.z;
        public Vector3 getParameter(Vector3 point, Vector3 target)
            => target.set((point.x - min.x) / (max.x - min.x), (point.y - min.y) / (max.y - min.y), (point.z - min.z) / (max.z - min.z));
        public bool intersectsSphere(Sphere sphere)
            => clampPoint(sphere.center, new Vector3()).distanceToSquared(sphere.center) <= sphere.radius * sphere.radius;
        public bool intersectsPlane(Plane plane)
        {
            Vector3 n = plane.normal;
            double low = n.x * (n.x > 0 ? min.x : max.x) + n.y * (n.y > 0 ? min.y : max.y) + n.z * (n.z > 0 ? min.z : max.z);
            double high = n.x * (n.x > 0 ? max.x : min.x) + n.y * (n.y > 0 ? max.y : min.y) + n.z * (n.z > 0 ? max.z : min.z);
            return low <= -plane.constant && high >= -plane.constant;
        }
        public Vector3 clampPoint(Vector3 point, Vector3 target) => target.copy(point).clamp(min, max);
        public double distanceToPoint(Vector3 point) => clampPoint(point, new Vector3()).distanceTo(point);
        public Sphere getBoundingSphere(Sphere target)
        {
            if (isEmpty()) return target.makeEmpty();
            getCenter(target.center);
            target.radius = getSize(new Vector3()).length() * 0.5;
            return target;
        }
        public Box3 intersect(Box3 box)
        {
            min.max(box.min);
            max.min(box.max);
            return isEmpty() ? makeEmpty() : this;
        }
        public Box3 union(Box3 box) { min.min(box.min); max.max(box.max); return this; }
        public Box3 translate(Vector3 offset) { min.add(offset); max.add(offset); return this; }
        public bool equals(Box3 box) => box.min.equals(min) && box.max.equals(max);
    }

    /// <summary>A bounding sphere. A negative radius is empty.</summary>
    public sealed record Sphere(Vector3 center, double radius)
    {
        public Vector3 center { get; set; } = center;
        public double radius { get; set; } = radius;
        public bool isSphere => true;
        public Sphere() : this(new Vector3(), -1) { }
        public Sphere(Vector3 center) : this(center, -1) { }

        public Sphere set(Vector3 center, double radius) { this.center.copy(center); this.radius = radius; return this; }
        public Sphere copy(Sphere sphere) => set(sphere.center, sphere.radius);
        public Sphere clone() => new Sphere().copy(this);
        public Sphere setFromPoints(IReadOnlyList<Vector3> points, Vector3? optionalCenter = null)
        {
            if (optionalCenter is null) new Box3().setFromPoints(points).getCenter(center); else center.copy(optionalCenter);
            double squared = 0;
            for (int i = 0; i < points.Count; i++) squared = Math.Max(squared, center.distanceToSquared(points[i]));
            radius = Math.Sqrt(squared);
            return this;
        }
        public bool isEmpty() => radius < 0;
        public Sphere makeEmpty() { center.set(0, 0, 0); radius = -1; return this; }
        public bool containsPoint(Vector3 point) => point.distanceToSquared(center) <= radius * radius;
        public double distanceToPoint(Vector3 point) => point.distanceTo(center) - radius;
        public bool intersectsSphere(Sphere sphere) => sphere.center.distanceToSquared(center) <= (radius + sphere.radius) * (radius + sphere.radius);
        public bool intersectsBox(Box3 box) => box.intersectsSphere(this);
        public bool intersectsPlane(Plane plane) => Math.Abs(plane.distanceToPoint(center)) <= radius;
        public Vector3 clampPoint(Vector3 point, Vector3 target)
        {
            bool outside = center.distanceToSquared(point) > radius * radius;
            target.copy(point);
            return outside ? target.sub(center).normalize().multiplyScalar(radius).add(center) : target;
        }
        public Box3 getBoundingBox(Box3 target) => isEmpty() ? target.makeEmpty() : target.set(center, center).expandByScalar(radius);
        public Sphere applyMatrix4(Matrix4 matrix) { center.applyMatrix4(matrix); radius *= matrix.getMaxScaleOnAxis(); return this; }
        public Sphere translate(Vector3 offset) { center.add(offset); return this; }
        public Sphere expandByPoint(Vector3 point)
        {
            if (isEmpty()) return set(point, 0);
            var direction = new Vector3().subVectors(point, center);
            double squared = direction.lengthSq();
            if (squared > radius * radius)
            {
                double length = Math.Sqrt(squared), delta = (length - radius) * 0.5;
                center.addScaledVector(direction, delta / length);
                radius += delta;
            }
            return this;
        }
        public Sphere union(Sphere sphere)
        {
            if (sphere.isEmpty()) return this;
            if (isEmpty()) return copy(sphere);
            if (center.equals(sphere.center)) { radius = Math.Max(radius, sphere.radius); return this; }
            var reach = new Vector3().subVectors(sphere.center, center).setLength(sphere.radius);
            return expandByPoint(sphere.center.clone().add(reach)).expandByPoint(sphere.center.clone().sub(reach));
        }
        public bool equals(Sphere sphere) => sphere.center.equals(center) && sphere.radius == radius;
    }

    /// <summary>The points where dot(normal, point) + constant is 0.</summary>
    public sealed class Plane(Vector3? normal = null, double constant = 0)
    {
        public Vector3 normal { get; set; } = normal ?? new(1, 0, 0);
        public double constant { get; set; } = constant;
        public bool isPlane => true;

        public Plane set(Vector3 normal, double constant) { this.normal.copy(normal); this.constant = constant; return this; }
        public Plane setComponents(double x, double y, double z, double w) { normal.set(x, y, z); constant = w; return this; }
        public Plane setFromNormalAndCoplanarPoint(Vector3 normal, Vector3 point) { this.normal.copy(normal); constant = -point.dot(this.normal); return this; }
        public Plane setFromCoplanarPoints(Vector3 a, Vector3 b, Vector3 c)
            => setFromNormalAndCoplanarPoint(new Vector3().subVectors(c, b).cross(new Vector3().subVectors(a, b)).normalize(), a);
        public Plane copy(Plane plane) => set(plane.normal, plane.constant);
        public Plane clone() => new Plane().copy(this);
        public Plane normalize() { double inverse = 1 / normal.length(); normal.multiplyScalar(inverse); constant *= inverse; return this; }
        public Plane negate() { constant *= -1; normal.negate(); return this; }
        public double distanceToPoint(Vector3 point) => normal.dot(point) + constant;
        public double distanceToSphere(Sphere sphere) => distanceToPoint(sphere.center) - sphere.radius;
        public Vector3 projectPoint(Vector3 point, Vector3 target) => target.copy(point).addScaledVector(normal, -distanceToPoint(point));
        public Vector3 coplanarPoint(Vector3 target) => target.copy(normal).multiplyScalar(-constant);
        public bool intersectsBox(Box3 box) => box.intersectsPlane(this);
        public bool intersectsSphere(Sphere sphere) => sphere.intersectsPlane(this);
        public Plane translate(Vector3 offset) { constant -= offset.dot(normal); return this; }
        public bool equals(Plane plane) => plane.normal.equals(normal) && plane.constant == constant;
    }

    public sealed partial class Ray
    {
        /// <summary>Where the ray meets the plane, or null when it is parallel or points away.</summary>
        public Vector3? intersectPlane(Plane plane, Vector3 target)
        {
            double denominator = plane.normal.dot(direction), t;
            if (denominator == 0)
            {
                if (plane.distanceToPoint(origin) != 0) return null;
                t = 0;
            }
            else t = -(origin.dot(plane.normal) + plane.constant) / denominator;
            return t >= 0 ? target.copy(origin).addScaledVector(direction, t) : null;
        }
    }
}
