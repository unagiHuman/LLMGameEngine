namespace Engine.Simulation.Fast.Probe;

/// <summary>What SelfTests.cs needs of the desktop probe's Program.cs, whose timing command uses APIs iOS does not have.</summary>
internal static class Program
{
    internal static string Runtime() => System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "jit" : "nativeaot";
}
