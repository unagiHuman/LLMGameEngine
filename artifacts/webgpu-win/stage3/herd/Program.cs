using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Program
{
#if !BROWSER
    public static void Main(string[] args)
    {
        using var process = Process.GetCurrentProcess();
        var start = new DateTimeOffset(process.StartTime);
        using var run = new Trial(int.Parse(args[0]));
        run.Advance();
        long firstUs = (DateTimeOffset.Now - start).Ticks / 10;
        while (!run.Advance()) { }
        if (args[0] == "0")
        {
            File.WriteAllBytes(args[1], run.Saved!);
            run.Load();
            while (!run.Replay()) { }
        }
        process.Refresh();
        Console.WriteLine(run.Result(firstUs, process.PeakWorkingSet64));
    }
#else
    static Trial? run;
    static nint text, buffer;
    static int size;
    static nint Replace(string s)
    {
        Marshal.FreeCoTaskMem(text);
        return text = Marshal.StringToCoTaskMemUTF8(s);
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_init")]
    public static int Init(int count)
    {
        try { run = new Trial(count); return 1; }
        catch (Exception e) { Replace(e.ToString()); return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_buffer")]
    public static nint Buffer(int length)
    {
        if (length <= 0 || length != run!.Saved?.Length) return 0;
        size = length;
        return buffer = Marshal.AllocCoTaskMem(length);
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_load")]
    public static int Load()
    {
        try
        {
            byte[]? data = null;
            if (buffer != 0)
            {
                data = new byte[size];
                Marshal.Copy(buffer, data, 0, size);
            }
            run!.Load(data);
            return 1;
        }
        catch (Exception e) { Replace(e.ToString()); return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_tick")]
    public static int Tick(int replay)
    {
        try { return (replay != 0 ? run!.Replay() : run!.Advance()) ? 1 : 0; }
        catch (Exception e) { Replace(e.ToString()); return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_result")]
    public static nint Result()
    {
        try { return Replace(run!.Result()); }
        catch (Exception e) { Replace(e.ToString()); return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "herd_error")]
    public static nint Error() => text;

    [UnmanagedCallersOnly(EntryPoint = "herd_dispose")]
    public static void Dispose()
    {
        run?.Dispose();
        run = null;
        Marshal.FreeCoTaskMem(text);
        Marshal.FreeCoTaskMem(buffer);
        text = buffer = 0;
    }
#endif
}
