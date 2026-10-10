using System.Globalization;

namespace Samples.PhysicsMutable;

internal static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        if(args.Contains("--contact-local-checks",StringComparer.Ordinal))return LargeContactLocalChecks.Run(args);
        if(args.Contains("--dynamics-divide-checks",StringComparer.Ordinal))return LargeDynamicsDivideChecks.Run(args);
        if(args.Contains("--friction-projection-checks",StringComparer.Ordinal))return LargeFrictionProjectionChecks.Run(args);
        if(args.Contains("--shape-pose-checks",StringComparer.Ordinal))return LargeShapePoseChecks.Run(args);
        if(args.Contains("--large-active-cost",StringComparer.Ordinal))return LargeMutableActiveCostChecks.Run(args);
        if(args.Contains("--large-mutable-trial",StringComparer.Ordinal))return LargeMutableTrialChecks.Run(args);
        if(args.Contains("--large-presentation-verify",StringComparer.Ordinal))return LargeMutableDisplayChecks.Run(args);
        if(args.Contains("--large-mutable-verify",StringComparer.Ordinal))return LargeMutableGameChecks.Run(args);
        if(args.Contains("--authoring-verify",StringComparer.Ordinal)||args.Contains("--authoring-resume",StringComparer.Ordinal))return AuthoringGameChecks.Run(args);
        if(args.Contains("--development-verify",StringComparer.Ordinal)||args.Contains("--development-resume",StringComparer.Ordinal))return DevelopmentChecks.Run(args);
        if(args.Contains("--development-runner",StringComparer.Ordinal))return DevelopmentProgram.Run(args);
        Console.Error.WriteLine("Use --development-verify --output <new>, --development-resume <devhost> --domain normal|legacy --output <new>, or --development-runner.");
        return 1;
    }
}
