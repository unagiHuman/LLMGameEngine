using System.Runtime.InteropServices;
namespace Engine.Gameplay.Windows;
internal static partial class NativeDevices
{
    [StructLayout(LayoutKind.Sequential)] internal struct Gamepad { internal ushort Buttons; internal byte LeftTrigger,RightTrigger; internal short LeftX,LeftY,RightX,RightY; }
    [StructLayout(LayoutKind.Sequential)] internal struct XState { internal uint Packet; internal Gamepad Pad; }
    [StructLayout(LayoutKind.Sequential)] internal struct PointerInfo { internal uint Type,Id,Frame,Flags; internal nint Source,Target; internal NativeGame.Point Pixel,Himetric,PixelRaw,HimetricRaw; internal uint Time,History; internal int InputData; internal uint Key; internal ulong Performance; internal uint ButtonChange; }
    [StructLayout(LayoutKind.Sequential)] internal struct TouchInfo { internal PointerInfo Pointer; internal uint Flags,Mask; internal NativeGame.Rect Contact,RawContact; internal uint Orientation,Pressure; }
    [StructLayout(LayoutKind.Sequential)] internal struct WaveFormat { internal ushort Format,Channels; internal uint SampleRate,ByteRate; internal ushort BlockAlign,Bits,Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct WaveHeader { internal nint Data; internal uint Length,Recorded; internal nuint User; internal uint Flags,Loops; internal nint Next; internal nuint Reserved; }
    [LibraryImport("xinput1_4.dll", EntryPoint="XInputGetState")] internal static partial uint Controller(uint user,out XState state);
    [LibraryImport("user32.dll", EntryPoint="GetPointerTouchInfo")] internal static partial int Touch(uint id,out TouchInfo info);
    [LibraryImport("winmm.dll", EntryPoint="waveOutOpen")] internal static partial uint WaveOpen(out nint handle,uint device,ref WaveFormat format,nint callback,nuint instance,uint flags);
    [LibraryImport("winmm.dll", EntryPoint="waveOutPrepareHeader")] internal static partial uint WavePrepare(nint handle,nint header,uint size);
    [LibraryImport("winmm.dll", EntryPoint="waveOutWrite")] internal static partial uint WaveWrite(nint handle,nint header,uint size);
    [LibraryImport("winmm.dll", EntryPoint="waveOutUnprepareHeader")] internal static partial uint WaveUnprepare(nint handle,nint header,uint size);
    [LibraryImport("winmm.dll", EntryPoint="waveOutReset")] internal static partial uint WaveReset(nint handle);
    [LibraryImport("winmm.dll", EntryPoint="waveOutClose")] internal static partial uint WaveClose(nint handle);
    [LibraryImport("user32.dll", EntryPoint="PrintWindow")] internal static partial int PrintWindow(nint window,nint dc,uint flags);
}
