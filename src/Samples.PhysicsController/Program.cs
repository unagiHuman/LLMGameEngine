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
            if(args.Contains("--verify-fixed-step-loop",StringComparer.Ordinal))return FixedStepLoopChecks.Run(args);
            if(args.Contains("--benchmark-cost",StringComparer.Ordinal))return RagdollCostChecks.Run(args);
            if(args.Contains("--verify-ragdoll-game",StringComparer.Ordinal))return RagdollGameChecks.Run(args);
            if(args.Any(a=>a is "--verify-ragdoll-mixed" or "--verify-ragdoll-mixed-converged" or "--verify-ragdoll-mixed-coupled"))return RagdollMixedChecks.Run(args);
            if(args.Contains("--verify-dense-numerics",StringComparer.Ordinal))return DenseNumericChecks.Run(args.SkipWhile(a=>a!="--output").Skip(1).First());
            if(args.Contains("--inspect-ragdoll",StringComparer.Ordinal))return RagdollInspection.Run(args);
            if(args.Any(a=>a is "--verify-ragdoll" or "--resume-ragdoll" or "--verify-ragdoll-skin" or "--verify-ragdoll-profile"))return RagdollVerification.Run(args);
            if(args.Contains("--verify-contact-preparation",StringComparer.Ordinal))
            {ContactSolverPreparationChecks.Run(args.SkipWhile(a=>a!="--output").Skip(1).First());return 0;}
            if(args.Contains("--verify-contact-broadphase",StringComparer.Ordinal))return ContactBroadphasePreparationChecks.Run(args);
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
