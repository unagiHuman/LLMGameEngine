namespace Engine.Three;

public static partial class THREE
{
    public enum PointerAction { Down, Move, Up, Cancel }
    public enum MouseButton { Left, Middle, Right }
    public readonly record struct KeyboardEvent(string code, string key, bool repeat);
    public readonly record struct WheelEvent(double deltaY)
    {
        public int deltaMode => 0;
    }
    public readonly record struct PointerEvent(PointerAction Action, MouseButton Button, double X, double Y, double Height)
    {
        public double clientX => X;
        public double clientY => Y;
        public int button { get; init; } = -1;
        public int buttons { get; init; }
    }

    private sealed class EventListeners<T>
    {
        private sealed record Registration(Action<T> Callback);
        private readonly Dictionary<string, List<Registration>> events = new(StringComparer.Ordinal);
        internal bool HasListeners => events.Count != 0;

        internal void Add(string type, Action<T> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (!events.TryGetValue(type, out var listeners)) events.Add(type, listeners = []);
            if (!listeners.Any(item => item.Callback == callback)) listeners.Add(new(callback));
        }

        internal void Remove(string type, Action<T> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (!events.TryGetValue(type, out var listeners)) return;
            listeners.RemoveAll(item => item.Callback == callback);
            if (listeners.Count == 0) events.Remove(type);
        }

        internal void Dispatch(string type, T value)
        {
            if (!events.TryGetValue(type, out var listeners)) return;
            // A listener added during dispatch starts with the next event. Removal takes effect immediately.
            foreach (var item in listeners.ToArray())
                if (listeners.Any(active => ReferenceEquals(active, item))) item.Callback(value);
        }
    }

    /// <summary>A presentation input surface. The Windows host supplies client pixels and normalized scroll steps.</summary>
    public sealed class DomElement
    {
        internal event Action<PointerEvent>? Pointer;
        internal event Action<double>? Wheel;
        private readonly EventListeners<PointerEvent> pointerListeners = new();
        private readonly EventListeners<WheelEvent> wheelListeners = new();
        private int mouseButtons;
        internal Window? SceneWindow { get; set; }
        public bool HasListeners => Pointer is not null || Wheel is not null ||
            pointerListeners.HasListeners || wheelListeners.HasListeners;

        public void addEventListener(string type, Action<PointerEvent> callback)
            => pointerListeners.Add(PointerType(type), callback);
        public void removeEventListener(string type, Action<PointerEvent> callback)
            => pointerListeners.Remove(PointerType(type), callback);
        public void addEventListener(string type, Action<WheelEvent> callback)
            => wheelListeners.Add(WheelType(type), callback);
        public void removeEventListener(string type, Action<WheelEvent> callback)
            => wheelListeners.Remove(WheelType(type), callback);

        private static string PointerType(string type) => type is "pointerdown" or "pointermove" or "pointerup" or "pointercancel" or "click"
            ? type : throw ThreeContract.Unsupported($"domElement event '{type}'", "Use pointerdown, pointermove, pointerup, pointercancel or click.");
        private static string WheelType(string type) => type == "wheel"
            ? type : throw ThreeContract.Unsupported($"domElement event '{type}'", "Use wheel.");

        public void DispatchPointer(PointerEvent input)
        {
            int before = mouseButtons;
            int bit = input.Button switch { MouseButton.Left => 1, MouseButton.Right => 2, _ => 4 };
            mouseButtons = input.Action switch
            {
                PointerAction.Down => mouseButtons | bit,
                PointerAction.Up => mouseButtons & ~bit,
                PointerAction.Cancel => 0,
                _ => mouseButtons
            };
            Pointer?.Invoke(input);
            string type = input.Action switch
            {
                PointerAction.Down when before == 0 => "pointerdown",
                PointerAction.Up when before != 0 && mouseButtons == 0 => "pointerup",
                PointerAction.Cancel => "pointercancel",
                _ => "pointermove"
            };
            int button = input.Action is PointerAction.Down or PointerAction.Up ? (int)input.Button : -1;
            Dispatch(pointerListeners, type, input with { button = button, buttons = mouseButtons });
            // A primary-button press and release on the surface is a click.
            if (input.Action == PointerAction.Up && input.Button == MouseButton.Left && (before & 1) != 0)
                Dispatch(pointerListeners, "click", input with { button = 0, buttons = mouseButtons });
        }

        public void DispatchWheel(double steps)
        {
            Wheel?.Invoke(steps);
            Dispatch(wheelListeners, "wheel", new(100 * steps));
        }

        private void Dispatch<T>(EventListeners<T> listeners, string type, T value)
        {
            if (!listeners.HasListeners) return;
            var previous = currentWindow;
            currentWindow = SceneWindow ?? previous;
            try { listeners.Dispatch(type, value); }
            finally { currentWindow = previous; }
        }
    }

    public sealed partial class WebGLRenderer
    {
        public DomElement domElement { get; } = new();
    }
}
