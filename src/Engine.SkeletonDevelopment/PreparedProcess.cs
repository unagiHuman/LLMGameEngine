using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Engine.SkeletonDevelopment;

internal static class PreparedProcess
{
    internal static int Launch(string config, string deps, string endpoint, string key, string lifetime)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } dotnet)
            return 1;
        try
        {
            string[] arguments = [dotnet, "exec", "--runtimeconfig", config, "--depsfile", deps,
                typeof(PreparedProcess).Assembly.Location, "--prepare-host", endpoint, key, lifetime];
            // The executable and config arguments names are Windows files. The other
            // arguments are fixed tokens or SDK-generated pipe names and hashes.
            if (arguments.Any(argument => argument.Contains('"') || argument.EndsWith('\\')))
                throw new ArgumentException("GAME_DEV_PREPARED_HOST_ARGUMENTS");
            var command = new StringBuilder(string.Join(" ", arguments.Select(argument => "\"" + argument + "\"")));
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            // A detached host must not keep the caller's stdout/stderr pipes open.
            // The broker reports the pid; the caller waits for that pid on the SDK pipe.
            const uint createNoWindow = 0x08000000;
            if (!CreateProcess(dotnet, command, 0, 0, false, createNoWindow, 0, null, ref startup, out var process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try { Console.WriteLine(process.ProcessId); }
            finally { CloseHandle(process.Thread); CloseHandle(process.Process); }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        internal int Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        internal ushort ShowWindow, ReservedBytes;
        internal nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string application, StringBuilder command, nint processAttributes,
        nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment,
        string? directory, ref StartupInfo startup, out ProcessInfo process);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
