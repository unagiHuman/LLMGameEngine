#if SHADER_DEVELOPMENT_WORKER
using System.Globalization;
using System.Reflection;
using Color = Engine.Three.THREE.Color;

namespace Engine.Three;

/// <summary>Owned by one scene window. Only the development host dispatches commands, between frames.</summary>
public sealed class DevelopmentGui
{
    private readonly List<Binding> controls = [];

    internal static string Segment(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(['/', '=', '\r', '\n']) < 0 ? name :
            throw new ArgumentException($"THREE_GUI_NAME: '{name}' must be nonempty without /, = or line breaks.");

    internal Binding Register(string? folder, object target, string property, double? min, double? max, double? step,
        bool color, string source)
    {
        var binding = new Binding(folder, target, property, min, max, step, color, source);
        controls.Add(binding);
        return binding;
    }

    public bool HasEdits => controls.Any(c => c.Edited);

    public object List() => new
    {
        reset = "Rebuilding the scene discards GUI edits and uses the values in code. Export before saving.",
        controls = controls.Select(c => c.Describe()).ToArray()
    };

    public object Export(Func<string, string, string?> initializer) =>
        controls.Where(c => c.Edited).Select(c => c.Export(initializer)).ToArray();

    public object Set(string assignment)
    {
        int split = assignment.IndexOf('=');
        if (split <= 0) throw new ArgumentException("THREE_GUI_SET: use name=value.");
        string name = assignment[..split];
        var matches = controls.Where(c => c.Name == name).ToArray();
        if (matches.Length != 1)
            throw new ArgumentException($"THREE_GUI_NAME: '{name}' matched {matches.Length} controls. Use gui list and unique folder/name paths.");
        var control = matches[0];
        control.Set(assignment[(split + 1)..]);
        return control.Describe();
    }

    internal sealed class Binding
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly object target;
        private readonly MemberInfo member;
        private readonly string? folder;
        private readonly string source;
        private readonly double? min, max, step;
        private readonly object original;
        private object? edited;
        internal string Title;
        internal string Name => folder + Title;
        internal readonly Type Type;
        internal Action<object>? Changed;
        internal bool Edited => edited is not null;

        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "Only compiled into the untrimmed CoreCLR shader development worker.")]
        internal Binding(string? folder, object target, string property, double? min, double? max, double? step,
            bool color, string source)
        {
            ArgumentNullException.ThrowIfNull(target);
            this.folder = folder;
            Title = Segment(property);
            this.target = target;
            this.source = source;
            this.min = min;
            this.max = max;
            this.step = step;
            var owner = target.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            member = (MemberInfo?)owner.GetField(property, flags) ?? owner.GetProperty(property, flags)
                ?? throw new ArgumentException($"THREE_GUI_MEMBER: {owner.Name}.{property} at {source} requires a public instance field or property.");
            Type = member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;
            bool numeric = Type == typeof(double) || Type == typeof(float) || Type == typeof(int);
            if (color && Type != typeof(Color) || !numeric && Type != typeof(bool) && Type != typeof(string) && Type != typeof(Color))
                throw new ArgumentException($"THREE_GUI_TYPE: {Name} at {source} is {Type.Name}. " +
                    (color ? "addColor requires THREE.Color." : "Use double, float, int, bool, string or THREE.Color."));
            if (owner.IsValueType || member is FieldInfo { IsInitOnly: true } && Type != typeof(Color) ||
                member is PropertyInfo p && (p.GetMethod?.IsPublic != true || p.GetIndexParameters().Length != 0 ||
                    Type != typeof(Color) && (p.SetMethod?.IsPublic != true ||
                    p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)))))
                throw new ArgumentException($"THREE_GUI_MEMBER: {Name} at {source} requires a writable public member on a reference object or an existing Color.");
            if (!numeric && (min.HasValue || max.HasValue || step.HasValue) ||
                !double.IsFinite(min ?? 0) || !double.IsFinite(max ?? 0) || !double.IsFinite(step ?? 1) ||
                min > max || step <= 0)
                throw new ArgumentException($"THREE_GUI_RANGE: {Name} at {source} requires numeric bounds min <= max and positive step.");
            original = Snapshot(Read());
        }

        private object Read() => (member is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)member).GetValue(target))
            ?? throw new InvalidOperationException($"THREE_GUI_NULL: initialize {Name} at {source} before registration.");

        // Never retain a mutable Color as the original value. Export linear components without sRGB quantization.
        private static object Snapshot(object value) => value is Color c ? (c.r, c.g, c.b) : value;
        private static object JsonValue(object value) => value is ValueTuple<double, double, double> rgb
            ? new[] { rgb.Item1, rgb.Item2, rgb.Item3 } : value;
        internal object Describe() => new
        {
            name = Name, type = Type.Name, value = JsonValue(Snapshot(Read())), min, max, step, source
        };
        internal object Export(Func<string, string, string?> initializer) => new
        {
            name = Name, source = initializer(member.DeclaringType!.FullName!, member.Name) ?? source,
            original = JsonValue(original), newValue = JsonValue(edited!)
        };

        internal void Set(string text)
        {
            object value = Parse(text);
            if (value is Color color) ((Color)Read()).copy(color);
            else if (member is FieldInfo f) f.SetValue(target, value);
            else ((PropertyInfo)member).SetValue(target, value);
            object current = Read();
            var snapshot = Snapshot(current);
            edited = original.Equals(snapshot) ? null : snapshot;
            Changed?.Invoke(current);
        }

        private object Parse(string text)
        {
            if (Type == typeof(string)) return text;
            if (Type == typeof(bool) && bool.TryParse(text, out bool flag)) return flag;
            if (Type == typeof(Color))
            {
                if (text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, Invariant, out int hex))
                    return new Color(hex);
                var rgb = text.Split(',');
                if (rgb.Length == 3 && rgb.All(s => float.TryParse(s, NumberStyles.Float, Invariant, out float x) && float.IsFinite(x) && x >= 0))
                    return new Color(float.Parse(rgb[0], Invariant), float.Parse(rgb[1], Invariant), float.Parse(rgb[2], Invariant));
                throw new ArgumentException($"THREE_GUI_COLOR: {Name} expects #RRGGBB or nonnegative linear r,g,b, got '{text}'.");
            }
            if (Type != typeof(bool) && double.TryParse(text, NumberStyles.Float, Invariant, out double number) && double.IsFinite(number))
            {
                if (number < min || number > max)
                    throw new ArgumentOutOfRangeException(Name, text, $"THREE_GUI_RANGE: {Name} requires [{min?.ToString(Invariant) ?? "-inf"}, {max?.ToString(Invariant) ?? "+inf"}].");
                if (Type == typeof(double)) return number;
                if (Type == typeof(float) && float.IsFinite((float)number)) return (float)number;
                if (Type == typeof(int) && int.TryParse(text, NumberStyles.Integer, Invariant, out int integer)) return integer;
            }
            throw new ArgumentException($"THREE_GUI_VALUE: {Name} expects a finite {Type.Name}, got '{text}'.");
        }
    }
}
#endif
