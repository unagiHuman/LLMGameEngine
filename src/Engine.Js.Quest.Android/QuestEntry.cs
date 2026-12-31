using System.Runtime.InteropServices;
using System.Text;
using Engine.XR.OpenXR;

internal static unsafe class QuestEntry
{
    [DllImport("__Internal")] static extern int android_init(nint env, nint type);
    [DllImport("__Internal")] static extern int android_path(nint env, nint path, byte* buffer, int length);
    [DllImport("__Internal")] static extern void android_log([MarshalAs(UnmanagedType.LPUTF8Str)] string message);
    [DllImport("__Internal")] static extern nint quest_retain(nint env, nint activity, out nint vm);
    [DllImport("__Internal")] static extern void quest_release(nint env, nint activity);

    private sealed class LogWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? value) { if (value != null) android_log(value); }
    }

    [UnmanagedCallersOnly(EntryPoint = "Java_org_llmgameengine_android_GameActivity_lifecycle")]
    public static void Lifecycle(nint env, nint type, int state) => OpenXRHost.SetActivityState(state);

    [UnmanagedCallersOnly(EntryPoint = "Java_org_llmgameengine_android_GameActivity_runQuest")]
    public static int MainLoop(nint env, nint type, nint activity, nint path)
    {
        nint reference = 0;
        try
        {
            if (android_init(env, type) != 0) throw new InvalidOperationException("JNI initialization failed");
            reference = quest_retain(env, activity, out var vm);
            byte* buffer = stackalloc byte[4096];
            if (android_path(env, path, buffer, 4096) != 0) throw new ArgumentException("Invalid asset root");
            string root = Marshal.PtrToStringUTF8((nint)buffer)!;
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", root + "/");
            Console.SetOut(new LogWriter());
            Console.SetError(Console.Out);
            using var page = new Page(Path.Combine(root, "src/index.html"));
            OpenXRHost.RunAndroid(page, Path.Combine(root, "shaders"), vm, reference);
            return 0;
        }
        catch (Exception ex) { android_log("QUEST_START_FAILED " + ex); return -1; }
        finally { if (reference != 0) quest_release(env, reference); }
    }
}
