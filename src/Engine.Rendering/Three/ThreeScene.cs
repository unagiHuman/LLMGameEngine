namespace Engine.Three;

public static partial class THREE
{
    /// <summary>One scene factory shared by Cook and the game.</summary>
    public interface IScene
    {
        static abstract WebGLRenderer Create();
    }

    public readonly record struct Window(int innerWidth, int innerHeight);
    [ThreadStatic] private static Window? currentWindow;

    /// <summary>Output pixels for the active animation callback. Cook uses 1280 × 720.</summary>
    public static Window window => currentWindow ?? new(1280, 720);
}
