using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Reload.CoreClr;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Text.Json;

namespace Samples.GravityGate;

/// <summary>Real Roslyn body delta to the same stateless module, PID, MVID. NativeAOT excludes this source entirely.</summary>
public sealed class DevelopmentCoreClrCodeProvider : IDevCodeProvider
{
    private readonly GameplayModule module;
    private readonly string evidence;
    private DevGoalIdentity identity;
    private int preparation;
    public DevGoalIdentity Identity => identity;
    public bool MethodUpdateSupported => MetadataUpdater.IsSupported;
    public DevelopmentCoreClrCodeProvider(string sourcePath, string evidence, DevGoalIdentity? restoredGoal)
    {
        this.evidence = evidence; Directory.CreateDirectory(evidence);
        byte[] compiled = File.ReadAllBytes(sourcePath);
        if (GameFormat.Hash(compiled) != DevelopmentCompiledIdentity.GoalSourceSha256) throw new GameException("DEV_COMPILED_GOAL_SOURCE_MISMATCH");
        byte[] active = restoredGoal is null ? compiled : DevelopmentSession.Decode(restoredGoal.SourceUtf8Base64, 65536);
        if (restoredGoal is not null) DevelopmentSession.ValidateGoal(restoredGoal);
        identity = DevelopmentGoalSource.Identity(active, restoredGoal?.CompiledSourceSha256 ?? DevelopmentCompiledIdentity.GoalSourceSha256, restoredGoal?.Generation ?? 0);
        module = new(DevelopmentFormat.Utf8.GetString(active), Path.Combine(evidence, "baseline"));
        DevelopmentRuleDispatcher.Install(x => module.Step(x, 0));
    }
    public DevGoalIdentity Prepare(DevMethodCandidate candidate)
    {
        byte[] bytes = DevelopmentSession.Decode(candidate.SourceUtf8Base64, 65536);
        if (GameFormat.Hash(bytes) != candidate.SourceSha256) throw new GameException("DEV_METHOD_SOURCE_HASH");
        string output = Path.Combine(evidence, "prepare-" + (++preparation).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)); GameFormat.NewDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "source.cs"), bytes);
        var clock = Stopwatch.StartNew(); string source = DevelopmentFormat.Utf8.GetString(bytes);
        string runtimeDirectory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
        var references = new[] { Path.Combine(runtimeDirectory, "System.Private.CoreLib.dll"), Path.Combine(runtimeDirectory, "System.Runtime.dll") }.Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("DevelopmentGoalCandidate", [CSharpSyntaxTree.ParseText(SourceText.From(source, DevelopmentFormat.Utf8), new(LanguageVersion.CSharp14), "goal.cs")], references,
            new(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, checkOverflow: true, deterministic: true));
        using var pe = new MemoryStream(); using var pdb = new MemoryStream(); var emitted = compilation.Emit(pe, pdb, options: new(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb)); clock.Stop();
        var diagnostics = emitted.Diagnostics.Select(d => new DevCompilerDiagnostic(d.Id, d.Severity.ToString(), d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        if (!emitted.Success) Reject("compile-failed", "DEV_METHOD_COMPILE", diagnostics, output, clock.Elapsed.TotalMilliseconds, candidate.SourceSha256);
        File.WriteAllBytes(Path.Combine(output, "candidate.dll"), pe.ToArray()); File.WriteAllBytes(Path.Combine(output, "candidate.pdb"), pdb.ToArray());
        DevGoalIdentity result;
        try { result = DevelopmentGoalSource.Identity(bytes, identity.CompiledSourceSha256, identity.Generation + 1); }
        catch (GameException) { Reject("unsupported", "DEV_GOAL_UNSUPPORTED", [new("DEV_GOAL_UNSUPPORTED", "Error", "Exact supported stateless goal source policy rejects before delta application.")], output, clock.Elapsed.TotalMilliseconds, candidate.SourceSha256); throw; }
        if (result.ActiveCodeSha256 == identity.ActiveCodeSha256) result = identity;
        return result;
    }
    private void Reject(string classification, string code, DevCompilerDiagnostic[] diagnostics, string output, double milliseconds, string candidateHash)
    {
        var result = new DevCodeResult(classification, false, code, identity.ActiveCodeSha256, candidateHash, identity.ActiveCodeSha256, module.ModuleVersionId, module.Generation, milliseconds, 0, diagnostics, "Correct candidate or use an actual compatible rebuild/restart.");
        File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result, DevelopmentJson.Default.DevCodeResult) + "\n", DevelopmentFormat.Utf8); throw new DevCodeRejectedException(result);
    }
    public DevCodeResult Apply(DevMethodCandidate candidate, string outputDirectory)
    {
        string before = identity.ActiveCodeSha256; byte[] bytes = DevelopmentSession.Decode(candidate.SourceUtf8Base64, 65536);
        _ = DevelopmentGoalSource.Inspect(bytes); var updated = module.UpdateBody(DevelopmentFormat.Utf8.GetString(bytes), outputDirectory);
        if (updated.Applied) identity = DevelopmentGoalSource.Identity(bytes, identity.CompiledSourceSha256, identity.Generation + 1);
        return new(updated.Classification, updated.Applied, updated.Applied ? null : "DEV_METHOD_DELTA", before, updated.SourceSha256, identity.ActiveCodeSha256, updated.ModuleVersionId, updated.Generation, updated.CompileMilliseconds, updated.ApplyMilliseconds, updated.Diagnostics.Select(d => new DevCompilerDiagnostic(d.Code, d.Severity, d.Message)).ToArray(), updated.NextAction);
    }
    public void Dispose()
    {
        DevelopmentRuleDispatcher.Clear(); var before = module.Registrations; var weak = module.BeginUnload(); var result = GameplayModule.WaitForUnload("development-goal-module", weak, 2000, before, []);
        File.WriteAllText(Path.Combine(evidence, "unload.json"), JsonSerializer.Serialize(result, CoreClrJsonContext.Default.UnloadObservation) + "\n", DevelopmentFormat.Utf8);
    }
}
