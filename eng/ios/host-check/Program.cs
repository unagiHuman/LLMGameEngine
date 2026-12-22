using Engine.Gameplay;
using Engine.Platform.Ios;

IosGameHost.Run(args, () => new HostCheck());

/// <summary>Prints every call of the host. A tap on the left half opens the licenses.</summary>
internal sealed class HostCheck : IosGame
{
    private int frames;
    private static void Print(string text) => Console.WriteLine("HOST " + text);
    public override void Start() => Print($"start {Screen.Width}x{Screen.Height} scale {Screen.Scale} safe {Screen.SafeArea}");
    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        if (++frames % 120 == 0) Print($"frame {frames}");
        foreach (var p in pointers)
        {
            Print($"frame {frames} {p.Pointer.Source} {p.Pointer.Device} {p.Kind} {p.Position.X:F0},{p.Position.Y:F0}");
            if (p.Kind == PointerEventKind.Up && p.Position.X < Screen.Width / 2)
                IosGameHost.ShowText("ライセンス", File.ReadAllText(Path.Combine(IosGameHost.BundleDirectory, "THIRD-PARTY-NOTICES.txt")), "閉じる");
        }
    }
    public override void Suspend() => Print($"suspend at {frames}");
    public override void Resume() => Print($"resume at {frames}");
    public override void Resized() => Print($"resized {Screen.Width}x{Screen.Height}");
    public override void MemoryLow() => Print("memory low");
    public override void Stop() => Print("stop");
}
