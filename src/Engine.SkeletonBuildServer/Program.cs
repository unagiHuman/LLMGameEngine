using System.Runtime.Loader;

namespace Engine.SkeletonBuildServer;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 1 || !Path.IsPathFullyQualified(args[0])) return 2;
        string sdk = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
        if (Path.GetFileName(sdk) != "10.0.401" || !File.Exists(Path.Combine(sdk, "MSBuild.dll"))) return 2;
        Environment.SetEnvironmentVariable("MSBuildSDKsPath", Path.Combine(sdk, "Sdks"));
        Environment.SetEnvironmentVariable("MSBUILD_EXE_PATH", Path.Combine(sdk, "MSBuild.dll"));
        Environment.SetEnvironmentVariable("MSBuildExtensionsPath", sdk);
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            string path = Path.Combine(sdk, name.Name + ".dll");
            return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
        };
        return BuildServer.Run();
    }
}
