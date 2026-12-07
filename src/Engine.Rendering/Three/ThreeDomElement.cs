namespace Engine.Three;

public static partial class THREE
{
    public enum PointerAction { Down, Move, Up, Cancel }
    public enum MouseButton { Left, Middle, Right }
    public readonly record struct PointerEvent(PointerAction Action, MouseButton Button, double X, double Y, double Height);

    /// <summary>A presentation input surface. The Windows host supplies client pixels and normalized scroll steps.</summary>
    public sealed class DomElement
    {
        internal event Action<PointerEvent>? Pointer;
        internal event Action<double>? Wheel;
        public bool HasListeners => Pointer is not null || Wheel is not null;

        public void DispatchPointer(PointerEvent input) => Pointer?.Invoke(input);
        public void DispatchWheel(double steps) => Wheel?.Invoke(steps);
    }

    public sealed partial class WebGLRenderer
    {
        public DomElement domElement { get; } = new();
    }
}
