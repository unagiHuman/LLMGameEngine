using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>A shader uniform value with typed assignment and in-place vector editing.</summary>
    public sealed class UniformValue
    {
        internal static UniformValue Empty { get; } = new(null);
        internal object? RawValue { get; }

        private UniformValue(object? value) => RawValue = value;
        internal static UniformValue From(object? value) => value switch
        {
            null => Empty,
            UniformValue wrapped => wrapped,
            _ => new(value)
        };

        public Vector2 set(double x, double y) => Require<Vector2>("set(x, y)").set(x, y);
        public Vector3 set(double x, double y, double z) => Require<Vector3>("set(x, y, z)").set(x, y, z);
        public Vector4 set(double x, double y, double z, double w) => Require<Vector4>("set(x, y, z, w)").set(x, y, z, w);

        private T Require<T>(string operation) => RawValue is T value ? value
            : throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                $"Uniform.value {operation} requires {typeof(T).Name}, received {RawValue?.GetType().Name ?? "null"}.");

        public static implicit operator UniformValue(int value) => new(value);
        public static implicit operator UniformValue(float value) => new(value);
        public static implicit operator UniformValue(double value) => new(value);
        public static implicit operator UniformValue(bool value) => new(value);
        public static implicit operator UniformValue(Vector2? value) => From(value);
        public static implicit operator UniformValue(Vector3? value) => From(value);
        public static implicit operator UniformValue(Vector4? value) => From(value);
        public static implicit operator UniformValue(Matrix3? value) => From(value);
        public static implicit operator UniformValue(Matrix4? value) => From(value);
        public static implicit operator UniformValue(float[]? value) => From(value);
        public static implicit operator UniformValue(Vector2[]? value) => From(value);
        public static implicit operator UniformValue(Vector3[]? value) => From(value);
        public static implicit operator UniformValue(Vector4[]? value) => From(value);
        public static implicit operator UniformValue(Matrix4[]? value) => From(value);
        public static implicit operator UniformValue(Color? value) => From(value);
        public static implicit operator UniformValue(Texture? value) => From(value);
        public static implicit operator UniformValue(N.Vector2 value) => new(value);
        public static implicit operator UniformValue(N.Vector4 value) => new(value);

        public static explicit operator int(UniformValue value) => value.Require<int>("conversion");
        public static explicit operator float(UniformValue value) => value.Require<float>("conversion");
        public static explicit operator double(UniformValue value) => value.Require<double>("conversion");
        public static explicit operator bool(UniformValue value) => value.Require<bool>("conversion");
        public static explicit operator Vector2(UniformValue value) => value.Require<Vector2>("conversion");
        public static explicit operator Vector3(UniformValue value) => value.Require<Vector3>("conversion");
        public static explicit operator Vector4(UniformValue value) => value.Require<Vector4>("conversion");
        public static explicit operator Matrix3(UniformValue value) => value.Require<Matrix3>("conversion");
        public static explicit operator Matrix4(UniformValue value) => value.Require<Matrix4>("conversion");
        public static explicit operator Color(UniformValue value) => value.Require<Color>("conversion");
        public static explicit operator Texture(UniformValue value) => value.Require<Texture>("conversion");
        public static explicit operator N.Vector2(UniformValue value) => value.Require<N.Vector2>("conversion");
        public static explicit operator N.Vector4(UniformValue value) => value.Require<N.Vector4>("conversion");
    }
}
