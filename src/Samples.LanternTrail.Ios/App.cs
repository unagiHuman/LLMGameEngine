using Engine.Platform.Ios;

namespace Samples.LanternTrail.Ios;

internal static class App
{
    private static void Main(string[] args)
    {
        string[] all = Foundation.NSProcessInfo.ProcessInfo.Arguments; int soak = Array.IndexOf(all, "--soak");
        int seconds = soak > 0 ? int.Parse(all[soak + 1]) : 0; bool check = seconds > 0 || all.Contains("--self-test");
        IosGameHost.Run(args, () => check ? new TrailCheck(seconds, all.Contains("--brief"), !all.Contains("--one-frame")) : new TrailPhone());
    }
}
