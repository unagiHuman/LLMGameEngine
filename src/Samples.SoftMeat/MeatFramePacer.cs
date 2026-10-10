using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Samples.SoftMeat;

// Owns one Windows high-resolution waitable timer. No global timer/clock changes.
internal sealed class MeatFramePacer : IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern nint CreateWaitableTimerExW(nint attributes,string? name,uint flags,uint access);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool SetWaitableTimer(nint timer,ref long dueTime,int period,nint callback,nint argument,bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle,uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    private nint timer;
    private long anchor=Stopwatch.GetTimestamp(),frame;
    internal MeatFramePacer(bool enabled)
    {
        if(!enabled)return;
        timer=CreateWaitableTimerExW(0,null,2,0x100002);
        if(timer==0)throw new Win32Exception(Marshal.GetLastWin32Error(),"MEAT_FRAME_TIMER_CREATE");
    }
    internal void Wait()
    {
        if(timer==0)return;
        long target=anchor+frame++*Stopwatch.Frequency/60;
        long remaining=target-Stopwatch.GetTimestamp();
        if(remaining<=0)return;
        long due=-Math.Max(1,remaining*10_000_000/Stopwatch.Frequency);
        if(!SetWaitableTimer(timer,ref due,0,0,0,false))throw new Win32Exception(Marshal.GetLastWin32Error(),"MEAT_FRAME_TIMER_SET");
        if(WaitForSingleObject(timer,1000)!=0)throw new InvalidOperationException("MEAT_FRAME_TIMER_WAIT");
    }
    public void Dispose(){if(timer!=0){CloseHandle(timer);timer=0;}}
}
