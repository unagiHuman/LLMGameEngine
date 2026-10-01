using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Engine.Reload.Probe;

internal static partial class Program
{
    private const string SuiteVersion = "w3-coreclr-method-reload-v1";
    private const string ExpectedSdkVersion = "10.0.401";
    private const string TargetAssemblyName = "W3ReloadTarget";

    private static int Main(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("CoreCLR only: DOTNET_MODIFIABLE_ASSEMBLIES=debug dotnet Engine.Reload.Probe.dll --probe <new-output-directory> <40-digit-source-commit>");
            return 0;
        }
        if (args.Length != 3 || args[0] != "--probe" || !CommitPattern().IsMatch(args[2]))
        {
            Console.Error.WriteLine("W3RELOAD-ARGS: expected --probe <new-output-directory> <40-digit-source-commit>.");
            return 2;
        }

        string outputDirectory = Path.GetFullPath(args[1]);
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory))
        {
            Console.Error.WriteLine("W3RELOAD-OUTPUT: evidence directory must be new; existing evidence is never overwritten.");
            return 2;
        }

        Directory.CreateDirectory(outputDirectory);
        ReloadReport report = new()
        {
            SchemaVersion = 1,
            SuiteVersion = SuiteVersion,
            Status = "failed",
            SourceCommit = args[2].ToLowerInvariant(),
            TimestampUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ProcessId = Environment.ProcessId,
            Runtime = RuntimeInformation.FrameworkDescription,
            RuntimeVersion = Environment.Version.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            OperatingSystem = RuntimeInformation.OSDescription,
            MetadataUpdaterSupported = MetadataUpdater.IsSupported,
            ModifiableAssembliesSetting = Environment.GetEnvironmentVariable("DOTNET_MODIFIABLE_ASSEMBLIES"),
            CompilerSdkVersion = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "CompilerSdkVersion").Value!,
            Scope = "Windows x64 CoreCLR, one quiescent int-to-int static method body; host owns primitive state. This is a W3 feasibility probe, not the W21-W28 reload system.",
            NativeAot = "Code update is outside this probe; NativeAOT requires rebuild/restart. No NativeAOT update was executed.",
            Limitations = [
                "No active stack-frame or local-variable preservation, async/lambda/generic edits, component layout migration, ALC unload, file watching, long-run leak or reload latency certification.",
                "The probe's conservative shape policy classifies signature changes before delta emission. It does not claim to classify every runtime-supported or unsupported edit.",
                "Other CPUs and operating systems are unverified."
            ]
        };

        try
        {
            Require(OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64,
                "W3RELOAD-TARGET: this evidence suite is scoped to Windows x64.");
            Require(report.CompilerSdkVersion == ExpectedSdkVersion, "W3RELOAD-SDK: compiler SDK does not match the fixed SDK.");
            Require(MetadataUpdater.IsSupported,
                "W3RELOAD-DISABLED: metadata updates are unavailable. Launch CoreCLR with DOTNET_MODIFIABLE_ASSEMBLIES=debug before the process starts; restart is required.");
            RunProbe(report, outputDirectory);
            report.Status = "passed";
        }
        catch (Exception exception)
        {
            report.Errors.Add(exception.GetType().Name + ": " + exception.Message);
        }

        string json = JsonSerializer.Serialize(report, ReloadJsonContext.Default.ReloadReport);
        File.WriteAllText(Path.Combine(outputDirectory, "report.json"), json + "\n", new UTF8Encoding(false));
        Console.WriteLine(json);
        return report.Status == "passed" ? 0 : 1;
    }

    private static void RunProbe(ReloadReport report, string outputDirectory)
    {
        string[] fixtureNames = ["baseline", "body-update", "signature-change", "compile-error"];
        Dictionary<string, string> sources = [];
        foreach (string name in fixtureNames)
        {
            using Stream resource = typeof(Program).Assembly.GetManifestResourceStream(
                "Engine.Reload.Probe.Fixtures." + name + ".cs.txt")
                ?? throw new InvalidDataException("Missing embedded fixture: " + name);
            using MemoryStream copy = new();
            resource.CopyTo(copy);
            byte[] bytes = copy.ToArray();
            sources.Add(name, new UTF8Encoding(false, true).GetString(bytes));
            SaveArtifact(report, outputDirectory, name + ".cs", bytes, "embedded-source-fixture");
        }

        report.CompilerAssemblies.Add(DescribeAssembly(typeof(Compilation).Assembly));
        report.CompilerAssemblies.Add(DescribeAssembly(typeof(CSharpCompilation).Assembly));
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string[] referencePaths = [typeof(object).Assembly.Location, Path.Combine(runtimeDirectory, "System.Runtime.dll")];
        MetadataReference[] references = referencePaths.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        foreach (string path in referencePaths)
        {
            report.CompilationReferences.Add(new HashedArtifact(Path.GetFileName(path), Hash(File.ReadAllBytes(path)), new FileInfo(path).Length, "CoreCLR-runtime-compilation-reference"));
        }

        CSharpCompilation initial = Compile(sources["baseline"], "baseline.cs", references);
        CSharpCompilation updated = Compile(sources["body-update"], "body-update.cs", references);
        Require(!CompilationErrors(initial).Any() && !CompilationErrors(updated).Any(), "W3RELOAD-COMPILE: supported fixtures must compile.");
        using MemoryStream baselinePe = new();
        using MemoryStream baselinePdb = new();
        EmitResult initialResult = initial.Emit(baselinePe, baselinePdb,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: TargetAssemblyName + ".pdb"));
        Require(initialResult.Success, "W3RELOAD-BASELINE: " + string.Join("; ", initialResult.Diagnostics));
        byte[] peBytes = baselinePe.ToArray();
        byte[] pdbBytes = baselinePdb.ToArray();
        SaveArtifact(report, outputDirectory, TargetAssemblyName + ".dll", peBytes, "baseline-assembly");
        SaveArtifact(report, outputDirectory, TargetAssemblyName + ".pdb", pdbBytes, "baseline-portable-pdb");

        using MemoryStream loadPe = new(peBytes, writable: false);
        using MemoryStream loadPdb = new(pdbBytes, writable: false);
        Assembly loaded = AssemblyLoadContext.Default.LoadFromStream(loadPe, loadPdb);
        report.BaselineModuleVersionId = loaded.ManifestModule.ModuleVersionId.ToString();
        Func<int, int> step = loaded.GetType("ReloadTarget", throwOnError: true)!
            .GetMethod("Step", BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<Func<int, int>>();
        int state = 40;
        int tick = 0;
        Observe(report, step, ref state, ref tick, "baseline", expected: 41);
        Observe(report, step, ref state, ref tick, "baseline", expected: 42);

        using ModuleMetadata module = ModuleMetadata.CreateFromImage(peBytes);
        using MemoryStream peReadStream = new(peBytes, writable: false);
        using PEReader peReader = new(peReadStream);
        MetadataReader metadataReader = peReader.GetMetadataReader();
        EmitBaseline baseline = EmitBaseline.CreateInitialBaseline(initial, module,
            debugInformationProvider: _ => default,
            localSignatureProvider: handle => peReader.GetMethodBody(metadataReader.GetMethodDefinition(handle).RelativeVirtualAddress).LocalSignature,
            hasPortableDebugInformation: true);

        Require(ShapeDiagnostic(initial, updated) is null, "W3RELOAD-POLICY: method body update unexpectedly rejected.");
        IMethodSymbol oldMethod = initial.GetTypeByMetadataName("ReloadTarget")!.GetMembers("Step").OfType<IMethodSymbol>().Single();
        IMethodSymbol newMethod = updated.GetTypeByMetadataName("ReloadTarget")!.GetMembers("Step").OfType<IMethodSymbol>().Single();
        SemanticEdit edit = new(SemanticEditKind.Update, oldMethod, newMethod, syntaxMap: null, runtimeRudeEdit: null);
        using MemoryStream metadataDelta = new();
        using MemoryStream ilDelta = new();
        using MemoryStream pdbDelta = new();
        EmitDifferenceResult deltaResult = updated.EmitDifference(baseline, [edit], isAddedSymbol: _ => false,
            metadataStream: metadataDelta, ilStream: ilDelta, pdbStream: pdbDelta);
        Require(deltaResult.Success, "W3RELOAD-DELTA: " + string.Join("; ", deltaResult.Diagnostics));
        byte[] metadataBytes = metadataDelta.ToArray();
        byte[] ilBytes = ilDelta.ToArray();
        byte[] pdbDeltaBytes = pdbDelta.ToArray();
        Require(metadataBytes.Length > 0 && ilBytes.Length > 0 && pdbDeltaBytes.Length > 0, "W3RELOAD-DELTA: delta streams must be nonempty.");
        SaveArtifact(report, outputDirectory, "generation-1.metadata.bin", metadataBytes, "metadata-delta");
        SaveArtifact(report, outputDirectory, "generation-1.il.bin", ilBytes, "IL-delta");
        SaveArtifact(report, outputDirectory, "generation-1.pdb.bin", pdbDeltaBytes, "portable-PDB-delta");
        report.DeltaCompilerDiagnostics.AddRange(deltaResult.Diagnostics.Select(ToDiagnostic));
        report.ProcessIdBeforeApply = Environment.ProcessId;
        report.HostStateBeforeApply = state;
        MetadataUpdater.ApplyUpdate(loaded, metadataBytes, ilBytes, pdbDeltaBytes);
        report.ApplyUpdateCallCount++;
        report.ProcessIdAfterApply = Environment.ProcessId;
        report.HostStateAfterApplyBeforeNextTick = state;
        report.ModuleVersionIdAfterApply = loaded.ManifestModule.ModuleVersionId.ToString();
        Require(report.ProcessIdBeforeApply == report.ProcessIdAfterApply && report.HostStateBeforeApply == report.HostStateAfterApplyBeforeNextTick,
            "W3RELOAD-CONTINUITY: process or host state changed during apply.");
        Observe(report, step, ref state, ref tick, "method-body-updated", expected: 45);
        Observe(report, step, ref state, ref tick, "method-body-updated", expected: 48);

        CSharpCompilation signatureChange = Compile(sources["signature-change"], "signature-change.cs", references);
        Require(!CompilationErrors(signatureChange).Any(), "W3RELOAD-FIXTURE: signature-change source must compile as an independent rebuild.");
        ReloadDiagnostic rejectedSignature = ShapeDiagnostic(updated, signatureChange)
            ?? throw new InvalidOperationException("W3RELOAD-POLICY: signature change was not rejected.");
        report.RejectedEdits.Add(new RejectedEdit("signature-change", "rejected-before-delta-emission", false,
            "L4 migration or L5 rebuild/restart required; this probe has no migration implementation.", [rejectedSignature], state, state));
        Observe(report, step, ref state, ref tick, "after-rejected-signature-change", expected: 51);

        CSharpCompilation broken = Compile(sources["compile-error"], "compile-error.cs", references);
        ReloadDiagnostic[] compileErrors = CompilationErrors(broken).Select(ToDiagnostic).ToArray();
        Require(compileErrors.Length > 0, "W3RELOAD-FIXTURE: compile-error fixture unexpectedly compiled.");
        report.RejectedEdits.Add(new RejectedEdit("compile-error", "rejected-before-delta-emission", false,
            "Correct compilation errors and retry; existing updated method remains active.", compileErrors, state, state));
        Observe(report, step, ref state, ref tick, "after-rejected-compile-error", expected: 54);
        report.FinalHostState = state;
        report.Checks = 6;
        Require(report.ApplyUpdateCallCount == 1 && report.Observations.All(item => item.ProcessId == report.ProcessId),
            "W3RELOAD-CONTINUITY: exactly one update and one process are required.");
    }

    private static CSharpCompilation Compile(string source, string path, MetadataReference[] references)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(SourceText.From(source, Encoding.UTF8),
            new CSharpParseOptions(LanguageVersion.CSharp14), path);
        return CSharpCompilation.Create(TargetAssemblyName, [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug,
                checkOverflow: true, deterministic: true, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static IEnumerable<Diagnostic> CompilationErrors(CSharpCompilation compilation) =>
        compilation.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error);

    private static ReloadDiagnostic? ShapeDiagnostic(CSharpCompilation before, CSharpCompilation candidate)
    {
        // This W3 probe allows only a body/expression change to one fixed method. It is deliberately
        // smaller than .NET's full capability matrix; shape changes must never silently run old code.
        CompilationUnitSyntax oldRoot = (CompilationUnitSyntax)before.SyntaxTrees.Single().GetRoot();
        CompilationUnitSyntax newRoot = (CompilationUnitSyntax)candidate.SyntaxTrees.Single().GetRoot();
        MethodDeclarationSyntax[] oldMethods = oldRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        MethodDeclarationSyntax[] newMethods = newRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
        if (oldMethods.Length != 1 || newMethods.Length != 1)
        {
            return new ReloadDiagnostic("W3RELOAD001", "Error", "method-shape-policy",
                "Unsupported edit: this feasibility probe requires exactly one unchanged method declaration; rebuild/restart or explicit migration is required.");
        }
        MethodDeclarationSyntax oldShape = oldMethods[0].WithBody(null).WithExpressionBody(null).WithSemicolonToken(default);
        MethodDeclarationSyntax newShape = newMethods[0].WithBody(null).WithExpressionBody(null).WithSemicolonToken(default);
        CompilationUnitSyntax beforeShape = oldRoot.ReplaceNode(oldMethods[0], oldShape);
        CompilationUnitSyntax candidateShape = newRoot.ReplaceNode(newMethods[0], newShape);
        return SyntaxFactory.AreEquivalent(beforeShape, candidateShape) ? null
            : new ReloadDiagnostic("W3RELOAD001", "Error", "method-shape-policy",
                "Unsupported edit: declaration, method signature, attributes or containing layout changed. Only the fixed method body is supported by this W3 policy. Use L4 migration or L5 rebuild/restart.");
    }

    private static void Observe(ReloadReport report, Func<int, int> step, ref int state, ref int tick, string phase, int expected)
    {
        int input = state;
        state = step(state);
        report.Observations.Add(new ReloadObservation(++tick, phase, Environment.ProcessId, input, state, expected));
        Require(state == expected, $"W3RELOAD-RESULT: {phase} returned {state}, expected {expected}.");
    }

    private static void SaveArtifact(ReloadReport report, string outputDirectory, string name, byte[] bytes, string kind)
    {
        File.WriteAllBytes(Path.Combine(outputDirectory, name), bytes);
        report.Artifacts.Add(new HashedArtifact(name, Hash(bytes), bytes.Length, kind));
    }

    private static CompilerAssembly DescribeAssembly(Assembly assembly) => new(
        Path.GetFileName(assembly.Location), assembly.GetName().Version!.ToString(),
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown",
        Hash(File.ReadAllBytes(assembly.Location)), new FileInfo(assembly.Location).Length,
        "Bundled Roslyn copied from fixed SDK " + ExpectedSdkVersion + "/Roslyn/bincore; no NuGet compiler package.");

    private static ReloadDiagnostic ToDiagnostic(Diagnostic diagnostic) => new(
        diagnostic.Id, diagnostic.Severity.ToString(), "roslyn-compiler", diagnostic.GetMessage(CultureInfo.InvariantCulture));

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [GeneratedRegex("\\A[0-9a-fA-F]{40}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();
}

internal sealed class ReloadReport
{
    public int SchemaVersion { get; init; }
    public string SuiteVersion { get; init; } = "";
    public string Status { get; set; } = "";
    public string SourceCommit { get; init; } = "";
    public string TimestampUtc { get; init; } = "";
    public int ProcessId { get; init; }
    public string Runtime { get; init; } = "";
    public string RuntimeVersion { get; init; } = "";
    public string ProcessArchitecture { get; init; } = "";
    public string OperatingSystem { get; init; } = "";
    public bool MetadataUpdaterSupported { get; init; }
    public string? ModifiableAssembliesSetting { get; init; }
    public string CompilerSdkVersion { get; init; } = "";
    public string Scope { get; init; } = "";
    public string NativeAot { get; init; } = "";
    public string[] Limitations { get; init; } = [];
    public List<CompilerAssembly> CompilerAssemblies { get; } = [];
    public List<HashedArtifact> CompilationReferences { get; } = [];
    public List<HashedArtifact> Artifacts { get; } = [];
    public string? BaselineModuleVersionId { get; set; }
    public string? ModuleVersionIdAfterApply { get; set; }
    public int ProcessIdBeforeApply { get; set; }
    public int ProcessIdAfterApply { get; set; }
    public int HostStateBeforeApply { get; set; }
    public int HostStateAfterApplyBeforeNextTick { get; set; }
    public int ApplyUpdateCallCount { get; set; }
    public int FinalHostState { get; set; }
    public int Checks { get; set; }
    public List<ReloadObservation> Observations { get; } = [];
    public List<ReloadDiagnostic> DeltaCompilerDiagnostics { get; } = [];
    public List<RejectedEdit> RejectedEdits { get; } = [];
    public List<string> Errors { get; } = [];
}

internal sealed record ReloadObservation(int Tick, string Phase, int ProcessId, int InputState, int OutputState, int ExpectedOutput);
internal sealed record ReloadDiagnostic(string Code, string Severity, string Origin, string Message);
internal sealed record RejectedEdit(string Fixture, string Status, bool DeltaApplied, string NextAction,
    ReloadDiagnostic[] Diagnostics, int HostStateBeforeRejection, int HostStateAfterRejection);
internal sealed record HashedArtifact(string Path, string Sha256, long Bytes, string Kind);
internal sealed record CompilerAssembly(string Path, string AssemblyVersion, string InformationalVersion, string Sha256, long Bytes, string Provenance);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReloadReport))]
internal partial class ReloadJsonContext : JsonSerializerContext;
