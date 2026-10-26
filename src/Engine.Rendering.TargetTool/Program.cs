using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.TargetTool;

internal static class Program
{
    private const string Usage = "render check --plan <authoring-plan.json> [--scene <scene.json>] --target <target> [--profile render-authoring-webgpu-v1] / render targets / render example|example-resources --output <new-json-file>";
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0 || args is ["--help"])
            { Console.WriteLine(Usage); return 0; }
            if (args is ["targets"])
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteStartArray("targets");
                    foreach (var target in RenderTargetSupport.Targets)
                        writer.WriteRawValue(RenderTargetSupportJson.Write(RenderTargetSupport.Check(new RenderTargetCheckRequest([]), target)));
                    writer.WriteEndArray(); writer.WriteEndObject();
                }
                Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return 0;
            }
            if (args.Length == 3 && args[0] is "example" or "example-resources" && args[1] == "--output")
            {
                string file = args[2];
                using var output = new FileStream(Path.GetFullPath(file), FileMode.CreateNew, FileAccess.Write);
                var bytes = Encoding.UTF8.GetBytes((args[0] == "example-resources" ? Showcase.CommonRendering.ResourceRecipe.Build() : Showcase.CommonRendering.Recipe.Build()).CanonicalJson + "\n");
                output.Write(bytes); Console.WriteLine(Path.GetFullPath(file)); return 0;
            }
            if (args[0] != "check") throw new ArgumentException(Usage);
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < args.Length; i += 2)
                if (i + 1 >= args.Length || args[i] is not ("--plan" or "--scene" or "--target" or "--profile") || !options.TryAdd(args[i], args[i + 1]))
                    throw new ArgumentException(Usage);
            if (!options.TryGetValue("--plan", out var planPath) || !options.TryGetValue("--target", out var selectedTarget))
                throw new ArgumentException(Usage);
            var plan = RenderAuthoringPlanJson.Load(Path.GetFullPath(planPath));
            var report = options.TryGetValue("--scene",out var scenePath)
                ? RenderSceneDocumentJson.Load(Path.GetFullPath(scenePath)).Check(plan,selectedTarget,options.GetValueOrDefault("--profile"))
                : RenderTargetSupport.Check(plan, selectedTarget, options.GetValueOrDefault("--profile"));
            Console.WriteLine(RenderTargetSupportJson.Write(report));
            return report.CanExecute ? 0 : 2;
        }
        catch (Exception error) when (error is IOException or ArgumentException or JsonException or RenderContractException or ShaderBuildException)
        {
            Console.WriteLine(RenderingAuthoringDiagnostics.Write(RenderingAuthoringDiagnostics.FromException(error,
                subject: "render-target-check")));
            return 1;
        }
    }
}
