using System.Text.Json;
using Engine.Course;

namespace Engine.Cli;

internal static class CourseCli
{
    internal static int Run(string[] args)
    {
        if (args is ["--help"]) { Console.WriteLine("{\"event\":\"engine.course.help\",\"usage\":\"course inspect --scene; patch --scene --patch; run --scene --input --output; test --scenario --output; restore --scene --original --expectedRevision --expectedSourceSha256\"}"); return 0; }
        if (args.Length < 1 || (args.Length - 1) % 2 != 0) return Usage();
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += 2)
            if (!options.TryAdd(args[index], args[index + 1])) return Usage();
        bool Exact(params string[] keys) => options.Count == keys.Length && keys.All(options.ContainsKey);
        try
        {
            switch (args[0])
            {
                case "inspect" when Exact("--scene"): return Command(CourseCommands.Inspect(options["--scene"]));
                case "patch" when Exact("--scene", "--patch"):
                    return Command(CourseCommands.Patch(options["--scene"], CourseCommands.ReadText(options["--patch"], CourseSchema.MaximumPatchBytes)));
                case "restore" when Exact("--scene", "--original", "--expectedRevision", "--expectedSourceSha256"):
                    return Command(CourseCommands.Restore(options["--scene"], CourseCommands.ReadBytes(options["--original"], CourseSchema.MaximumSourceBytes), options["--expectedRevision"], options["--expectedSourceSha256"]));
                case "run" when Exact("--scene", "--input", "--output"):
                {
                    var report = CourseScenario.Run(options["--scene"], options["--input"], options["--output"]);
                    Console.WriteLine(JsonSerializer.Serialize(report, CourseReportJsonContext.Default.CourseRunReport));
                    foreach (var error in report.Diagnostics) Console.Error.WriteLine(error.Code + " " + error.Path);
                    return report.Success ? 0 : 1;
                }
                case "test" when Exact("--scenario", "--output"):
                {
                    var report = CourseScenario.Test(options["--scenario"], options["--output"]);
                    Console.WriteLine(JsonSerializer.Serialize(report, CourseReportJsonContext.Default.CourseScenarioReport));
                    if (report.Status != "passed") Console.Error.WriteLine(report.Failure ?? "Course checks failed.");
                    return report.Status == "passed" ? 0 : 1;
                }
                default: return Usage();
            }
        }
        catch (CourseValidationException error) { return Command(new() { Diagnostics = [new(error.Code, error.Path, error.Code)] }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        { return Command(new() { Diagnostics = [new("COURSE_COMMAND_FAILED", "", error.GetType().Name)] }); }
    }
    private static int Command(CourseCommandResult result)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, CourseReportJsonContext.Default.CourseCommandResult));
        foreach (var error in result.Diagnostics) Console.Error.WriteLine(error.Code + " " + error.Path);
        return result.Success ? 0 : 1;
    }
    private static int Usage()
    { Console.WriteLine("{\"event\":\"engine.course.command\",\"success\":false,\"status\":\"rejected\",\"code\":\"COURSE_USAGE\"}"); Console.Error.WriteLine("Use course --help; exact option/value pairs required."); return 2; }
}
