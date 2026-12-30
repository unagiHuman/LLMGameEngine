using System.Runtime.CompilerServices;
using Engine.Gameplay;
using Engine.Js.Game;
using Engine.Js.Ios;
using Engine.Platform.Ios;
using Microsoft.JavaScript.NodeApi;

IosGameHost.Run(args, () => new Player());

/// <summary>The iPhone app of every js-three game made with the ios-arm64 pack: the page is data in js-game/.
/// engine release -Run starts it with --engine-check and waits for one PLAYER line.</summary>
internal sealed class Player : JsIosGame
{
    private readonly string? ticket = Argument("--engine-check");
    private int frames;

    private static string? Argument(string name)
    {
        string[] all = Foundation.NSProcessInfo.ProcessInfo.Arguments; int at = Array.IndexOf(all, name);
        return at > 0 && at + 1 < all.Length ? all[at + 1] : null;
    }

    protected override JsScreenGameOptions Options => base.Options with
    {
        Query = Argument("--query") ?? "",
        Game = new()
        {
            Setup = page => page.SetGlobal("showLicenses", JSValue.CreateFunction("showLicenses", _ =>
            {
                IosGameHost.ShowText("Licenses", File.ReadAllText(Path.Combine(IosGameHost.BundleDirectory, "THIRD-PARTY-NOTICES.txt")), "Close");
                return JSValue.Undefined;
            }))
        }
    };

    public override void Start()
    {
        try { base.Start(); }
        catch (Exception e) when (ticket != null) { Console.WriteLine($"PLAYER_FAILED {ticket} {e.Message.ReplaceLineEndings(" ")}"); throw; }
    }

    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        base.Frame(pointers, seconds);
        if (ticket == null || ++frames != 120) return;
        var size = Page!.RenderSize;
        Console.WriteLine($"PLAYER_OK {ticket} frames={frames} draws={Page.Draws} errors={Page.Errors} size={size.Width}x{size.Height} aot={!RuntimeFeature.IsDynamicCodeSupported}");
    }
}
