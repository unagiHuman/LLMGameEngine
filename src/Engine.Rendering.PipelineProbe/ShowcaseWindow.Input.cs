using System.Runtime.InteropServices;

namespace Engine.Rendering.PipelineProbe;

// Input belongs to the visible consumer window; no global keyboard polling or input worker.
internal sealed partial class ShowcaseWindow
{
    private bool freeCamera, looking;
    private int cameraKeys, mouseX, mouseY;
    private int pointerStartX, pointerStartY;
    private readonly ShowcasePointerDelta pointerDelta = new();
    private bool Focused => CameraNative.ForegroundWindow() == parent;

    internal void ConfigureCamera(bool enabled)
    {
        freeCamera = enabled;
    }

    internal ShowcaseCameraInput TakeCameraInput()
    {
        if (!Focused) ResetCameraInput();
        var value = new ShowcaseCameraInput(freeCamera, Focused, looking || mouseX != 0 || mouseY != 0, cameraKeys, mouseX, mouseY);
        mouseX = mouseY = 0;
        return value;
    }

    internal string CameraHelp => freeCamera
        ? "FreeCamera | WASD: move | LMB/RMB drag: look | Q/E: down/up | Shift: fast | F: authored camera"
        : "F or LMB/RMB drag: FreeCamera";

    private bool RouteCamera(uint message, nuint key, nint parameter)
    {
        if (message == 0x1c && key == 0) ResetCameraInput(); // WM_ACTIVATEAPP
        if (message is 0x1f or 0x215) EndLook(); // WM_CANCELMODE / WM_CAPTURECHANGED
        if (message is 0x201 or 0x204 && Focused) // WM_LBUTTONDOWN / WM_RBUTTONDOWN
        {
            pointerStartX = (short)((long)parameter & 0xffff);
            pointerStartY = (short)(((long)parameter >> 16) & 0xffff);
            if (!freeCamera && sessionState is not null)
            {
                if (sessionState.Busy || sessionPending is not null) return true;
                if (!QueueSessionInput(3110)) return true;
                // Start retaining this gesture immediately. Waiting for the Session ACK loses
                // a short first drag when its button-up arrives before the mode-change reply.
                freeCamera = true; BeginLook(); return true;
            }
            freeCamera = true; BeginLook(); return true;
        }
        if (message is 0x202 or 0x205) { EndLook(); return true; }
        if (message is 0x100 or 0x104) // KEYDOWN / SYSKEYDOWN
        {
            bool first = ((long)parameter & (1L << 30)) == 0;
            if (key == 0x46 && first)
            {
                if (QueueSessionInput(freeCamera ? 3109 : 3110)) return true;
                freeCamera = !freeCamera; ResetCameraInput(); return true;
            }
            if (key == 0x1b && looking) { EndLook(); return true; }
            int bit = KeyBit(key);
            if (bit != 0) { if (Focused) cameraKeys |= bit; return true; }
        }
        if (message is 0x101 or 0x105)
        { int bit = KeyBit(key); cameraKeys &= ~bit; if (bit != 0) return true; }
        if (message == 0x200 && looking && Focused) // WM_MOUSEMOVE, including absolute/remote pointers
        {
            var delta = pointerDelta.Move((short)((long)parameter & 0xffff),
                (short)(((long)parameter >> 16) & 0xffff));
            mouseX = (int)Math.Clamp((long)mouseX + delta.X, -1000000, 1000000);
            mouseY = (int)Math.Clamp((long)mouseY + delta.Y, -1000000, 1000000);
            return true;
        }
        return false;
    }

    private static int KeyBit(nuint key) => key switch
    { 0x57 => 1, 0x53 => 2, 0x41 => 4, 0x44 => 8, 0x51 => 16, 0x45 => 32, 0x10 => 64, _ => 0 };

    private void BeginLook()
    {
        if (looking || Image == 0) return;
        CameraNative.Focus(parent); CameraNative.Capture(Image);
        // A normal viewport drag does not require desktop cursor-query/clip privileges.
        // WM_MOUSEMOVE already carries client coordinates for physical and absolute pointers.
        pointerDelta.Begin(pointerStartX, pointerStartY);
        looking = true; mouseX = mouseY = 0;
    }

    private void EndLook()
    {
        looking = false;
        pointerDelta.Reset();
        if (CameraNative.CapturedWindow() == Image && Image != 0) CameraNative.ReleaseCapture();
    }
    private void ResetCameraInput() { EndLook(); cameraKeys = mouseX = mouseY = 0; }
}

// Client-pixel deltas for an explicitly captured drag. No hardware-only packet assumptions,
// no global polling, no double consumption of WM_MOUSEMOVE and WM_INPUT.
internal sealed class ShowcasePointerDelta
{
    private bool active;
    private int previousX, previousY;
    internal void Begin(int x, int y) { active = true; previousX = x; previousY = y; }
    internal void Reset() => active = false;
    internal (int X, int Y) Move(int x, int y)
    {
        if (!active) return (0, 0);
        var delta = ((int)Math.Clamp((long)x - previousX, -1000000, 1000000),
            (int)Math.Clamp((long)y - previousY, -1000000, 1000000));
        previousX = x; previousY = y; return delta;
    }
}

internal static partial class CameraNative
{
    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")] internal static partial nint ForegroundWindow();
    [LibraryImport("user32.dll", EntryPoint = "SetFocus")] internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll", EntryPoint = "SetCapture")] internal static partial nint Capture(nint window);
    [LibraryImport("user32.dll", EntryPoint = "GetCapture")] internal static partial nint CapturedWindow();
    [LibraryImport("user32.dll", EntryPoint = "ReleaseCapture")] internal static partial int ReleaseCapture();
}
