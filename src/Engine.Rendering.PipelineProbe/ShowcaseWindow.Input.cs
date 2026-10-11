using System.Runtime.InteropServices;

namespace Engine.Rendering.PipelineProbe;

// Input belongs to the visible consumer window; no global keyboard polling or input worker.
internal sealed partial class ShowcaseWindow
{
    private bool freeCamera, looking, cursorClipped;
    private int cameraKeys, mouseX, mouseY;
    private NativeDemo.Point savedCursor;
    private NativeDemo.Rect savedClip;
    private bool Focused => CameraNative.ForegroundWindow() == parent;

    internal void ConfigureCamera(bool enabled)
    {
        freeCamera = enabled;
        var device = new CameraNative.RawDevice { UsagePage = 1, Usage = 2, Target = parent };
        if (CameraNative.RegisterRaw(ref device, 1, (uint)Marshal.SizeOf<CameraNative.RawDevice>()) == 0)
            throw new InvalidOperationException("SHOWCASE_MOUSE_REGISTER");
    }

    internal ShowcaseCameraInput TakeCameraInput()
    {
        if (!Focused) ResetCameraInput();
        var value = new ShowcaseCameraInput(freeCamera, Focused, looking || mouseX != 0 || mouseY != 0, cameraKeys, mouseX, mouseY);
        mouseX = mouseY = 0;
        return value;
    }

    internal string CameraHelp => freeCamera
        ? "FreeCamera | WASD: move | RMB: look | Q/E: down/up | Shift: fast | F: authored camera"
        : "F or RMB: FreeCamera";

    private unsafe bool RouteCamera(uint message, nuint key, nint parameter)
    {
        if (message == 0x1c && key == 0) ResetCameraInput(); // WM_ACTIVATEAPP
        if (message is 0x1f or 0x215) EndLook(); // WM_CANCELMODE / WM_CAPTURECHANGED
        if (message == 0x20 && looking) { CameraNative.Cursor(0); return true; }
        if (message == 0x204 && Focused) // WM_RBUTTONDOWN
        { freeCamera = true; BeginLook(); return true; }
        if (message == 0x205) { EndLook(); return true; }
        if (message is 0x100 or 0x104) // KEYDOWN / SYSKEYDOWN
        {
            bool first = ((long)parameter & (1L << 30)) == 0;
            if (key == 0x46 && first) { freeCamera = !freeCamera; ResetCameraInput(); return true; }
            if (key == 0x1b && looking) { EndLook(); return true; }
            int bit = KeyBit(key);
            if (bit != 0) { if (Focused) cameraKeys |= bit; return true; }
        }
        if (message is 0x101 or 0x105)
        { int bit = KeyBit(key); cameraKeys &= ~bit; if (bit != 0) return true; }
        if (message == 0xff && looking && Focused) // WM_INPUT; relative hardware counts
        {
            byte* bytes = stackalloc byte[64]; uint size = 64;
            uint received = CameraNative.RawData(parameter, 0x10000003, bytes, ref size,
                (uint)sizeof(CameraNative.RawHeader));
            if (received != uint.MaxValue && received >= sizeof(CameraNative.RawHeader) + sizeof(CameraNative.RawMouse)
                && received <= 64 && ((CameraNative.RawHeader*)bytes)->Type == 0)
            {
                var mouse = (CameraNative.RawMouse*)(bytes + sizeof(CameraNative.RawHeader));
                if ((mouse->Flags & 1) == 0)
                {
                    mouseX = (int)Math.Clamp((long)mouseX + mouse->X, -1000000, 1000000);
                    mouseY = (int)Math.Clamp((long)mouseY + mouse->Y, -1000000, 1000000);
                }
            }
            // DefWindowProc must release foreground raw-input storage.
        }
        return false;
    }

    private static int KeyBit(nuint key) => key switch
    { 0x57 => 1, 0x53 => 2, 0x41 => 4, 0x44 => 8, 0x51 => 16, 0x45 => 32, 0x10 => 64, _ => 0 };

    private void BeginLook()
    {
        if (looking || Image == 0) return;
        if (CameraNative.CursorPosition(out savedCursor) == 0 || CameraNative.ClipBounds(out savedClip) == 0
            || NativeDemo.WindowRect(Image, out var bounds) == 0) return;
        CameraNative.Focus(parent); CameraNative.Capture(Image);
        if (CameraNative.CapturedWindow() != Image) return;
        if (CameraNative.Clip(ref bounds) == 0) { CameraNative.ReleaseCapture(); return; }
        cursorClipped = looking = true; mouseX = mouseY = 0; CameraNative.Cursor(0);
    }

    private void EndLook()
    {
        bool wasLooking = looking; looking = false;
        if (cursorClipped) { CameraNative.Clip(ref savedClip); cursorClipped = false; }
        if (CameraNative.CapturedWindow() == Image && Image != 0) CameraNative.ReleaseCapture();
        if (wasLooking && Focused) CameraNative.SetCursorPosition(savedCursor.X, savedCursor.Y);
        if (wasLooking) CameraNative.Cursor(CameraNative.LoadCursor(0, 32512));
    }
    private void ResetCameraInput() { EndLook(); cameraKeys = mouseX = mouseY = 0; }
}

internal static partial class CameraNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct RawDevice
    { internal ushort UsagePage, Usage; internal uint Flags; internal nint Target; }
    [StructLayout(LayoutKind.Sequential)] internal struct RawHeader
    { internal uint Type, Size; internal nint Device, Parameter; }
    [StructLayout(LayoutKind.Sequential)] internal struct RawMouse
    { internal ushort Flags; internal uint Buttons, RawButtons; internal int X, Y; internal uint Extra; }
    [LibraryImport("user32.dll", EntryPoint = "RegisterRawInputDevices", SetLastError = true)]
    internal static partial int RegisterRaw(ref RawDevice devices, uint count, uint size);
    [LibraryImport("user32.dll", EntryPoint = "GetRawInputData")]
    internal static unsafe partial uint RawData(nint input, uint command, void* data, ref uint size, uint headerSize);
    [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")] internal static partial nint ForegroundWindow();
    [LibraryImport("user32.dll", EntryPoint = "SetFocus")] internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll", EntryPoint = "SetCapture")] internal static partial nint Capture(nint window);
    [LibraryImport("user32.dll", EntryPoint = "GetCapture")] internal static partial nint CapturedWindow();
    [LibraryImport("user32.dll", EntryPoint = "ReleaseCapture")] internal static partial int ReleaseCapture();
    [LibraryImport("user32.dll", EntryPoint = "GetCursorPos")] internal static partial int CursorPosition(out NativeDemo.Point point);
    [LibraryImport("user32.dll", EntryPoint = "SetCursorPos")] internal static partial int SetCursorPosition(int x, int y);
    [LibraryImport("user32.dll", EntryPoint = "GetClipCursor")] internal static partial int ClipBounds(out NativeDemo.Rect rect);
    [LibraryImport("user32.dll", EntryPoint = "ClipCursor")] internal static partial int Clip(ref NativeDemo.Rect rect);
    [LibraryImport("user32.dll", EntryPoint = "SetCursor")] internal static partial nint Cursor(nint cursor);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] internal static partial nint LoadCursor(nint instance, nint resource);
}
