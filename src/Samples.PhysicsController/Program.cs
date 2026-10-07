using System.Globalization;

namespace Samples.PhysicsController;

internal static class Program
{
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture; CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
        try
        {
            if(args.Contains("--development-runner",StringComparer.Ordinal)) return DevelopmentProgram.Run(args);
            if(args.Contains("--benchmark-physics-scale",StringComparer.Ordinal))return PhysicsScaleBenchmark.Run(args);
            if(args.Any(a=>a is "--verify-physics-scale" or "--resume-physics-scale"))return PhysicsScaleChecks.Run(args);
            if(args.Contains("--verify-query-usability",StringComparer.Ordinal))return QueryUsabilityVerification.Run(args);
            if(args.Any(a=>a is "--verify-convex-hull" or "--resume-convex-hull"))return ConvexHullVerification.Run(args);
            if(args.Any(a=>a is "--verify-hull-controller" or "--resume-hull-controller"))return HullControllerVerification.Run(args);
            if(args.Any(a=>a is "--verify-joint-types" or "--resume-joint-types"))return JointTypesVerification.Run(args);
            if(args.Any(a=>a is "--verify-materials" or "--resume-materials"))return MaterialVerification.Run(args);
            if(args.Any(a=>a is "--verify-coupled" or "--resume-coupled"))return ControllerCoupledChecks.Run(args);
            if(args.Any(a=>a is "--verify-routes" or "--resume-routes"))return ControllerRouteChecks.Run(args);
            if(args.Any(a=>a is "--verify-integrated" or "--verify-integrated-side" or "--resume-integrated"))return ControllerIntegratedChecks.Run(args);
            if(args.Any(a=>a is "--verify-locomotion" or "--resume-locomotion"))return ControllerLocomotionChecks.Run(args);
            if(args.Any(a=>a is "--verify-scene-editing" or "--resume-scene-editing"))return ControllerSceneEditChecks.Run(args);
            if(args.Any(a=>a is "--verify" or "--resume")) return ControllerProductionChecks.Run(args);
            Console.Error.WriteLine("Use --verify --output <new>, --resume <pending.game> --output <new>, or --development-runner --game-profile dynamic16|joint18|yaw17 [--stabilized true|false]."); return 1;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
