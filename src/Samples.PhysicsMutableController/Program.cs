using System.Globalization;

namespace Samples.PhysicsMutableController;

internal static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
        if(args.Contains("--development-runner",StringComparer.Ordinal))return DevelopmentProgram.Run(args);
        if(args.Any(a=>a is "--verify" or "--resume128" or "--development-verify" or "--development-resume"))return ControllerGameChecks.Run(args);
        Console.Error.WriteLine("Use --verify --output <new> [--gpu --shaders <directory>], --resume128 <pending.devhost> --output <new>, or --development-runner.");return 1;
    }
}
