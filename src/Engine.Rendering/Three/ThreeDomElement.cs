namespace Engine.Three;

public static partial class THREE
{
    public enum PointerAction { Down, Move, Up, Cancel }
    public enum MouseButton { Left, Middle, Right }
    public readonly record struct KeyboardEvent(string code, string key, bool repeat);
    /// <summary>A vertical wheel step. deltaX and deltaZ are 0 (the host reports vertical steps). The modifier
    /// flags report the keys held according to the window's keydown/keyup events.</summary>
    public readonly record struct WheelEvent(double deltaY)
    {
        public int deltaMode => 0;
        public double deltaX { get; init; }
        public double deltaZ { get; init; }
        public bool shiftKey { get; init; }
        public bool ctrlKey { get; init; }
        public bool altKey { get; init; }
        public bool metaKey { get; init; }
        /// <summary>The event goes no further: not to the elements around this one, nor to the window's and document's listeners.</summary>
        public void stopPropagation() => propagationStopped = true;
    }
    public readonly record struct PointerEvent(PointerAction Action, MouseButton Button, double X, double Y, double Height)
    {
        /// <summary>1 for the mouse; each finger has its own number while it is down.</summary>
        public int pointerId { get; init; } = 1;
        /// <summary>"mouse" or "touch".</summary>
        public string pointerType { get; init; } = "mouse";
        /// <summary>False for a finger put down while another one is.</summary>
        public bool isPrimary { get; init; } = true;
        public double clientX => X;
        public double clientY => Y;
        public int button { get; init; } = -1;
        public int buttons { get; init; }
        /// <summary>Client pixels moved since the previous pointer event on this surface (0 for the first one).</summary>
        public double movementX { get; init; }
        public double movementY { get; init; }
        public bool shiftKey { get; init; }
        public bool ctrlKey { get; init; }
        public bool altKey { get; init; }
        public bool metaKey { get; init; }
        /// <summary>The event goes no further: not to the elements around this one, nor to the window's and document's listeners.</summary>
        public void stopPropagation() => propagationStopped = true;
    }

    internal sealed class EventListeners<T>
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
    public sealed partial class DomElement
    {
        internal event Action<PointerEvent>? Pointer;
        internal event Action<double>? Wheel;
        private readonly EventListeners<PointerEvent> pointerListeners = new();
        private readonly EventListeners<WheelEvent> wheelListeners = new();
        internal readonly EventListeners<PointerEvent> WindowPointer = new();
        internal readonly EventListeners<WheelEvent> WindowWheel = new();
        // A press that began on the canvas; what the primary button went down on.
        private bool held, pressedCanvas;
        private HtmlElement? pressed;
        /// <summary>Set while PointerLockControls holds the pointer: it is over nothing then.</summary>
        internal bool Locked;
        private int mouseButtons;
        private double lastX, lastY;
        private bool hasLast;
        internal Window? SceneWindow { get; set; }
        public bool HasListeners => Pointer is not null || Wheel is not null ||
            pointerListeners.HasListeners || wheelListeners.HasListeners || WindowPointer.HasListeners || WindowWheel.HasListeners;

        public void addEventListener(string type, Action<PointerEvent> callback)
            => pointerListeners.Add(PointerType(type), callback);
        public void removeEventListener(string type, Action<PointerEvent> callback)
            => pointerListeners.Remove(PointerType(type), callback);
        public void addEventListener(string type, Action<WheelEvent> callback)
            => wheelListeners.Add(WheelType(type), callback);
        public void removeEventListener(string type, Action<WheelEvent> callback)
            => wheelListeners.Remove(WheelType(type), callback);

        internal static bool IsPointer(string type) => type is "pointerdown" or "pointermove" or "pointerup" or "pointercancel" or "lostpointercapture" or "click";
        internal static string PointerType(string type) => IsPointer(type)
            ? type : throw ThreeContract.Unsupported($"domElement event '{type}'", "Use pointerdown, pointermove, pointerup, pointercancel, lostpointercapture or click (fingers are pointer events too).");
        internal static string WheelType(string type) => type == "wheel"
            ? type : throw ThreeContract.Unsupported($"domElement event '{type}'", "Use wheel.");

        /// <summary>One pointer event of the host. A finger has pointerType "touch" and a pointerId of its own.</summary>
        public void DispatchPointer(PointerEvent input)
        {
            if (input.pointerType == "touch") { DispatchTouch(input); return; }
            int before = mouseButtons;
            int bit = input.Button switch { MouseButton.Left => 1, MouseButton.Right => 2, _ => 4 };
            mouseButtons = input.Action switch
            {
                PointerAction.Down => mouseButtons | bit,
                PointerAction.Up => mouseButtons & ~bit,
                PointerAction.Cancel => 0,
                _ => mouseButtons
            };
            // The visible HTML is over the canvas: an element under the pointer takes the event. Controls keep a drag that
            // started on the canvas (setPointerCapture) and a locked pointer.
            var page = SceneWindow?.Html;
            var target = Captured(input.pointerId, page, out var owner) ? owner
                : Locked || held && Pointer is not null ? null : page?.Hit(input.X, input.Y);
            if (target is null || input.Action == PointerAction.Cancel) Pointer?.Invoke(input);
            if (input.Action == PointerAction.Down && before == 0) held = target is null;
            if (mouseButtons == 0) held = false;
            var modifiers = SceneWindow?.Modifiers ?? default;
            input = input with
            {
                movementX = hasLast ? input.X - lastX : 0, movementY = hasLast ? input.Y - lastY : 0,
                shiftKey = modifiers.Shift, ctrlKey = modifiers.Control, altKey = modifiers.Alt, metaKey = modifiers.Meta
            };
            (lastX, lastY, hasLast) = (input.X, input.Y, input.Action != PointerAction.Cancel);
            string type = input.Action switch
            {
                PointerAction.Down when before == 0 => "pointerdown",
                PointerAction.Up when before != 0 && mouseButtons == 0 => "pointerup",
                PointerAction.Cancel => "pointercancel",
                _ => "pointermove"
            };
            int button = input.Action is PointerAction.Down or PointerAction.Up ? (int)input.Button : -1;
            if (page is null && !HasListeners) return;
            var previous = currentWindow;
            currentWindow = SceneWindow ?? previous;
            try
            {
                var e = input with { button = button, buttons = mouseButtons };
                page?.Hover(input.Action == PointerAction.Cancel ? null : target, e);
                if (type == "pointerdown" && input.Button == MouseButton.Left) (pressed, pressedCanvas) = (target, target is null);
                if (type is "pointerdown" or "pointerup" or "pointercancel") page?.Press(type == "pointerdown" ? target : null);
                Bubble(type, e, target, target is null);
                if (mouseButtons == 0) Release(input.pointerId);
                SendLost(e);
                // A primary-button press and release is a click on what holds both.
                if (input.Action == PointerAction.Up && input.Button == MouseButton.Left && (before & 1) != 0)
                {
                    var common = target;
                    while (common is not null && !common.Contains(pressed)) common = common.Parent;
                    Bubble("click", input with { button = 0, buttons = mouseButtons }, common, target is null && pressedCanvas);
                    pressed = null;
                }
            }
            finally { currentWindow = previous; }
        }

        // The canvas or the element's listeners, those of the elements around it, then the window's.
        private void Bubble(string type, PointerEvent e, HtmlElement? target, bool canvas, PointerEvent? controls = null)
        {
            propagationStopped = false;
            if (canvas) { pointerListeners.Dispatch(type, e); if (controls is { } input) Pointer?.Invoke(input); }
            else target?.Bubble(type, e);
            if (!propagationStopped) WindowPointer.Dispatch(type, e);
            propagationStopped = false;
        }

        public void DispatchWheel(double steps)
        {
            bool canvas = Locked || !hasLast || SceneWindow?.Html?.Hit(lastX, lastY) is null;
            if (canvas) Wheel?.Invoke(steps);
            if (!HasListeners) return;
            var modifiers = SceneWindow?.Modifiers ?? default;
            var e = new WheelEvent(100 * steps)
            {
                shiftKey = modifiers.Shift, ctrlKey = modifiers.Control, altKey = modifiers.Alt, metaKey = modifiers.Meta
            };
            var previous = currentWindow;
            currentWindow = SceneWindow ?? previous;
            propagationStopped = false;
            try
            {
                if (canvas) wheelListeners.Dispatch("wheel", e);
                if (!propagationStopped) WindowWheel.Dispatch("wheel", e);
            }
            finally { currentWindow = previous; propagationStopped = false; }
        }
    }

    public sealed partial class WebGLRenderer
    {
        public DomElement domElement { get; } = new();
    }
}
