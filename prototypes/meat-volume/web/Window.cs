using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace MeatVolumePrototype.Ios
{
    /// <summary>What the game sees instead of a desktop window, like the one of the iPhone. The page hands in the mouse, the fingers and the keys.</summary>
    internal sealed class PhoneWindow : IDisposable
    {
        private static readonly List<PointerSample> waiting = []; private static InputActionMap? keys; private static PhoneWindow? shown; private static long sequence;
        public static bool Both; public Action? Parking; public nint Handle => 1; public bool IsOpen => true; public event Action<int>? PresentationWheel;
        public PhoneWindow(InputActionMap actions) { keys = actions; shown = this; waiting.Clear(); Both = false; }
        public InputActionSnapshot PumpEvents() => keys!.TakeSnapshot();
        public PointerSample[] TakePointerEvents() { var all = waiting.ToArray(); waiting.Clear(); return all; }
        public void Dispose() { }

        // BrowserInput owns capture, cancellation and the active fingers.
        // Only surface coordinates and engine events enter the game.
        [UnmanagedCallersOnly]
        internal static void Pointer(int who, int kind, float x, float y)
        {
            const int wide = 1920, high = 1080;
            var key = who < 0 ? new PointerKey(InputSource.Mouse, "mouse") : new PointerKey(InputSource.Touch, "touch", who);
            var button = who switch { -2 => PointerButton.Secondary, -3 => PointerButton.Middle, _ => PointerButton.Primary };
            var position = Vector2.Clamp(new(x * wide, y * high), Vector2.Zero, new(wide - 1, high - 1));
            var what = (PointerEventKind)kind;
            var sample = new PointerSample(++sequence, key, what, position, button, wide, high);
            if (what == PointerEventKind.Down)
                waiting.Add(sample with { Kind = PointerEventKind.Move });
            waiting.Add(sample);
        }
        private static readonly string[] names = ["escape", "r", "f", "m", "space", "enter", "t", "q", "e"];
        [UnmanagedCallersOnly] internal static void Key(int which, int down) { if (which >= 0 && which < names.Length) keys?.Key(names[which], down != 0); }
        [UnmanagedCallersOnly] internal static void Wheel(float by) => shown?.PresentationWheel?.Invoke((int)by);
    }
}

namespace MeatVolumePrototype
{
    /// <summary>One thread, so the team is the caller alone.</summary>
    internal static class Team { public static void During(Action work) => work(); public static void Each(int count, Action<int> work) { for (int n = 0; n < count; n++) work(n); } }

    internal static class Lanes
    {
        public static Vector3 AsVector3(this Vector4 v) => new(v.X, v.Y, v.Z); public static Vector128<float> AsVector128(this Vector4 v) => Vector128.Create(v.X, v.Y, v.Z, v.W); public static Vector4 AsVector4(this Vector128<float> v) => new(v[0], v[1], v[2], v[3]);
    }

    /// <summary>The materials are compiled by the page itself, from the same GLSL.</summary>
    internal static class MeatPack
    {
        public static void Write(string folder, MaterialProgramLibrary programs, MaterialShaderPackage standard) => throw new NotSupportedException();
        public static (MaterialProgramLibrary, MaterialShaderPackage) Read(string folder)
        {
            // The page has the surfaces of the deer stage itself: see materials.ts.
            if (folder.EndsWith("/" + MeatStage.Materials(true, true)))
                return (new(new[] { "smoke", "beads", "pool", "meat", "board", "skin", "flame", "camp" }.ToDictionary(n => n, n => new MaterialShaderPackage(new(n, "", n is "meat" or "board" or "skin" or "camp"), true))), new(new("standard", "", true), true));
            foreach (var (fire, leg) in new[] { (true, false), (false, false) }) if (folder.EndsWith("/" + MeatStage.Materials(fire, leg))) { var cooker = new ShaderDevelopmentCooker(); return (MeatScene.Cook(cooker, false, leg, fire, leg), cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package); }
            throw new ArgumentException(folder);
        }
    }

    internal static class SoundChecks { public static bool Run(string path) => false; }
    internal static class KindleChecks { public static bool Run(string? path) => false; internal static float Saw(float seconds, float perSecond) => 0; }
    internal static class FireChecks { public static bool Run(string? path) => false; }
}

internal enum FramePhase { Input, Controls, Advance, Present, Simulate, Restart }
[Flags] internal enum FrameFact {
    Preparing=1, Leaving=2, Next=4, Exit=8, Reading=16, Chosen=32, Choosing=64,
    Free=128, Hunt=256, Reset=512, Night=1024, Mute=2048, Wheel=4096, Pointer=8192
}
[Flags] internal enum FrameCommand {
    Discard=1, CloseBook=2, Choose=4, Stages=8, Interrupt=16,
    Camp=32, Night=64, Meat=128, Mute=256
}
internal static unsafe class WebMain
{
    public static int Main(string[] args)
    {
        if (!MeatVolumePrototype.MeatAhead.Helper) fixed (char* s = MeatVolumePrototype.MeatBook.Home) Page.Files(s, MeatVolumePrototype.MeatBook.Home.Length); Start(
#if FREE_DEER
            ["hunt", "--anywhere", "34"] // the trial alone, see build.sh
#else
            MeatVolumePrototype.MeatStage.Home.Split(' ')
#endif
            ); if (MeatVolumePrototype.MeatAhead.Helper) return 0; Page.Run(&Frame, &MeatVolumePrototype.Ios.PhoneWindow.Pointer, &MeatVolumePrototype.Ios.PhoneWindow.Key, &MeatVolumePrototype.Ios.PhoneWindow.Wheel, &Renew, &Hear, &Command, &Pose); return 0;
    }
    internal static WebCommands? Commands;
    /// <summary>Draws what stands there, without a step of the game, as an eye anywhere else sees it. For the camera of studio.ts.</summary>
    internal static Action<float, float, float, Vector3>? Look;
    [UnmanagedCallersOnly]
    private static void Pose(float yaw, float pitch, float distance, float x, float y, float z)
    {
        try { Look?.Invoke(yaw, pitch, distance, new(x, y, z)); }
        catch (Exception e) { Console.Error.WriteLine(e); }
    }
    [UnmanagedCallersOnly]
    private static int Command(int request)
    {
        try { return Commands?.Request(request) ?? 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 0; }
    }
    private static bool collected; // once what the start left behind is gone, the sounds need no more of it
    private static IEnumerator<string>? sounds = MeatVolumePrototype.MeatSound.Prepare().GetEnumerator();
    [DllImport("__Internal", EntryPoint = "web_options")] private static extern int Options();
    [DllImport("__Internal", EntryPoint = "web_input_mode")] private static extern void InputMode(int multiTouch, int cancelOutside);
    private static void Start(string[] args)
    {
        Engine.Platform.Windows.WindowsAudioOutput.Quiet(); MeatProgram.Next = null; MeatProgram.Execute = null; Commands = null; Look = null;
        // Reapply the page's pointer mode when another deer is started.
        // The page may also ask for one of the four forests (?woods=1..4), to look at it again.
        int page = Options();
        if ((page & 1) != 0) args = [.. args, "--thumb"];
        if ((page & 16) == 0) args = [.. args.Where(arg => arg != "--wild")]; // ?make=0 keeps the earlier pit trial
        if ((page & 14) >> 1 is > 0 and int woods && !args.Contains("--woods")) args = [.. args, "--woods", $"{woods}"];
        MeatProgram.Run(args); if (MeatVolumePrototype.MeatAhead.Helper) return;
        // The stage selects its policy once, including on a restart.
        InputMode(MeatVolumePrototype.Ios.PhoneWindow.Both ? 1 : 0, MeatVolumePrototype.MeatFlank.Socket ? 1 : 0);
    }
    /// <summary>The graphics were lost and are new: every mesh has to be sent again.</summary>
    [UnmanagedCallersOnly] private static short* Hear(int frames) => Engine.Platform.Windows.WindowsAudioOutput.Hear(frames);
    [UnmanagedCallersOnly] private static void Renew() => ForwardWindowPresenter.Forget();
    /// <summary>Execute one phase. Negative results stop this stage immediately.</summary>
    [UnmanagedCallersOnly]
    private static int Frame(int operation, int steps)
    {
        // Before the first picture the sounds are made, a few in every turn, so that the page can show that it is alive.
        if (operation == (int)FramePhase.Input && sounds is not null) try { MeatVolumePrototype.MeatMusic.Hunt = MeatVolumePrototype.MeatStage.Home.StartsWith("hunt"); if (!collected) { collected = true; GC.Collect(); } long from = System.Diagnostics.Stopwatch.GetTimestamp(); while (System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds < 120) if (!sounds.MoveNext()) { sounds = null; Console.WriteLine($"sounds {MeatVolumePrototype.MeatSound.PcmBytes / 1048576f:F1} MB"); break; } return (int)FrameFact.Preparing; } catch (Exception e) { sounds = null; Console.WriteLine(e); return (int)FrameFact.Preparing; }
        try
        {
            var phase = (FramePhase)operation;
            if (phase == FramePhase.Restart)
            {
                Task.Catch();
                WebHud.Begin();
                Start(MeatProgram.Next is { } next ? next.Split(' ') : MeatVolumePrototype.MeatStage.Home.Split(' '));
                WebHud.End();
                return 0;
            }
            if (phase == FramePhase.Input) WebHud.Begin();
            int result = MeatProgram.Execute!(phase, steps);
            if (phase == FramePhase.Simulate) { Task.Catch(); WebHud.End(); MeatVolumePrototype.MeatTissue.Ahead(2); }
            return result;
        }
        catch (Exception e) { Console.WriteLine("STOPPED " + e); return -1; }
    }
}
