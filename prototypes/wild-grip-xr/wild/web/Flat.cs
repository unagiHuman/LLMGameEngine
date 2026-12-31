// The wasm compiler turns System.Numerics into slow software vectors, so the browser build uses these plain types instead.
// They live in the global namespace, which wins over "using System.Numerics".
using System.Runtime.CompilerServices;
using static System.MathF;
#pragma warning disable CA1050

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Vector2(float x, float y)
{
    const MethodImplOptions In = MethodImplOptions.AggressiveInlining;
    public float X = x, Y = y;
    [MethodImpl(In)] public Vector2(float v) : this(v, v) { }
    public static Vector2 Zero => default;
    public static Vector2 One => new(1, 1);
    public static Vector2 UnitX => new(1, 0);
    public static Vector2 UnitY => new(0, 1);
    [MethodImpl(In)] public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    [MethodImpl(In)] public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
    [MethodImpl(In)] public static Vector2 operator -(Vector2 a) => new(-a.X, -a.Y);
    [MethodImpl(In)] public static Vector2 operator *(Vector2 a, Vector2 b) => new(a.X * b.X, a.Y * b.Y);
    [MethodImpl(In)] public static Vector2 operator *(Vector2 a, float k) => new(a.X * k, a.Y * k);
    [MethodImpl(In)] public static Vector2 operator *(float k, Vector2 a) => new(a.X * k, a.Y * k);
    [MethodImpl(In)] public static Vector2 operator /(Vector2 a, float k) => new(a.X / k, a.Y / k);
    [MethodImpl(In)] public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
    [MethodImpl(In)] public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
    public override readonly bool Equals(object? o) => o is Vector2 v && v == this;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y);
    [MethodImpl(In)] public static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;
    [MethodImpl(In)] public readonly float LengthSquared() => X * X + Y * Y;
    [MethodImpl(In)] public readonly float Length() => Sqrt(X * X + Y * Y);
    [MethodImpl(In)] public static float DistanceSquared(Vector2 a, Vector2 b) => (a - b).LengthSquared();
    [MethodImpl(In)] public static float Distance(Vector2 a, Vector2 b) => (a - b).Length();
    [MethodImpl(In)] public static Vector2 Normalize(Vector2 a) => a / a.Length();
    [MethodImpl(In)] public static Vector2 operator /(Vector2 a, Vector2 b) => new(a.X / b.X, a.Y / b.Y);
    [MethodImpl(In)] public static Vector2 Abs(Vector2 a) => new(MathF.Abs(a.X), MathF.Abs(a.Y));
    [MethodImpl(In)] public static Vector2 Min(Vector2 a, Vector2 b) => new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y));
    [MethodImpl(In)] public static Vector2 Max(Vector2 a, Vector2 b) => new(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y));
    [MethodImpl(In)] public static Vector2 Clamp(Vector2 a, Vector2 lo, Vector2 hi) => Min(Max(a, lo), hi);
    public override readonly string ToString() => $"<{X}, {Y}>";
    [MethodImpl(In)] public static Vector2 Lerp(Vector2 a, Vector2 b, float t) => a * (1 - t) + b * t;
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Vector3(float x, float y, float z)
{
    const MethodImplOptions In = MethodImplOptions.AggressiveInlining;
    public float X = x, Y = y, Z = z;
    [MethodImpl(In)] public Vector3(float v) : this(v, v, v) { }
    [MethodImpl(In)] public Vector3(Vector2 a, float z) : this(a.X, a.Y, z) { }
    public static Vector3 Zero => default;
    public static Vector3 One => new(1, 1, 1);
    public static Vector3 UnitX => new(1, 0, 0);
    public static Vector3 UnitY => new(0, 1, 0);
    public static Vector3 UnitZ => new(0, 0, 1);
    public float this[int k]
    {
        [MethodImpl(In)] readonly get => (uint)k <= 2 ? Unsafe.Add(ref Unsafe.AsRef(in X), k) : throw new ArgumentOutOfRangeException(nameof(k));
        [MethodImpl(In)] set { if ((uint)k > 2) throw new ArgumentOutOfRangeException(nameof(k)); Unsafe.Add(ref Unsafe.AsRef(in X), k) = value; }
    }
    [MethodImpl(In)] public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    [MethodImpl(In)] public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    [MethodImpl(In)] public static Vector3 operator -(Vector3 a) => new(-a.X, -a.Y, -a.Z);
    [MethodImpl(In)] public static Vector3 operator *(Vector3 a, Vector3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
    [MethodImpl(In)] public static Vector3 operator *(Vector3 a, float k) => new(a.X * k, a.Y * k, a.Z * k);
    [MethodImpl(In)] public static Vector3 operator *(float k, Vector3 a) => new(a.X * k, a.Y * k, a.Z * k);
    [MethodImpl(In)] public static Vector3 operator /(Vector3 a, Vector3 b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
    [MethodImpl(In)] public static Vector3 operator /(Vector3 a, float k) => new(a.X / k, a.Y / k, a.Z / k);
    [MethodImpl(In)] public static bool operator ==(Vector3 a, Vector3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
    [MethodImpl(In)] public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
    public override readonly bool Equals(object? o) => o is Vector3 v && v == this;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z);
    [MethodImpl(In)] public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    [MethodImpl(In)] public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    [MethodImpl(In)] public readonly float LengthSquared() => X * X + Y * Y + Z * Z;
    [MethodImpl(In)] public readonly float Length() => Sqrt(X * X + Y * Y + Z * Z);
    [MethodImpl(In)] public static float DistanceSquared(Vector3 a, Vector3 b) => (a - b).LengthSquared();
    [MethodImpl(In)] public static float Distance(Vector3 a, Vector3 b) => (a - b).Length();
    [MethodImpl(In)] public static Vector3 Normalize(Vector3 a) => a / a.Length();
    [MethodImpl(In)] public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a * (1 - t) + b * t;
    [MethodImpl(In)] public static Vector3 Abs(Vector3 a) => new(MathF.Abs(a.X), MathF.Abs(a.Y), MathF.Abs(a.Z));
    [MethodImpl(In)] public static Vector3 Min(Vector3 a, Vector3 b) => new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Min(a.Z, b.Z));
    [MethodImpl(In)] public static Vector3 Max(Vector3 a, Vector3 b) => new(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y), MathF.Max(a.Z, b.Z));
    [MethodImpl(In)] public static Vector3 Clamp(Vector3 a, Vector3 lo, Vector3 hi) => Min(Max(a, lo), hi);
    [MethodImpl(In)] public static Vector3 Transform(Vector3 v, in Matrix4x4 m) => new(v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31 + m.M41, v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32 + m.M42, v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33 + m.M43);
    [MethodImpl(In)] public static Vector3 TransformNormal(Vector3 v, in Matrix4x4 m) => new(v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31, v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32, v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33);
    public override readonly string ToString() => $"<{X}, {Y}, {Z}>";
    [MethodImpl(In)] public static Vector3 Transform(Vector3 v, Quaternion q)
    {
        float x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z, wx = q.W * x2, wy = q.W * y2, wz = q.W * z2,
            xx = q.X * x2, xy = q.X * y2, xz = q.X * z2, yy = q.Y * y2, yz = q.Y * z2, zz = q.Z * z2;
        return new(v.X * (1 - yy - zz) + v.Y * (xy - wz) + v.Z * (xz + wy), v.X * (xy + wz) + v.Y * (1 - xx - zz) + v.Z * (yz - wx),
            v.X * (xz - wy) + v.Y * (yz + wx) + v.Z * (1 - xx - yy));
    }
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Vector4(float x, float y, float z, float w)
{
    const MethodImplOptions In = MethodImplOptions.AggressiveInlining;
    public float X = x, Y = y, Z = z, W = w;
    [MethodImpl(In)] public Vector4(Vector3 a, float w) : this(a.X, a.Y, a.Z, w) { }
    [MethodImpl(In)] public Vector4(float v) : this(v, v, v, v) { }
    public float this[int k]
    {
        [MethodImpl(In)] readonly get => (uint)k <= 3 ? Unsafe.Add(ref Unsafe.AsRef(in X), k) : throw new ArgumentOutOfRangeException(nameof(k));
        [MethodImpl(In)] set { if ((uint)k > 3) throw new ArgumentOutOfRangeException(nameof(k)); Unsafe.Add(ref Unsafe.AsRef(in X), k) = value; }
    }
    [MethodImpl(In)] public static Vector4 operator +(Vector4 a, Vector4 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
    [MethodImpl(In)] public static Vector4 operator -(Vector4 a, Vector4 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
    [MethodImpl(In)] public static Vector4 operator *(Vector4 a, Vector4 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W);
    [MethodImpl(In)] public static Vector4 operator *(Vector4 a, float k) => new(a.X * k, a.Y * k, a.Z * k, a.W * k);
    [MethodImpl(In)] public static Vector4 operator *(float k, Vector4 a) => a * k;
    [MethodImpl(In)] public static Vector4 operator /(Vector4 a, float k) => new(a.X / k, a.Y / k, a.Z / k, a.W / k);
    public static Vector4 Zero => default;
    public static Vector4 One => new(1, 1, 1, 1);
    [MethodImpl(In)] public static bool operator ==(Vector4 a, Vector4 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
    [MethodImpl(In)] public static bool operator !=(Vector4 a, Vector4 b) => !(a == b);
    public override readonly bool Equals(object? o) => o is Vector4 v && v == this;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z, W);
    [MethodImpl(In)] public static float Dot(Vector4 a, Vector4 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
    [MethodImpl(In)] public static Vector4 Transform(Vector4 v, in Matrix4x4 m) => new(v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31 + v.W * m.M41, v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32 + v.W * m.M42, v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33 + v.W * m.M43, v.X * m.M14 + v.Y * m.M24 + v.Z * m.M34 + v.W * m.M44);
    [MethodImpl(In)] public static Vector4 Transform(Vector3 v, in Matrix4x4 m) => Transform(new Vector4(v, 1), m);
    [MethodImpl(In)] public static Vector4 Lerp(Vector4 a, Vector4 b, float t) => a * (1 - t) + b * t;
    [MethodImpl(In)] public static Vector4 Clamp(Vector4 v, Vector4 a, Vector4 b) => new(Min(Max(v.X, a.X), b.X), Min(Max(v.Y, a.Y), b.Y), Min(Max(v.Z, a.Z), b.Z), Min(Max(v.W, a.W), b.W));
}

public struct Quaternion(float x, float y, float z, float w)
{
    const MethodImplOptions In = MethodImplOptions.AggressiveInlining;
    public float X = x, Y = y, Z = z, W = w;
    [MethodImpl(In)] public Quaternion(Vector3 a, float w) : this(a.X, a.Y, a.Z, w) { }
    public static Quaternion Identity => new(0, 0, 0, 1);
    [MethodImpl(In)] public static float Dot(Quaternion a, Quaternion b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
    [MethodImpl(In)] public static Quaternion Conjugate(Quaternion a) => new(-a.X, -a.Y, -a.Z, a.W);
    [MethodImpl(In)] public static Quaternion Normalize(Quaternion a) { float n = Sqrt(Dot(a, a)); return new(a.X / n, a.Y / n, a.Z / n, a.W / n); }
    [MethodImpl(In)] public static Quaternion CreateFromAxisAngle(Vector3 axis, float angle) => new(axis * Sin(angle * .5f), Cos(angle * .5f));
    [MethodImpl(In)] public static Quaternion Inverse(Quaternion a) => Conjugate(a) * (1 / Dot(a, a));
    public static Quaternion CreateFromYawPitchRoll(float yaw, float pitch, float roll)
    {
        var (sr, cr) = SinCos(roll * .5f); var (sp, cp) = SinCos(pitch * .5f); var (sy, cy) = SinCos(yaw * .5f);
        return new(cy * sp * cr + sy * cp * sr, sy * cp * cr - cy * sp * sr, cy * cp * sr - sy * sp * cr, cy * cp * cr + sy * sp * sr);
    }
    public static Quaternion CreateFromRotationMatrix(Matrix4x4 m)
    {
        float all = m.M11 + m.M22 + m.M33;
        if (all > 0) { float s = Sqrt(all + 1), k = .5f / s; return new((m.M23 - m.M32) * k, (m.M31 - m.M13) * k, (m.M12 - m.M21) * k, s * .5f); }
        if (m.M11 >= m.M22 && m.M11 >= m.M33) { float s = Sqrt(1 + m.M11 - m.M22 - m.M33), k = .5f / s; return new(.5f * s, (m.M12 + m.M21) * k, (m.M13 + m.M31) * k, (m.M23 - m.M32) * k); }
        if (m.M22 > m.M33) { float s = Sqrt(1 + m.M22 - m.M11 - m.M33), k = .5f / s; return new((m.M21 + m.M12) * k, .5f * s, (m.M32 + m.M23) * k, (m.M31 - m.M13) * k); }
        { float s = Sqrt(1 + m.M33 - m.M11 - m.M22), k = .5f / s; return new((m.M31 + m.M13) * k, (m.M32 + m.M23) * k, .5f * s, (m.M12 - m.M21) * k); }
    }
    public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
    {
        float cos = Dot(a, b); bool flip = cos < 0; if (flip) cos = -cos; float s1, s2;
        if (cos > 1 - 1e-6f) (s1, s2) = (1 - t, flip ? -t : t);
        else { float omega = Acos(cos), over = 1 / Sin(omega); s1 = Sin((1 - t) * omega) * over; s2 = Sin(t * omega) * over; if (flip) s2 = -s2; }
        return a * s1 + b * s2;
    }
    [MethodImpl(In)] public static bool operator ==(Quaternion a, Quaternion b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
    [MethodImpl(In)] public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);
    public override readonly bool Equals(object? o) => o is Quaternion v && v == this;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Z, W);
    [MethodImpl(In)] public static Quaternion operator +(Quaternion a, Quaternion b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
    [MethodImpl(In)] public static Quaternion operator -(Quaternion a) => new(-a.X, -a.Y, -a.Z, -a.W);
    [MethodImpl(In)] public static Quaternion operator *(Quaternion a, float k) => new(a.X * k, a.Y * k, a.Z * k, a.W * k);
    [MethodImpl(In)] public static Quaternion operator *(Quaternion a, Quaternion b) => new(
        a.X * b.W + b.X * a.W + (a.Y * b.Z - a.Z * b.Y), a.Y * b.W + b.Y * a.W + (a.Z * b.X - a.X * b.Z),
        a.Z * b.W + b.Z * a.W + (a.X * b.Y - a.Y * b.X), a.W * b.W - (a.X * b.X + a.Y * b.Y + a.Z * b.Z));
}

/// <summary>Rows, as in System.Numerics: a place is multiplied from the left.</summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Matrix4x4(float a, float b, float c, float d, float e, float f, float g, float h, float i, float j, float k, float l, float m, float n, float o, float p)
{
    public float M11 = a, M12 = b, M13 = c, M14 = d, M21 = e, M22 = f, M23 = g, M24 = h, M31 = i, M32 = j, M33 = k, M34 = l, M41 = m, M42 = n, M43 = o, M44 = p;
    public static Matrix4x4 Identity => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    public static bool operator ==(Matrix4x4 a, Matrix4x4 b) => a.M11 == b.M11 && a.M12 == b.M12 && a.M13 == b.M13 && a.M14 == b.M14 && a.M21 == b.M21 && a.M22 == b.M22 && a.M23 == b.M23 && a.M24 == b.M24 && a.M31 == b.M31 && a.M32 == b.M32 && a.M33 == b.M33 && a.M34 == b.M34 && a.M41 == b.M41 && a.M42 == b.M42 && a.M43 == b.M43 && a.M44 == b.M44;
    public static bool operator !=(Matrix4x4 a, Matrix4x4 b) => !(a == b);
    public override readonly bool Equals(object? other) => other is Matrix4x4 m && this == m;
    public override readonly int GetHashCode() => HashCode.Combine(M11, M22, M33, M41, M42, M43);
    public Vector3 Translation { readonly get => new(M41, M42, M43); set => (M41, M42, M43) = (value.X, value.Y, value.Z); }
    public static Matrix4x4 CreateTranslation(Vector3 v) => CreateTranslation(v.X, v.Y, v.Z);
    public static Matrix4x4 CreateTranslation(float x, float y, float z) => new(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1);
    public static Matrix4x4 CreateScale(float s) => CreateScale(s, s, s);
    public static Matrix4x4 CreateScale(Vector3 s) => CreateScale(s.X, s.Y, s.Z);
    public static Matrix4x4 CreateScale(float x, float y, float z) => new(x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, 1);
    public static Matrix4x4 CreateRotationX(float t) { var (s, c) = SinCos(t); return new(1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1); }
    public static Matrix4x4 CreateRotationX(float t, Vector3 at) { var (s, c) = SinCos(t); return new(1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, at.Y * (1 - c) + at.Z * s, at.Z * (1 - c) - at.Y * s, 1); }
    public static Matrix4x4 CreateRotationY(float t) { var (s, c) = SinCos(t); return new(c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, 0, 0, 0, 1); }
    public static Matrix4x4 CreateRotationZ(float t) { var (s, c) = SinCos(t); return new(c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1); }
    public static Matrix4x4 CreateFromQuaternion(Quaternion q)
    {
        float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z, xy = q.X * q.Y, wz = q.Z * q.W, xz = q.Z * q.X, wy = q.Y * q.W, yz = q.Y * q.Z, wx = q.X * q.W;
        return new(1 - 2 * (yy + zz), 2 * (xy + wz), 2 * (xz - wy), 0, 2 * (xy - wz), 1 - 2 * (zz + xx), 2 * (yz + wx), 0, 2 * (xz + wy), 2 * (yz - wx), 1 - 2 * (yy + xx), 0, 0, 0, 0, 1);
    }
    public static Matrix4x4 CreateLookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        var z = Vector3.Normalize(eye - target); var x = Vector3.Normalize(Vector3.Cross(up, z)); var y = Vector3.Cross(z, x);
        return new(x.X, y.X, z.X, 0, x.Y, y.Y, z.Y, 0, x.Z, y.Z, z.Z, 0, -Vector3.Dot(x, eye), -Vector3.Dot(y, eye), -Vector3.Dot(z, eye), 1);
    }
    public static Matrix4x4 CreatePerspectiveFieldOfView(float fov, float aspect, float near, float far) { float h = 1 / Tan(fov * .5f), r = far / (near - far); return new(h / aspect, 0, 0, 0, 0, h, 0, 0, 0, 0, r, -1, 0, 0, r * near, 0); }
    public static Matrix4x4 CreateOrthographic(float wide, float high, float near, float far) { float r = 1 / (near - far); return new(2 / wide, 0, 0, 0, 0, 2 / high, 0, 0, 0, 0, r, 0, 0, 0, r * near, 1); }
    private readonly Vector4 R1 => new(M11, M12, M13, M14); private readonly Vector4 R2 => new(M21, M22, M23, M24); private readonly Vector4 R3 => new(M31, M32, M33, M34); private readonly Vector4 R4 => new(M41, M42, M43, M44);
    private static Matrix4x4 Rows(Vector4 a, Vector4 b, Vector4 c, Vector4 d) => new(a.X, a.Y, a.Z, a.W, b.X, b.Y, b.Z, b.W, c.X, c.Y, c.Z, c.W, d.X, d.Y, d.Z, d.W);
    public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b) => Rows(Vector4.Transform(a.R1, b), Vector4.Transform(a.R2, b), Vector4.Transform(a.R3, b), Vector4.Transform(a.R4, b));
    public static bool Invert(Matrix4x4 q, out Matrix4x4 back)
    {
        back = default;
        if (q.M14 == 0 && q.M24 == 0 && q.M34 == 0 && q.M44 == 1)
        {
            // A turn, a stretch and a shift. The meat asks for this one thousands of times in a step.
            Vector3 x = new(q.M11, q.M12, q.M13), y = new(q.M21, q.M22, q.M23), z = new(q.M31, q.M32, q.M33), u = Vector3.Cross(y, z), v = Vector3.Cross(z, x), w = Vector3.Cross(x, y); float det = Vector3.Dot(x, u);
            if (MathF.Abs(det) < float.Epsilon) return false;
            float s = 1 / det; u *= s; v *= s; w *= s; var at = q.Translation; back = new(u.X, v.X, w.X, 0, u.Y, v.Y, w.Y, 0, u.Z, v.Z, w.Z, 0, -Vector3.Dot(at, u), -Vector3.Dot(at, v), -Vector3.Dot(at, w), 1); return true;
        }
        float a = q.M11, b = q.M12, c = q.M13, d = q.M14, e = q.M21, f = q.M22, g = q.M23, h = q.M24, i = q.M31, j = q.M32, k = q.M33, l = q.M34, m = q.M41, n = q.M42, o = q.M43, p = q.M44;
        float kplo = k * p - l * o, jpln = j * p - l * n, jokn = j * o - k * n, iplm = i * p - l * m, iokm = i * o - k * m, injm = i * n - j * m;
        float a11 = f * kplo - g * jpln + h * jokn, a12 = -(e * kplo - g * iplm + h * iokm), a13 = e * jpln - f * iplm + h * injm, a14 = -(e * jokn - f * iokm + g * injm), all = a * a11 + b * a12 + c * a13 + d * a14;
        if (MathF.Abs(all) < float.Epsilon) return false; float r = 1 / all;
        float gpho = g * p - h * o, fphn = f * p - h * n, fogn = f * o - g * n, ephm = e * p - h * m, eogm = e * o - g * m, enfm = e * n - f * m, glhk = g * l - h * k, flhj = f * l - h * j, fkgj = f * k - g * j, elhi = e * l - h * i, ekgi = e * k - g * i, ejfi = e * j - f * i;
        back = new(a11 * r, -(b * kplo - c * jpln + d * jokn) * r, (b * gpho - c * fphn + d * fogn) * r, -(b * glhk - c * flhj + d * fkgj) * r,
            a12 * r, (a * kplo - c * iplm + d * iokm) * r, -(a * gpho - c * ephm + d * eogm) * r, (a * glhk - c * elhi + d * ekgi) * r,
            a13 * r, -(a * jpln - b * iplm + d * injm) * r, (a * fphn - b * ephm + d * enfm) * r, -(a * flhj - b * elhi + d * ejfi) * r,
            a14 * r, (a * jokn - b * iokm + c * injm) * r, -(a * fogn - b * eogm + c * enfm) * r, (a * fkgj - b * ekgi + c * ejfi) * r); return true;
    }
}
