// Public evaluation adapter. Use the same game state and update logic as the visible game.
public interface IMiniGameStatus
{
    long Tick { get; }
    bool Won { get; }
    bool Lost { get; }
    int Score { get; }
}

public interface IMiniGame : IMiniGameStatus, IDisposable
{
    // One 1/64 second tick. Axes are -1, 0 or 1. Primary/reset are held buttons.
    void Step(int moveX, int moveZ, bool primary, bool reset);
    string Inspect(); // Strict JSON object: common status and task-specific fields.
    byte[] Save();
    void Load(byte[] state);
    void CapturePpm(string newPath); // Real renderer output, binary P6 RGB8, only with -Gpu.
}

// The game must expose public static IMiniGame MiniGameEntry.Create().
// The checker loads the compiled game and calls this adapter; it does not run Main().
