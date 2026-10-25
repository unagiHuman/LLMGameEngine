using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace Engine.Platform.Windows;

internal static partial class WindowNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Class
    { internal uint Style; internal nint Procedure; internal int ClassExtra, WindowExtra; internal nint Instance, Icon, Cursor, Background, Menu, Name; }
    [StructLayout(LayoutKind.Sequential)] internal struct Message
    { internal nint Window; internal uint Id; internal nuint WParam; internal nint LParam; internal uint Time; internal Point Position; internal uint Private; }
    [StructLayout(LayoutKind.Sequential)] internal struct Pointer
    { internal uint Type, Id, Frame, Flags; internal nint Source, Target; internal Point Pixel, Himetric, RawPixel, RawHimetric; internal uint Time, History; internal int InputData; internal uint Keys; internal ulong Performance; internal uint ButtonChange; }
    [StructLayout(LayoutKind.Sequential)] internal struct Gamepad { internal ushort Buttons; internal byte LeftTrigger, RightTrigger; internal short LeftX, LeftY, RightX, RightY; }
    [StructLayout(LayoutKind.Sequential)] internal struct ControllerState { internal uint Packet; internal Gamepad Pad; }
    [LibraryImport("kernel32.dll", EntryPoint="GetModuleHandleW", StringMarshalling=StringMarshalling.Utf16)] internal static partial nint Module(string? name);
    [LibraryImport("user32.dll", EntryPoint="RegisterClassW", SetLastError=true)] internal static partial ushort Register(ref Class value);
    [LibraryImport("user32.dll", EntryPoint="UnregisterClassW", StringMarshalling=StringMarshalling.Utf16)] internal static partial int Unregister(string name, nint instance);
    [LibraryImport("user32.dll", EntryPoint="CreateWindowExW", StringMarshalling=StringMarshalling.Utf16, SetLastError=true)] internal static partial nint Create(uint extended, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32.dll", EntryPoint="DefWindowProcW")] internal static partial nint Default(nint window, uint message, nuint key, nint parameter);
    [LibraryImport("user32.dll", EntryPoint="DestroyWindow")] internal static partial int Destroy(nint window);
    [LibraryImport("user32.dll", EntryPoint="ShowWindow")] internal static partial int Show(nint window, int command);
    [LibraryImport("user32.dll", EntryPoint="PeekMessageW")] internal static partial int Peek(out Message message, nint window, uint min, uint max, uint remove);
    [LibraryImport("user32.dll", EntryPoint="TranslateMessage")] internal static partial int Translate(ref Message message);
    [LibraryImport("user32.dll", EntryPoint="DispatchMessageW")] internal static partial nint Dispatch(ref Message message);
    [LibraryImport("user32.dll", EntryPoint="AdjustWindowRectEx")] internal static partial int Adjust(ref Rect rect, uint style, int menu, uint extended);
    [LibraryImport("user32.dll", EntryPoint="GetClientRect")] internal static partial int ClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll", EntryPoint="SetFocus")] internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll", EntryPoint="SetCapture")] internal static partial nint Capture(nint window);
    [LibraryImport("user32.dll", EntryPoint="GetCapture")] internal static partial nint Captured();
    [LibraryImport("user32.dll", EntryPoint="ReleaseCapture")] internal static partial int Release();
    [LibraryImport("user32.dll", EntryPoint="LoadCursorW")] internal static partial nint Cursor(nint instance, nint name);
    [LibraryImport("user32.dll", EntryPoint="GetMessageExtraInfo")] internal static partial nint ExtraInfo();
    [LibraryImport("user32.dll", EntryPoint="GetPointerInfo")] internal static partial int PointerInfo(uint id, out Pointer value);
    [LibraryImport("user32.dll", EntryPoint="ScreenToClient")] internal static partial int ToClient(nint window, ref Point value);
    [LibraryImport("xinput1_4.dll", EntryPoint="XInputGetState")] internal static partial uint Controller(uint user, out ControllerState state);
}
