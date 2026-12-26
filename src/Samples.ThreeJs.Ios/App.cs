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
    // --query "?server=ws://192.168.1.5:8787": the page's location.search, for another page than the forest (run-probe.sh --query).
    private static string Query() { string[] all = Foundation.NSProcessInfo.ProcessInfo.Arguments; int at = Array.IndexOf(all, "--query"); return at > 0 && at + 1 < all.Length ? all[at + 1] : ""; }
    protected override JsScreenGameOptions Options => base.Options with { Query = Query(), Game = new() { Setup = page => page.SetGlobal("showLicenses", JSValue.CreateFunction("showLicenses", _ =>
    {
        IosGameHost.ShowText("ライセンス", File.ReadAllText(Path.Combine(IosGameHost.BundleDirectory, "THIRD-PARTY-NOTICES.txt")), "閉じる");
        return JSValue.Undefined;
    })) } };
}
