using System.Runtime.InteropServices;

namespace Samples.PhysicsWalk;

// Same bounded Win32/GDI presentation approach as the existing Windows game view.
// Vulkan owns rendering; this adapter presents the completed readback without changing pixels.
internal static partial class NativeWalk
{
    [StructLayout(LayoutKind.Sequential)] internal struct WindowClass
    { internal uint Style; internal nint Procedure; internal int ClassExtra, WindowExtra; internal nint Instance, Icon, Cursor, Background, Menu, ClassName; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Message
    { internal nint Window; internal uint Id; internal nuint WParam; internal nint LParam; internal uint Time; internal Point Position; internal uint Private; }
    [StructLayout(LayoutKind.Sequential)] internal unsafe struct PaintData
    { internal nint Dc; internal int Erase; internal Rect Paint; internal int Restore, Incremental; internal fixed byte Reserved[32]; }
    [StructLayout(LayoutKind.Sequential)] internal struct BitmapInfo
    { internal uint Size; internal int Width, Height; internal ushort Planes, Bits; internal uint Compression, ImageBytes; internal int XResolution, YResolution; internal uint Used, Important; internal uint Color; }
    [LibraryImport("kernel32.dll", EntryPoint="GetModuleHandleW", StringMarshalling=StringMarshalling.Utf16)] internal static partial nint Module(string? module);
    [LibraryImport("user32.dll", EntryPoint="RegisterClassW", SetLastError=true)] internal static partial ushort Register(ref WindowClass value);
    [LibraryImport("user32.dll", EntryPoint="UnregisterClassW", StringMarshalling=StringMarshalling.Utf16)] internal static partial int Unregister(string name,nint instance);
    [LibraryImport("user32.dll", EntryPoint="CreateWindowExW", StringMarshalling=StringMarshalling.Utf16, SetLastError=true)] internal static partial nint Create(uint extended,string className,string title,uint style,int x,int y,int width,int height,nint parent,nint id,nint instance,nint parameter);
    [LibraryImport("user32.dll", EntryPoint="DefWindowProcW")] internal static partial nint Default(nint window,uint message,nuint wParam,nint lParam);
    [LibraryImport("user32.dll", EntryPoint="DestroyWindow")] internal static partial int Destroy(nint window);
    [LibraryImport("user32.dll", EntryPoint="IsWindowVisible")] internal static partial int Visible(nint window);
    [LibraryImport("user32.dll", EntryPoint="ShowWindow")] internal static partial int Show(nint window,int command);
    [LibraryImport("user32.dll", EntryPoint="UpdateWindow")] internal static partial int Update(nint window);
    [LibraryImport("user32.dll", EntryPoint="SetForegroundWindow")] internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll", EntryPoint="SetWindowTextW", StringMarshalling=StringMarshalling.Utf16)] internal static partial int Text(nint window,string text);
    [LibraryImport("user32.dll", EntryPoint="EnableWindow")] internal static partial int Enable(nint window,int enabled);
    [LibraryImport("user32.dll", EntryPoint="SendMessageW")] internal static partial nint Send(nint window,uint message,nuint wParam,nint lParam);
    [LibraryImport("user32.dll", EntryPoint="InvalidateRect")] internal static partial int Invalidate(nint window,nint rect,int erase);
    [LibraryImport("user32.dll", EntryPoint="BeginPaint")] internal static partial nint BeginPaint(nint window,out PaintData paint);
    [LibraryImport("user32.dll", EntryPoint="EndPaint")] internal static partial int EndPaint(nint window,ref PaintData paint);
    [LibraryImport("user32.dll", EntryPoint="PeekMessageW")] internal static partial int Peek(out Message message,nint window,uint minimum,uint maximum,uint remove);
    [LibraryImport("user32.dll", EntryPoint="TranslateMessage")] internal static partial int Translate(ref Message message);
    [LibraryImport("user32.dll", EntryPoint="DispatchMessageW")] internal static partial nint Dispatch(ref Message message);
    [LibraryImport("user32.dll", EntryPoint="GetWindowRect")] internal static partial int WindowRect(nint window,out Rect rect);
    [LibraryImport("user32.dll", EntryPoint="GetClientRect")] internal static partial int ClientRect(nint window,out Rect rect);
    [LibraryImport("user32.dll", EntryPoint="SetProcessDpiAwarenessContext")] internal static partial int Dpi(nint context);
    [LibraryImport("gdi32.dll", EntryPoint="StretchDIBits")] internal static unsafe partial int Stretch(nint dc,int x,int y,int width,int height,int sourceX,int sourceY,int sourceWidth,int sourceHeight,void* bytes,ref BitmapInfo bitmap,uint colorUsage,uint operation);
    [LibraryImport("gdi32.dll", EntryPoint="SetStretchBltMode")] internal static partial int StretchMode(nint dc,int mode);
    [LibraryImport("gdi32.dll", EntryPoint="CreateCompatibleDC")] internal static partial nint CreateDc(nint dc);
    [LibraryImport("gdi32.dll", EntryPoint="DeleteDC")] internal static partial int DeleteDc(nint dc);
    [LibraryImport("gdi32.dll", EntryPoint="CreateDIBSection")] internal static partial nint CreateBitmap(nint dc,ref BitmapInfo bitmap,uint usage,out nint bits,nint section,uint offset);
    [LibraryImport("gdi32.dll", EntryPoint="SelectObject")] internal static partial nint SelectObject(nint dc,nint value);
    [LibraryImport("gdi32.dll", EntryPoint="DeleteObject")] internal static partial int DeleteObject(nint value);
    [LibraryImport("gdi32.dll", EntryPoint="GdiFlush")] internal static partial int Flush();
}

