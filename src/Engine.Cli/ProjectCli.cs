using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.SdkGenerator;

namespace Engine.Cli;

internal sealed record EngineProject(int SchemaVersion, string Name, string ProjectFile, string EngineRoot, string TemplateId, string DefaultRuntime);
internal sealed record ProjectReply(string Event, bool Success, string Status, string? Name = null, string? Project = null,
    string? EngineRoot = null, string? Runtime = null, int? ProcessId = null, string? Session = null, string? Diagnostic = null, string[]? Help = null);
internal sealed record LaunchReceipt(int SchemaVersion, string Status, int? ProcessId, string? Project, string? Runtime,
    string? Output, string? ConsoleOutput, string? Message, string? ObservedAtUtc);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(EngineProject))]
[JsonSerializable(typeof(ProjectReply))]
[JsonSerializable(typeof(LaunchReceipt))]
internal partial class ProjectJson : JsonSerializerContext;

internal static partial class ProjectCli
{
    private const string DescriptorName = "engine-project.json";
    // Match DevelopmentPipelinePackage.Load, including Deferred DPV5 and compressed Color DPV6.
    private static bool IsOwnedPipelineHeader(ReadOnlySpan<byte> magic)
        => magic.SequenceEqual("DPV1"u8)||magic.SequenceEqual("DPV2"u8)||magic.SequenceEqual("DPV3"u8)
        ||magic.SequenceEqual("DPV4"u8)||magic.SequenceEqual("DPV5"u8)||magic.SequenceEqual("DPV6"u8)||magic.SequenceEqual("DPV7"u8);
    internal static int Run(string[] args)
    {
        string command = args.Length > 0 ? args[0] : "help";
        try
        {
            if (args.Length == 0 || args.Length == 1 && args[0] == "--help" || args.Length == 2 && args[1] == "--help")
                return Reply(new("engine.project.help", true, "supported", Help: [
                    "project create --name <CSharpName> --path <new-directory> [--template GravityGate|PhysicsWalk|PhysicsWalkDevelopment|PhysicsMutableDevelopment|PhysicsMutableControllerDevelopment|PhysicsControllerDevelopment|PhysicsLargeMutableDevelopment] [--engine-root <engine-directory>] [--runtime CoreCLR|NativeAOT]",
                    "project open --path <project-directory|engine-project.json|game.csproj> [--engine-root <engine-directory>] [--runtime CoreCLR|NativeAOT] [--pipeline <pipeline.dpv|pipeline.tpb>] [--pipeline-input-bytes <bytes>] [--water <water-recipe.json>] [--pipeline-reload <candidate.dpv>] [--probe-file <probe.spb>] [--visibility-file <visibility.spv>] [--probe-authoring <CSharp-manifest.json>] [--gpu-game-view] [--gpu-present-contexts 2|3] [--console] [--save <complete-save>] [--controller-profile dynamic16|joint18|yaw17|locomotion23|integrated24|route25|coupled26|material27|joint28 (omission inherits save profile)] [--stabilized true|false (Dynamic16/Joint18)] [--scene-editing true|false (Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true)] [--log-level play|test|detailed (SDK9/production)] [--history 1s|5s|10s|full (PHYCGM21/22/23/24/25/26/27/28/30)]",
                    "SDK10 project open options: [--game-profile large1000|large4000 (default large1000; omission inherits save)] [--large-recipe Burst|NaturalSleep] [--large-initial-count N (fresh scenes only)] [--workers 1..32 (default4)] [--log-level play|test|detailed (defaulttest)]. Old SDK7 remains independent.",
                    "project impact --root <directory> --index <index-directory> --id <symbol-id> [--pageSize <1..128>] [--cursor <cursor>]"
                ]));
            args=args.SelectMany(a=>a is "--gpu-game-view" or "--console"?new[]{a,"true"}:new[]{a}).ToArray();
            if (args.Length < 1 || (args.Length - 1) % 2 != 0) return Usage(command, "Use exact option/value pairs. See project --help.");
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < args.Length; i += 2)
                if (!options.TryAdd(args[i], args[i + 1])) return Usage(command, "Duplicate option: " + args[i]);
            string[] allowed = command == "create" ? ["--name", "--path", "--engine-root", "--runtime", "--template"] : ["--path", "--engine-root", "--runtime", "--pipeline", "--pipeline-input-bytes", "--water", "--pipeline-reload", "--probe-file", "--visibility-file", "--probe-authoring", "--gpu-game-view", "--gpu-present-contexts", "--save","--console","--controller-profile","--stabilized","--scene-editing","--log-level","--history","--game-profile","--large-recipe","--large-initial-count","--workers"];
            if (command is not ("create" or "open") || options.Keys.Except(allowed).Any() || !options.ContainsKey("--path") || command == "create" && !options.ContainsKey("--name"))
                return Usage(command, "Unknown command or incorrect option set. See project --help.");
            if (options.Values.Any(string.IsNullOrWhiteSpace)) return Usage(command, "Option values must not be empty.");
            string? runtime = options.GetValueOrDefault("--runtime");
            if (runtime is not (null or "CoreCLR" or "NativeAOT")) return Usage(command, "runtime must be CoreCLR or NativeAOT.");
            if(options.TryGetValue("--gpu-present-contexts",out var presentContexts)&&(presentContexts is not("2" or "3")||!options.ContainsKey("--gpu-game-view")))return Usage(command,"--gpu-present-contexts requires --gpu-game-view and a value of 2 or 3.");
            return command == "create" ? Create(options, runtime ?? "CoreCLR") : Open(options, runtime);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException or GameException or System.ComponentModel.Win32Exception)
        {
            string message = e is GameException game ? game.Code : e.Message;
            Console.Error.WriteLine(message);
            return Reply(new("engine.project." + command, false, "rejected", Diagnostic: message), 1);
        }
    }

    private static int Create(Dictionary<string, string> options, string runtime)
    {
        string root = EngineRoot(options.GetValueOrDefault("--engine-root"));
        string destination = Path.GetFullPath(options["--path"]);
        string name = options["--name"];
        string template=options.GetValueOrDefault("--template")??"GravityGate";
        if(template is not("GravityGate" or "PhysicsWalk" or "PhysicsWalkDevelopment" or "PhysicsMutableDevelopment" or "PhysicsMutableControllerDevelopment" or "PhysicsControllerDevelopment" or "PhysicsLargeMutableDevelopment"))throw new ArgumentException("Unsupported project template.");
        string device = name.Split('.')[0].ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL" || Enumerable.Range(1, 9).Any(n => device == "COM" + n || device == "LPT" + n))
            throw new ArgumentException("The project name is reserved by Windows.");
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("The project destination already exists. Use a new directory.");
        string parent = Path.GetDirectoryName(destination) ?? throw new ArgumentException("Use a project directory below a parent directory.");
        Directory.CreateDirectory(parent);
        string stage = Path.Combine(parent, ".engine-create-" + Guid.NewGuid().ToString("N"));
        try
        {
            Engine.Gameplay.SdkGenerator.Program.Generate(Path.Combine(root, template=="PhysicsLargeMutableDevelopment"?"assets/templates/physics-large-mutable-development":template=="PhysicsWalk"?"assets/templates/physics-walk":template=="PhysicsWalkDevelopment"?"assets/templates/physics-walk-development":template=="PhysicsMutableDevelopment"?"assets/templates/physics-mutable-development":template=="PhysicsMutableControllerDevelopment"?"assets/templates/physics-mutable-controller-development":template=="PhysicsControllerDevelopment"?"assets/templates/physics-controller-development":"assets/templates/gravity-gate-development"), root, name, stage);
            TemplateManifest sdk = ReadSdk(stage);
            var descriptor = new EngineProject(1, name, name + ".csproj", root, sdk.TemplateId, runtime);
            File.WriteAllText(Path.Combine(stage, DescriptorName), JsonSerializer.Serialize(descriptor, ProjectJson.Default.EngineProject) + "\n", DevelopmentUtf8);
            File.WriteAllText(Path.Combine(stage, ".gitignore"), "bin/\nobj/\n.engine/\n", DevelopmentUtf8);
            // A sibling staging directory keeps a failed generation out of the destination.
            // Directory.Move also rejects a destination created concurrently.
            Directory.Move(stage, destination);
            return Reply(new("engine.project.create", true, "created", name, Path.Combine(destination, name + ".csproj"), root, runtime));
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static void ValidateConsoleArchive(string path, long? inputBytes)
    {
        using var stream=File.OpenRead(path); Span<byte> magic=stackalloc byte[4];
        if(stream.Length<12)throw new ArgumentException("DEV_PIPELINE_SIZE");stream.ReadExactly(magic);
        bool modern=magic.SequenceEqual("DPV7"u8)||magic.SequenceEqual("TPB3"u8);
        long limit=modern?inputBytes??throw new ArgumentException("DEV_PIPELINE_BUDGET_REQUIRED: --pipeline-input-bytesで読込予算(byte)を指定してください。"):524288;
        if(stream.Length>limit)throw new ArgumentException($"DEV_PIPELINE_SIZE: 必要量={stream.Length} byte、読込予算={limit} byte");
    }
    private static int Open(Dictionary<string, string> options, string? runtime)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Project open currently supports Windows x64 development Console.");
        string? pipeline=options.TryGetValue("--pipeline",out var pipelineOption)?Path.GetFullPath(pipelineOption):null;
        long? inputBytes=null;
        if(options.TryGetValue("--pipeline-input-bytes",out var budgetText))
        {
            if(!long.TryParse(budgetText,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out long value)
                ||value is <80 or >int.MaxValue)throw new ArgumentException("DEV_PIPELINE_BUDGET_POLICY: 80〜2147483647の整数byteを指定してください。");
            inputBytes=value;
        }
        if(inputBytes is not null&&pipeline is null)throw new ArgumentException("--pipeline-input-bytesには--pipelineが必要です。");
        int probePipeline=0;
        if(pipeline is not null)
        {
            ValidateConsoleArchive(pipeline,inputBytes);
            var file=new FileInfo(pipeline);if(!file.Exists||file.Length <12)throw new ArgumentException("Use a bounded owned DPV1 through DPV6, TPB1 or TPB2 Pipeline.");
            using var stream=File.OpenRead(pipeline);Span<byte> magic=stackalloc byte[4];stream.ReadExactly(magic);probePipeline=magic.SequenceEqual("TPB2"u8)||magic.SequenceEqual("TPB3"u8)?2:magic.SequenceEqual("TPB1"u8)?1:0;
            if(magic.SequenceEqual("TPB3"u8))
            {
                Span<byte> contract=stackalloc byte[4];stream.Position=12;stream.ReadExactly(contract);
                probePipeline=checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(contract));
                if(probePipeline is not(1 or 2))throw new ArgumentException("PROBE_PIPELINE_VERSION");
            }
            if(probePipeline==0&&!IsOwnedPipelineHeader(magic)||probePipeline!=0&&file.Length<48)throw new ArgumentException("Use an owned DPV1 through DPV6, TPB1 or TPB2 Pipeline.");
        }
        string? water=options.TryGetValue("--water",out var waterOption)?Path.GetFullPath(waterOption):null;
        string? pipelineReload=options.TryGetValue("--pipeline-reload",out var reloadOption)?Path.GetFullPath(reloadOption):null;
        if(water is not null)
        {
            if(pipeline is null||probePipeline!=0||!options.ContainsKey("--gpu-game-view"))throw new ArgumentException("--water requires an owned DPV --pipeline and --gpu-game-view.");
            var file=new FileInfo(water);if(!file.Exists||file.Length is <=0 or >8192)throw new ArgumentException("Use a bounded existing water recipe JSON.");
        }
        if(pipelineReload is not null)
        {
            if(pipeline is null||!options.ContainsKey("--gpu-game-view"))throw new ArgumentException("--pipeline-reload requires --pipeline and --gpu-game-view.");
            ValidateConsoleArchive(pipelineReload,inputBytes);
            var file=new FileInfo(pipelineReload);if(!file.Exists||file.Length <12)throw new ArgumentException("Use a bounded existing owned DPV reload candidate.");
            using var stream=File.OpenRead(pipelineReload);Span<byte> magic=stackalloc byte[4];stream.ReadExactly(magic);
            if(!IsOwnedPipelineHeader(magic)&&!magic.SequenceEqual("TPB3"u8))throw new ArgumentException("所有DPVまたは明示予算付きTPB3のReload候補を指定してください。");
        }
        string? probeFile=options.TryGetValue("--probe-file",out var probeOption)?Path.GetFullPath(probeOption):null;
        string? visibilityFile=options.TryGetValue("--visibility-file",out var visibilityOption)?Path.GetFullPath(visibilityOption):null;
        string? probeAuthoring=options.TryGetValue("--probe-authoring",out var authorOption)?Path.GetFullPath(authorOption):null;
        if(probeAuthoring is not null&&(probePipeline!=2||!options.ContainsKey("--gpu-game-view")))throw new ArgumentException("--probe-authoring requires a TPB2 --pipeline and --gpu-game-view.");
        if(probeFile is not null)
        {
            if(probePipeline==0||!options.ContainsKey("--gpu-game-view"))throw new ArgumentException("--probe-file requires a TPB1/TPB2 --pipeline and --gpu-game-view.");
            if((probePipeline==2)!=(visibilityFile is not null))throw new ArgumentException("TPB2 Probe updates require --visibility-file; TPB1 Probe updates do not accept it.");
        }
        if(visibilityFile is not null&&probeFile is null)throw new ArgumentException("--visibility-file requires --probe-file, a TPB2 --pipeline and --gpu-game-view.");
        string path = Path.GetFullPath(options["--path"]);
        string directory = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
        if (!Directory.Exists(directory) || !Directory.Exists(path) && !File.Exists(path)) throw new IOException("The selected project does not exist.");
        string? selectedProject = File.Exists(path) && Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase) ? path : null;
        if (File.Exists(path) && selectedProject is null && Path.GetFileName(path) != DescriptorName)
            throw new ArgumentException("Select a project directory, engine-project.json, or .csproj.");
        EngineProject? descriptor = null;
        string descriptorPath = Path.Combine(directory, DescriptorName);
        if (File.Exists(descriptorPath))
        {
            byte[] bytes = File.ReadAllBytes(descriptorPath); using var strict = GameFormat.ParseStrict(bytes);
            descriptor = JsonSerializer.Deserialize(bytes, ProjectJson.Default.EngineProject) ?? throw new JsonException("Missing project descriptor.");
            if (descriptor.SchemaVersion != 1 || string.IsNullOrWhiteSpace(descriptor.Name) || string.IsNullOrWhiteSpace(descriptor.EngineRoot) || string.IsNullOrWhiteSpace(descriptor.TemplateId) || descriptor.DefaultRuntime is not ("CoreCLR" or "NativeAOT") ||
                string.IsNullOrWhiteSpace(descriptor.ProjectFile) || Path.GetFileName(descriptor.ProjectFile) != descriptor.ProjectFile || !descriptor.ProjectFile.EndsWith(".csproj", StringComparison.Ordinal))
                throw new JsonException("Unsupported or invalid engine-project.json.");
            string declared = Path.Combine(directory, descriptor.ProjectFile);
            if (selectedProject is not null && !selectedProject.Equals(declared, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The selected .csproj differs from engine-project.json.");
            selectedProject = declared;
        }
        string manifestPath = Path.Combine(directory, "game-sdk-manifest.json");
        TemplateManifest? sdk = File.Exists(manifestPath) ? ReadSdk(directory) : null;
        string root = EngineRoot(options.GetValueOrDefault("--engine-root") ?? descriptor?.EngineRoot ?? sdk?.EngineRoot);
        if (descriptor is not null && !Path.TrimEndingDirectorySeparator(Path.GetFullPath(descriptor.EngineRoot)).Equals(root, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The project descriptor references a different engine checkout.");
        bool mutableSample=selectedProject?.Equals(Path.Combine(root,"src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        bool productionSample=selectedProject?.Equals(Path.Combine(root,"src","Samples.PhysicsController","Samples.PhysicsController.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        bool controllerSample=selectedProject?.Equals(Path.Combine(root,"src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        if(sdk?.SchemaVersion==10||mutableSample&&options.GetValueOrDefault("--game-profile") is "large1000" or "large4000")
            return OpenLargePhysicsDevelopment(options,descriptor,sdk,root,directory,selectedProject,runtime);
        if(options.Keys.Intersect(new[]{"--game-profile","--large-recipe","--large-initial-count","--workers"}).Any())
            throw new ArgumentException("Large Game options require SDK10 or an explicit large Sample game profile; old SDK7 is unchanged.");
        if(sdk?.SchemaVersion is 4 or 5 or 6 or 7 or 8 or 9||mutableSample||controllerSample||productionSample||options.ContainsKey("--console")&&selectedProject?.Equals(Path.Combine(root,"src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj"),StringComparison.OrdinalIgnoreCase)==true)
            return OpenPhysicsDevelopment(options,descriptor,sdk,root,directory,selectedProject,runtime);
        if(options.ContainsKey("--console"))throw new ArgumentException("--console requires a physics development sample or SDK v4 through v9.");
        if(options.ContainsKey("--controller-profile")||options.ContainsKey("--stabilized"))throw new ArgumentException("Controller options require SDK9 or Samples.PhysicsController.");
        if(options.ContainsKey("--log-level"))throw new ArgumentException("--log-level requires SDK9 or Samples.PhysicsController.");
        if(options.ContainsKey("--history"))throw new ArgumentException("--history requires PHYCGM21 SDK9 or Samples.PhysicsController.");
        if(options.ContainsKey("--scene-editing"))throw new ArgumentException("--scene-editing requires PHYCGM22-capable SDK9 or Samples.PhysicsController.");
        if(sdk?.SchemaVersion==3||selectedProject?.Equals(Path.Combine(root,"src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj"),StringComparison.OrdinalIgnoreCase)==true)
            return OpenPhysics(options,descriptor,sdk,root,directory,selectedProject,runtime);
        if(options.ContainsKey("--save"))throw new ArgumentException("--save is supported by PhysicsWalk only.");
        string sample = Path.Combine(root, "src", "Samples.GravityGate", "Samples.GravityGate.csproj");
        bool isSample = selectedProject is not null && selectedProject.Equals(sample, StringComparison.OrdinalIgnoreCase);
        if (!isSample)
        {
            if (sdk is null || sdk.SchemaVersion != 2 || string.IsNullOrWhiteSpace(sdk.GameName)) throw new ArgumentException("Open requires a generated SDK v2 development project or the Gravity Gate sample .csproj.");
            string sdkProject = Path.Combine(directory, sdk.GameName + ".csproj");
            if (Path.GetFileName(sdk.GameName) != sdk.GameName || selectedProject is not null && !selectedProject.Equals(sdkProject, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Project identity differs from the SDK manifest.");
            selectedProject = sdkProject;
            if (descriptor is not null && (descriptor.Name != sdk.GameName || descriptor.TemplateId != sdk.TemplateId)) throw new JsonException("Project descriptor differs from the SDK manifest.");
            if (!Path.TrimEndingDirectorySeparator(Path.GetFullPath(sdk.EngineRoot)).Equals(root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("This project references a different engine checkout. Open with its recorded engine root.");
        }
        if (selectedProject is null || !File.Exists(selectedProject)) throw new IOException("The project .csproj is missing.");
        runtime ??= descriptor?.DefaultRuntime ?? "CoreCLR";
        if(water is not null&&(!isSample||runtime!="CoreCLR"))throw new ArgumentException("--water currently supports the CoreCLR Gravity Gate Sample only.");
        string session = Path.Combine(root, "artifacts/development-console/project-open-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N")[..8]);
        // The script owns the session directory; launcher logs live alongside it.
        Directory.CreateDirectory(Path.GetDirectoryName(session)!);
        string receiptPath = session + ".launch.json";
        // Shell activation does not inherit the caller's anonymous pipe handles.
        // Hidden applies to the helper's terminal; the Console shows its own HWND.
        var info = new ProcessStartInfo("pwsh") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = root };
        foreach (string arg in new[] { "-NoProfile", "-File", Path.Combine(root, "eng/launch-project.ps1"), "-Game", isSample ? "Sample" : "SdkV2", "-Runtime", runtime, "-OutputDirectory", session, "-LaunchReceipt", receiptPath }) info.ArgumentList.Add(arg);
        if (!isSample) { info.ArgumentList.Add("-SdkProject"); info.ArgumentList.Add(selectedProject); }
        if(pipeline is not null){info.ArgumentList.Add("-Pipeline");info.ArgumentList.Add(pipeline);}
        if(inputBytes is {} n){info.ArgumentList.Add("-PipelineInputBytes");info.ArgumentList.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));}
        if(water is not null){info.ArgumentList.Add("-WaterConfiguration");info.ArgumentList.Add(water);}
        if(pipelineReload is not null){info.ArgumentList.Add("-PipelineReload");info.ArgumentList.Add(pipelineReload);}
        if(probeFile is not null){info.ArgumentList.Add("-ProbeFile");info.ArgumentList.Add(probeFile);}
        if(visibilityFile is not null){info.ArgumentList.Add("-VisibilityFile");info.ArgumentList.Add(visibilityFile);}
        if(probeAuthoring is not null){info.ArgumentList.Add("-ProbeAuthoring");info.ArgumentList.Add(probeAuthoring);}
        if(options.ContainsKey("--gpu-game-view"))info.ArgumentList.Add("-GpuGameView");
        if(options.TryGetValue("--gpu-present-contexts",out var presentContexts)){info.ArgumentList.Add("-GpuPresentContexts");info.ArgumentList.Add(presentContexts);}
        using var launcher = Process.Start(info) ?? throw new InvalidOperationException("Cannot start the project launcher.");
        // The detached script owns logging and waits for the Console to close.
        var timer = Stopwatch.StartNew(); LaunchReceipt? receipt = null;
        Console.Error.WriteLine("Preparing and opening the development Console. Session: " + session);
        while (timer.Elapsed < TimeSpan.FromMinutes(15))
        {
            if (File.Exists(receiptPath))
            {
                receipt = JsonSerializer.Deserialize(File.ReadAllText(receiptPath), ProjectJson.Default.LaunchReceipt) ?? throw new JsonException("Invalid launch receipt.");
                if (receipt.Status == "failed") throw new InvalidOperationException(receipt.Message ?? "Project preparation failed. See " + session);
                if (receipt.Status == "started" && receipt.ProcessId is > 0)
                {
                    using var console = Process.GetProcessById(receipt.ProcessId.Value);
                    string ready = Path.Combine(session, "console-session", "connection-0001", "ready-observation.json");
                    if (!console.HasExited && console.MainWindowHandle != IntPtr.Zero && File.Exists(ready))
                        return Reply(new("engine.project.open", true, "opened", descriptor?.Name ?? sdk?.GameName ?? "GravityGate", selectedProject, root, runtime, console.Id, session));
                }
            }
            if (launcher.HasExited)
            {
                throw new InvalidOperationException("Project launcher exited before the Console was ready. See " + session + ".launcher.log");
            }
            Thread.Sleep(100);
        }
        launcher.Kill(true);
        throw new InvalidOperationException("Project preparation timed out. See " + session);
    }

    private static readonly System.Text.UTF8Encoding DevelopmentUtf8 = new(false);
    private static int OpenPhysicsDevelopment(Dictionary<string,string> options,EngineProject? descriptor,TemplateManifest? sdk,string root,string directory,string? project,string? runtime)
    {
        if(options.ContainsKey("--pipeline")||options.ContainsKey("--water")||options.ContainsKey("--pipeline-reload")||options.ContainsKey("--probe-file")||options.ContainsKey("--visibility-file")||options.ContainsKey("--probe-authoring")||options.ContainsKey("--gpu-game-view")||options.ContainsKey("--gpu-present-contexts"))throw new ArgumentException("Physics ECS Console uses the game-authored readback presentation; GPU Present contexts are unsupported.");
        bool mutable=sdk?.SchemaVersion is 5 or 6 or 7||project?.Equals(Path.Combine(root,"src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        bool production=sdk?.SchemaVersion==9||project?.Equals(Path.Combine(root,"src","Samples.PhysicsController","Samples.PhysicsController.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        bool hullSdk=sdk?.SchemaVersion==9&&sdk.TemplateId=="physics-controller-development-v1"&&sdk.Serializer=="DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28+PHYCGM30"&&sdk.SaveMigration=="version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-version30-hull-strict-no-profile-or-layout-migration";
        string selectedController=options.GetValueOrDefault("--controller-profile")??"dynamic16",selectedMode=options.GetValueOrDefault("--stabilized")??"false";
        if(production&&(selectedController is not("dynamic16" or "joint18" or "yaw17" or "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")||selectedMode is not("true" or "false")||(selectedController is "yaw17" or "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")&&selectedMode=="true")||!production&&(options.ContainsKey("--controller-profile")||options.ContainsKey("--stabilized")))throw new ArgumentException("Use Dynamic16/Joint18 for stabilization; Controller options require SDK9.");
        if(selectedController=="locomotion23"&&sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28"))throw new ArgumentException("Locomotion23 requires PHYCGM23-capable SDK9 or Samples.PhysicsController.");
        if(selectedController=="integrated24"&&sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28"))throw new ArgumentException("Integrated24 requires PHYCGM24-capable SDK9 or Samples.PhysicsController.");
        if(selectedController=="route25"&&sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28"))throw new ArgumentException("Route25 requires PHYCGM25-capable SDK9 or Samples.PhysicsController.");
        if(selectedController=="coupled26"&&sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28"))throw new ArgumentException("Coupled26 requires PHYCGM26-capable SDK9 or Samples.PhysicsController.");
        if(selectedController=="material27"&&sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28"))throw new ArgumentException("Material27 requires PHYCGM27-capable SDK9 or Samples.PhysicsController.");
        if(selectedController=="joint28"&&sdk is not null&&!hullSdk&&sdk.Serializer!="DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28")throw new ArgumentException("Joint28 requires PHYCGM28-capable SDK9 or Samples.PhysicsController.");
        if(!production&&options.ContainsKey("--log-level"))throw new ArgumentException("--log-level requires SDK9 or Samples.PhysicsController.");
        string? history=options.GetValueOrDefault("--history");
        if(history is not null&&(!production||history is not("1s" or "5s" or "10s" or "full")||sdk?.Serializer=="DEVHOST1/PHYCGM20"))throw new ArgumentException("--history requires PHYCGM21 SDK9 or Samples.PhysicsController and exact 1s|5s|10s|full.");
        string? sceneEditing=options.GetValueOrDefault("--scene-editing");
        if(sceneEditing is not null&&(!production||sceneEditing is not("true" or "false")||sceneEditing=="true"&&selectedController=="yaw17"||(selectedController is "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")&&sceneEditing=="false"||sdk is not null&&!hullSdk&&sdk.Serializer is not("DEVHOST1/PHYCGM21+PHYCGM22" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27" or "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28")))throw new ArgumentException("--scene-editing requires PHYCGM22/23/24/25/26/27/28-capable SDK9 or Samples.PhysicsController and exact true|false; editable Yaw17 is unsupported and Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true.");
        string selectedLogLevel=options.GetValueOrDefault("--log-level")??"test";
        if(production&&selectedLogLevel is not("play" or "test" or "detailed"))throw new ArgumentException("DEVELOPMENT_LOG_LEVEL");
        bool controller=sdk?.SchemaVersion==8||project?.Equals(Path.Combine(root,"src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj"),StringComparison.OrdinalIgnoreCase)==true;
        if(sdk is not null)
        {
            bool validVersion = (sdk.SchemaVersion, sdk.TemplateId, sdk.Serializer) is
                (4, "physics-walk-v2", "DEVHOST1/PWECDEV1") or
                (5, "physics-mutable-v1", "DEVHOST1/MUTGAME1/RIGSES12") or
                (6, "physics-mutable-v2", "DEVHOST1/MUTGAME2/RIGSES13") or
                (7, "physics-mutable-v3", "DEVHOST1/MUTGAME3/RIGSES14") or
                (8, "physics-mutable-controller-v1", "DEVHOST1/MUTCGM01") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM20") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28") or
                (9, "physics-controller-development-v1", "DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28+PHYCGM30");
            if(!validVersion||Path.GetFileName(sdk.GameName)!=sdk.GameName||!Path.TrimEndingDirectorySeparator(Path.GetFullPath(sdk.EngineRoot)).Equals(root,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Invalid physics development SDK.");
            if(sdk.SchemaVersion==7&&(sdk.SaveMigration!="version3-strict-legacy-v1-v2-no-layout-migration"||sdk.Factory!="Generated."+sdk.GameName+".PhysicsMutableGame"))throw new ArgumentException("Invalid SDK7 authoring factory contract.");
            if(sdk.SchemaVersion==8&&(sdk.SaveMigration!="version1-strict-no-layout-migration"||sdk.Factory!="Generated."+sdk.GameName+".PhysicsMutableControllerGame"))throw new ArgumentException("Invalid SDK8 controller factory contract.");
            if(sdk.SchemaVersion==9&&((sdk.Serializer,sdk.SaveMigration) is not(("DEVHOST1/PHYCGM20","version20-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21","version21-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22","version21-fixed-version22-editable-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23","version21-fixed-version22-editable-version23-locomotion-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24","version21-fixed-version22-editable-version23-locomotion-version24-integrated-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-strict-no-profile-or-layout-migration") or ("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28+PHYCGM30","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-version30-hull-strict-no-profile-or-layout-migration"))||sdk.Factory!="Generated."+sdk.GameName+".PhysicsControllerGame"))throw new ArgumentException("Invalid SDK9 controller factory contract.");
            string expected=Path.Combine(directory,sdk.GameName+".csproj");if(project is not null&&!project.Equals(expected,StringComparison.OrdinalIgnoreCase)||descriptor is not null&&(descriptor.Name!=sdk.GameName||descriptor.TemplateId!=sdk.TemplateId))throw new ArgumentException("Physics development project identity.");project=expected;
        }
        if(project is null||!File.Exists(project))throw new IOException("Physics development project missing.");runtime??=descriptor?.DefaultRuntime??"CoreCLR";
        string session=Path.Combine(root,(production?"artifacts/physics-controller-production/project-open-":controller?"artifacts/physics-controller-dev/project-open-":mutable?"artifacts/physics-mutable-dev/project-open-":"artifacts/physics-ecs-dev/project-open-")+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(Path.GetDirectoryName(session)!);string receipt=session+".launch.json";
        var start=new ProcessStartInfo("pwsh"){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=root};
        foreach(string a in new[]{"-NoProfile","-File",Path.Combine(root,"eng/launch-physics-console.ps1"),"-Runtime",runtime,"-ProjectPath",project,"-OutputDirectory",session,"-LaunchReceipt",receipt})start.ArgumentList.Add(a);
        if(!production||options.ContainsKey("--controller-profile")){start.ArgumentList.Add("-Profile");start.ArgumentList.Add(production?selectedController:controller?"controller":mutable?"mutable":"walk");}
        if(production){if(options.ContainsKey("--stabilized")){start.ArgumentList.Add("-Stabilized");start.ArgumentList.Add(selectedMode);}start.ArgumentList.Add("-LogLevel");start.ArgumentList.Add(selectedLogLevel);}
        if(history is not null){start.ArgumentList.Add("-History");start.ArgumentList.Add(history);}
        if(sceneEditing is not null){start.ArgumentList.Add("-SceneEditing");start.ArgumentList.Add(sceneEditing);}
        if(options.TryGetValue("--save",out string? save)){string path=Path.GetFullPath(save);if(!File.Exists(path)||new FileInfo(path).Length>64*1024*1024)throw new ArgumentException("Use a bounded DEVHOST1 save.");start.ArgumentList.Add("-SavePath");start.ArgumentList.Add(path);}
        using var launcher=Process.Start(start)!;var timer=Stopwatch.StartNew();while(timer.Elapsed<TimeSpan.FromMinutes(15))
        {
            if(File.Exists(receipt))
            {using var json=JsonDocument.Parse(File.ReadAllBytes(receipt));var r=json.RootElement;if(r.GetProperty("status").GetString()=="failed")throw new InvalidOperationException(r.GetProperty("message").GetString());if(r.GetProperty("status").GetString()=="started"){using var console=Process.GetProcessById(r.GetProperty("processId").GetInt32());if(!console.HasExited&&console.MainWindowHandle!=0)return Reply(new("engine.project.open",true,"opened",descriptor?.Name??sdk?.GameName??(production?"PhysicsController":controller?"PhysicsMutableController":mutable?"PhysicsMutable":"PhysicsWalk"),project,root,runtime,console.Id,session));}}
            if(launcher.HasExited)throw new InvalidOperationException("Physics Console launcher exited before readiness. "+session+".launcher.log");Thread.Sleep(100);
        }
        launcher.Kill(true);throw new InvalidOperationException("Physics Console preparation timed out.");
    }
    private static int OpenPhysics(Dictionary<string,string> options,EngineProject? descriptor,TemplateManifest? sdk,string root,string directory,string? project,string? runtime)
    {
        if(options.ContainsKey("--pipeline")||options.ContainsKey("--water")||options.ContainsKey("--pipeline-reload")||options.ContainsKey("--probe-file")||options.ContainsKey("--visibility-file")||options.ContainsKey("--probe-authoring")||options.ContainsKey("--gpu-game-view")||options.ContainsKey("--gpu-present-contexts"))throw new ArgumentException("PhysicsWalk opens its dedicated readback Window; pipeline / GPU Console options and Present contexts are unsupported.");
        if(sdk is not null)
        {
            if(sdk.SchemaVersion!=3||sdk.TemplateId!="physics-walk-v1"||string.IsNullOrWhiteSpace(sdk.GameName)||Path.GetFileName(sdk.GameName)!=sdk.GameName||!Path.TrimEndingDirectorySeparator(Path.GetFullPath(sdk.EngineRoot)).Equals(root,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Invalid PhysicsWalk SDK identity.");
            string expected=Path.Combine(directory,sdk.GameName+".csproj");if(project is not null&&!project.Equals(expected,StringComparison.OrdinalIgnoreCase)||descriptor is not null&&(descriptor.Name!=sdk.GameName||descriptor.TemplateId!=sdk.TemplateId))throw new ArgumentException("PhysicsWalk project identity differs from its manifest.");project=expected;
        }
        if(project is null||!File.Exists(project))throw new IOException("The PhysicsWalk project is missing.");
        runtime??=descriptor?.DefaultRuntime??"CoreCLR";
        string session=Path.Combine(root,"artifacts/physics-game/project-open-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(Path.GetDirectoryName(session)!);string receipt=session+".launch.json";
        var info=new ProcessStartInfo("pwsh"){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=root};
        foreach(string arg in new[]{"-NoProfile","-File",Path.Combine(root,"eng/launch-physics-game.ps1"),"-Runtime",runtime,"-ProjectPath",project,"-OutputDirectory",session,"-LaunchReceipt",receipt})info.ArgumentList.Add(arg);
        if(options.TryGetValue("--save",out var save)){string file=Path.GetFullPath(save);if(!File.Exists(file)||new FileInfo(file).Length>5*1024*1024)throw new ArgumentException("Use a bounded PhysicsWalk complete save.");info.ArgumentList.Add("-SavePath");info.ArgumentList.Add(file);}
        using var launcher=Process.Start(info)??throw new InvalidOperationException("Cannot start PhysicsWalk launcher.");var timer=Stopwatch.StartNew();
        while(timer.Elapsed<TimeSpan.FromMinutes(15))
        {
            if(File.Exists(receipt))
            {var state=JsonSerializer.Deserialize(File.ReadAllText(receipt),ProjectJson.Default.LaunchReceipt)??throw new JsonException("Invalid launch receipt.");if(state.Status=="failed")throw new InvalidOperationException(state.Message??"PhysicsWalk preparation failed.");if(state.Status=="started"&&state.ProcessId is >0){using var game=Process.GetProcessById(state.ProcessId.Value);if(!game.HasExited&&game.MainWindowHandle!=IntPtr.Zero)return Reply(new("engine.project.open",true,"opened",descriptor?.Name??sdk?.GameName??"PhysicsWalk",project,root,runtime,game.Id,session));}}
            if(launcher.HasExited)throw new InvalidOperationException("PhysicsWalk launcher exited before readiness. See "+session+".launcher.log");Thread.Sleep(100);
        }
        launcher.Kill(true);throw new InvalidOperationException("PhysicsWalk preparation timed out.");
    }
    private static TemplateManifest ReadSdk(string directory)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(directory, "game-sdk-manifest.json")); using var strict = GameFormat.ParseStrict(bytes);
        return JsonSerializer.Deserialize(bytes, SdkJson.Default.TemplateManifest) ?? throw new JsonException("Invalid SDK manifest.");
    }
    private static string EngineRoot(string? requested)
    {
        if (requested is not null)
        {
            string root = Path.GetFullPath(requested);
            if (!File.Exists(Path.Combine(root, "eng/open-development.ps1")) || !File.Exists(Path.Combine(root, "assets/templates/gravity-gate-development/sdk-template.json")))
                throw new ArgumentException("The engine root must name an LLMGameEngine source checkout.");
            return Path.TrimEndingDirectorySeparator(root);
        }
        for (DirectoryInfo? directory = new(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "eng/open-development.ps1"))) return EngineRoot(directory.FullName);
        throw new ArgumentException("Specify --engine-root <engine-checkout>.");
    }
    private static int Usage(string command, string diagnostic) { Console.Error.WriteLine(diagnostic); return Reply(new("engine.project." + command, false, "invalid-arguments", Diagnostic: diagnostic), 2); }
    private static int Reply(ProjectReply reply, int code = 0) { Console.WriteLine(JsonSerializer.Serialize(reply, ProjectJson.Default.ProjectReply)); return code; }
}
