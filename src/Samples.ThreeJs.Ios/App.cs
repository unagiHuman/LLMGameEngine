using Engine.Js.Game;
using Engine.Js.Ios;
using Engine.Platform.Ios;
using Microsoft.JavaScript.NodeApi;

namespace Samples.ThreeJs.Ios;

internal static class App
{
    private static void Main(string[] args)
    {
        string[] all = Foundation.NSProcessInfo.ProcessInfo.Arguments; int soak = Array.IndexOf(all, "--soak"), seconds = soak > 0 ? int.Parse(all[soak + 1]) : 0;
        IosGameHost.Run(args, () => seconds > 0 || all.Contains("--self-test") ? new FoxCheck(seconds) : new FoxForest());
    }
}

internal class FoxForest : JsIosGame
{
    protected override JsScreenGameOptions Options => base.Options with { Game = new() { Setup = page => page.SetGlobal("showLicenses", JSValue.CreateFunction("showLicenses", _ =>
    {
        IosGameHost.ShowText("ライセンス", File.ReadAllText(Path.Combine(IosGameHost.BundleDirectory, "THIRD-PARTY-NOTICES.txt")), "閉じる");
        return JSValue.Undefined;
    })) } };
}
