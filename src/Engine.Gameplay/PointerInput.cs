using System.Numerics;

namespace Engine.Gameplay;

public enum PointerEventKind { Move, Down, Up, Cancel, CancelAll }
public enum PointerButton { Primary, Secondary, Middle }
public readonly record struct PointerKey(InputSource Source, string Device, int Id = 0);
public readonly record struct PointerSample(long Sequence, PointerKey Pointer, PointerEventKind Kind, Vector2 Position,
    PointerButton Button = PointerButton.Primary, int SurfaceWidth = 0, int SurfaceHeight = 0);
