using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Mouse actions for OrbitControls.mouseButtons. LEFT/MIDDLE/RIGHT name the buttons with the same values.</summary>
    public enum MOUSE
    {
        ROTATE = 0,
        DOLLY = 1,
        PAN = 2,
        LEFT = 0,
        MIDDLE = 1,
        RIGHT = 2
    }

    /// <summary>The action each mouse button starts. Defaults: LEFT rotate, MIDDLE dolly, RIGHT pan; null disables the button.</summary>
    public sealed class MouseButtons
    {
        public MOUSE? LEFT { get; set; } = MOUSE.ROTATE;
        public MOUSE? MIDDLE { get; set; } = MOUSE.DOLLY;
        public MOUSE? RIGHT { get; set; } = MOUSE.PAN;
    }

    /// <summary>Named callbacks of an addon control ("change", "lock", ...).</summary>
    internal sealed class ControlEvents
    {
        private readonly Dictionary<string, List<Delegate>> listeners = new(StringComparer.Ordinal);

        internal void Add(string type, Delegate callback, string supported, params string[] types)
        {
            ArgumentNullException.ThrowIfNull(type);
            ArgumentNullException.ThrowIfNull(callback);
            if (Array.IndexOf(types, type) < 0)
                throw ThreeContract.Unsupported($"control event '{type}'", $"Use {supported}.");
            if (!listeners.TryGetValue(type, out var list)) listeners.Add(type, list = []);
            if (!list.Contains(callback)) list.Add(callback);
        }

        internal void Remove(string type, Delegate callback)
        {
            if (listeners.TryGetValue(type, out var list)) list.Remove(callback);
        }

        internal void Clear() => listeners.Clear();

        internal void Dispatch(string type)
        {
            if (listeners.Count == 0 || !listeners.TryGetValue(type, out var list) || list.Count == 0) return;
            var payload = new ControlEvent(type);
            foreach (var callback in list.ToArray())
            {
                if (!list.Contains(callback)) continue;
                if (callback is Action action) action();
                else ((Action<object?>)callback)(payload);
            }
        }
    }

    /// <summary>The event object passed to control listeners that take one argument.</summary>
    public sealed record ControlEvent(string type);
}
