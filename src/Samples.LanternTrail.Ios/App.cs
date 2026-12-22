using Engine.Platform.Ios;

namespace Samples.LanternTrail.Ios;

internal static class App
{
    private static void Main(string[] args)
    {
        bool check = Foundation.NSProcessInfo.ProcessInfo.Arguments.Contains("--self-test");
        IosGameHost.Run(args, () => check ? new TrailCheck() : new TrailPhone());
    }
}
