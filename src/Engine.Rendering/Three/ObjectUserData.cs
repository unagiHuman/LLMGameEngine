using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Per-object author data. Changes do not affect the render declaration.</summary>
    public sealed class ObjectUserData
    {
        private readonly Dictionary<string, UserDataValue> values = new(StringComparer.Ordinal);

        public UserDataValue this[string key]
        {
            get => values.TryGetValue(key, out var value) ? value
                : throw new RenderContractException("THREE_USER_DATA_MISSING", $"Object3D.userData['{key}'] has not been set.");
            set => values[key] = new(value.RawValue, key);
        }

        public void Set(string key, object? value) => this[key] = new(value, key);
        public int Count => values.Count;
        public bool ContainsKey(string key) => values.ContainsKey(key);
        // Object3D.copy shares entry values (Three.js copies JSON data; C# reference values are shared).
        internal void CopyFrom(ObjectUserData source)
        {
            foreach (var (key, value) in source.values) values[key] = value;
        }
        public T Get<T>(string key) => this[key].Get<T>();
    }

    /// <summary>A userData entry. Numeric entries participate directly in double arithmetic.</summary>
    public readonly struct UserDataValue
    {
        internal object? RawValue { get; }
        private readonly string key;

        internal UserDataValue(object? value, string key = "") => (RawValue, this.key) = (value, key);

        public T Get<T>() => RawValue is T value ? value : throw WrongType(typeof(T).Name);

        private RenderContractException WrongType(string expected) => new("THREE_USER_DATA_TYPE",
            $"Object3D.userData['{key}'] requires {expected}, received {RawValue?.GetType().Name ?? "null"}.");

        public static implicit operator UserDataValue(double value) => new(value);
        public static implicit operator UserDataValue(string? value) => new(value);
        public static implicit operator UserDataValue(bool value) => new(value);
        public static implicit operator UserDataValue(Object3D? value) => new(value);
        public static implicit operator double(UserDataValue value) => value.RawValue switch
        {
            double number => number,
            float number => number,
            int number => number,
            uint number => number,
            long number => number,
            ulong number => number,
            short number => number,
            ushort number => number,
            byte number => number,
            sbyte number => number,
            decimal number => (double)number,
            _ => throw value.WrongType("a number")
        };
        public static implicit operator bool(UserDataValue value) => value.Get<bool>();
        public static explicit operator string(UserDataValue value) => value.Get<string>();
        public static explicit operator Object3D(UserDataValue value) => value.Get<Object3D>();
    }
}
