using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Engine.Reload;

namespace Engine.Reload.CoreClr;

public sealed record CompilerDiagnostic(string Code, string Severity, string Message);
public sealed record CodeUpdateResult(string Classification, bool Applied, string SourceSha256, double CompileMilliseconds, double ApplyMilliseconds, CompilerDiagnostic[] Diagnostics,
    string? ModuleVersionId, int Generation, string NextAction);
public sealed record UnloadObservation(string Name, bool Unloaded, bool RestartRequired, double Milliseconds, int GcPasses, string[] RegistrationsBefore, string[] RegistrationsAfter, string[] RetainedOwners, string Scope);
public sealed record CompilerProvenance(string File, string Version, string Sha256, long Bytes);

/// <summary>Fixed, stateless Gameplay ABI. All runtime types/delegates belong to this transient module, not Host State.</summary>
public sealed class GameplayModule
{
    private const string AssemblyName = "LimitedReloadGameplay";
    private readonly MetadataReference[] references;
    private CSharpCompilation compilation;
    private readonly ModuleMetadata metadata;
    private readonly PEReader peReader;
    private readonly MemoryStream peStream;
    private EmitBaseline baseline;
    private AssemblyLoadContext? loadContext;
    private Assembly? assembly;
    private Func<long, long, long>? gameplay;
    private readonly Dictionary<string, Delegate> callbackLeases = new(StringComparer.Ordinal);
    private int activeCalls;
    private int generation;
    private bool stopped;
    private readonly int ownerManagedThreadId = Environment.CurrentManagedThreadId;
    private string sourceSha256 = "";
    public int OwnerManagedThreadId => ownerManagedThreadId;
    public string SourceSha256 { get { EnsureOwner(); return sourceSha256; } private set { EnsureOwner(); sourceSha256 = value; } }
    public string ModuleVersionId { get { EnsureOwner(); return assembly?.ManifestModule.ModuleVersionId.ToString() ?? "unloaded"; } }
    public int Generation { get { EnsureOwner(); return generation; } }
    public string[] Registrations { get { EnsureOwner(); return callbackLeases.Keys.Order(StringComparer.Ordinal).ToArray(); } }
    public static CompilerProvenance[] CompilerFiles => new[] { typeof(Compilation).Assembly, typeof(CSharpCompilation).Assembly }.Select(a =>
        new CompilerProvenance(Path.GetFileName(a.Location), a.GetName().Version?.ToString() ?? "unknown", ReloadFormat.Hash(File.ReadAllBytes(a.Location)), new FileInfo(a.Location).Length)).ToArray();
    public static CompilerProvenance[] ReferenceFiles => ReferencePaths().Select(path => new CompilerProvenance(Path.GetFileName(path), "runtime compilation reference", ReloadFormat.Hash(File.ReadAllBytes(path)), new FileInfo(path).Length)).ToArray();

    public GameplayModule(string source, string output)
    {
        if (!MetadataUpdater.IsSupported) throw new ReloadException("METHOD_UPDATE_DISABLED");
        references = ReferencePaths().Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        compilation = Compile(source);
        if (Errors(compilation).Length != 0 || !ValidAbi(compilation)) throw new ReloadException("CODE_BASELINE_COMPILE");
        ReloadFormat.NewOutput(output);
        File.WriteAllText(Path.Combine(output, "source.cs"), source, ReloadFormat.Utf8);
        (byte[] pe, byte[] pdb, CompilerDiagnostic[] diagnostics) = Emit(compilation);
        if (diagnostics.Any(d => d.Severity == "Error")) throw new ReloadException("CODE_BASELINE_EMIT");
        File.WriteAllBytes(Path.Combine(output, "module.dll"), pe); File.WriteAllBytes(Path.Combine(output, "module.pdb"), pdb);
        loadContext = new AssemblyLoadContext("gameplay-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        using (var loadPe = new MemoryStream(pe, false)) using (var loadPdb = new MemoryStream(pdb, false)) assembly = loadContext.LoadFromStream(loadPe, loadPdb);
        gameplay = assembly.GetType("ReloadGameplay", throwOnError: true)!.GetMethod("Step", BindingFlags.Static | BindingFlags.Public)!.CreateDelegate<Func<long, long, long>>();
        // These are actual transient external registrations. They are removed at the stop point.
        callbackLeases.Add("host-event:gameplay-step", gameplay); callbackLeases.Add("managed-native-callback-lease:step", gameplay);
        metadata = ModuleMetadata.CreateFromImage(pe); peStream = new MemoryStream(pe, false); peReader = new PEReader(peStream);
        var reader = peReader.GetMetadataReader();
        baseline = EmitBaseline.CreateInitialBaseline(compilation, metadata, debugInformationProvider: _ => default,
            localSignatureProvider: handle => peReader.GetMethodBody(reader.GetMethodDefinition(handle).RelativeVirtualAddress).LocalSignature, hasPortableDebugInformation: true);
        SourceSha256 = ReloadFormat.Hash(source);
    }
    public long Step(long stateRaw, long deltaRaw)
    {
        EnsureOwner();
        if (stopped || gameplay is null) throw new ReloadException("CODE_RESTART_REQUIRED");
        activeCalls++;
        try { return gameplay(stateRaw, deltaRaw); }
        finally { activeCalls--; }
    }
    public Delegate RetainExternalDelegateForNegativeControl() { EnsureOwner(); return gameplay ?? throw new ReloadException("CODE_STOPPED"); }
    public CodeUpdateResult UpdateBody(string source, string output)
    {
        EnsureOwner();
        if (stopped || assembly is null || activeCalls != 0) throw new ReloadException("CODE_NOT_QUIESCENT");
        ReloadFormat.NewOutput(output); File.WriteAllText(Path.Combine(output, "source.cs"), source, ReloadFormat.Utf8);
        var clock = Stopwatch.StartNew(); var candidate = Compile(source); var errors = Errors(candidate);
        if (errors.Length > 0) { clock.Stop(); var failure = new CodeUpdateResult("compile-failed", false, ReloadFormat.Hash(source), clock.Elapsed.TotalMilliseconds, 0, errors, ModuleVersionId, generation, "Correct compiler errors; accepted module remains active."); SaveResult(output, failure); return failure; }
        (byte[] pe, byte[] pdb, CompilerDiagnostic[] fullDiagnostics) = Emit(candidate);
        File.WriteAllBytes(Path.Combine(output, "candidate.dll"), pe); File.WriteAllBytes(Path.Combine(output, "candidate.pdb"), pdb);
        if (fullDiagnostics.Any(d => d.Severity == "Error")) { clock.Stop(); var failure = new CodeUpdateResult("compile-failed", false, ReloadFormat.Hash(source), clock.Elapsed.TotalMilliseconds, 0, fullDiagnostics, ModuleVersionId, generation, "Correct compiler errors."); SaveResult(output, failure); return failure; }
        if (!ValidAbi(candidate) || !SameShape(compilation, candidate))
        {
            clock.Stop(); var unsupported = new CodeUpdateResult("assembly-swap-required", false, ReloadFormat.Hash(source), clock.Elapsed.TotalMilliseconds, 0,
                [new("RELOAD_SHAPE", "Error", "Body-only policy rejects declaration/signature/layout change before delta application.")], ModuleVersionId, generation,
                ValidAbi(candidate) ? "Use candidate PE/PDB in collectible assembly swap at quiescence, or rebuild/restart." : "Fixed Gameplay ABI incompatible; explicit adapter/migration or rebuild/restart is required.");
            SaveResult(output, unsupported); return unsupported;
        }
        var oldMethod = compilation.GetTypeByMetadataName("ReloadGameplay")!.GetMembers("Step").OfType<IMethodSymbol>().Single();
        var newMethod = candidate.GetTypeByMetadataName("ReloadGameplay")!.GetMembers("Step").OfType<IMethodSymbol>().Single();
        var edit = new SemanticEdit(SemanticEditKind.Update, oldMethod, newMethod, syntaxMap: null, runtimeRudeEdit: null);
        using var metadataDelta = new MemoryStream(); using var ilDelta = new MemoryStream(); using var pdbDelta = new MemoryStream();
        var emitted = candidate.EmitDifference(baseline, [edit], isAddedSymbol: _ => false, metadataStream: metadataDelta, ilStream: ilDelta, pdbStream: pdbDelta);
        var diagnostics = emitted.Diagnostics.Select(Diagnostic).ToArray();
        clock.Stop();
        if (!emitted.Success || emitted.Baseline is null) { var failure = new CodeUpdateResult("delta-failed", false, ReloadFormat.Hash(source), clock.Elapsed.TotalMilliseconds, 0, diagnostics, ModuleVersionId, generation, "Assembly swap or rebuild/restart required; no delta applied."); SaveResult(output, failure); return failure; }
        byte[] deltaMetadata = metadataDelta.ToArray(), deltaIl = ilDelta.ToArray(), deltaPdb = pdbDelta.ToArray();
        File.WriteAllBytes(Path.Combine(output, "metadata.bin"), deltaMetadata); File.WriteAllBytes(Path.Combine(output, "il.bin"), deltaIl); File.WriteAllBytes(Path.Combine(output, "pdb.bin"), deltaPdb);
        var applying = Stopwatch.StartNew(); MetadataUpdater.ApplyUpdate(assembly, deltaMetadata, deltaIl, deltaPdb); applying.Stop();
        compilation = candidate; baseline = emitted.Baseline; SourceSha256 = ReloadFormat.Hash(source); generation++;
        var result = new CodeUpdateResult("method-body-applied", true, SourceSha256, clock.Elapsed.TotalMilliseconds, applying.Elapsed.TotalMilliseconds, diagnostics, ModuleVersionId, generation, "Next Tick executes updated method in the same PID/MVID; Host State is unchanged by ApplyUpdate.");
        SaveResult(output, result); return result;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public WeakReference BeginUnload()
    {
        EnsureOwner();
        if (activeCalls != 0) throw new ReloadException("CODE_NOT_QUIESCENT");
        stopped = true; callbackLeases.Clear(); gameplay = null; assembly = null;
        metadata.Dispose(); peReader.Dispose(); peStream.Dispose();
        var context = loadContext ?? throw new ReloadException("CODE_ALREADY_UNLOADED");
        var weak = new WeakReference(context, trackResurrection: true); context.Unload(); loadContext = null; return weak;
    }
    public static UnloadObservation WaitForUnload(string name, WeakReference weak, int timeoutMilliseconds, string[] registrationsBefore, string[] retainedOwners)
    {
        if (timeoutMilliseconds is < 1 or > 2000) throw new ReloadException("UNLOAD_TIMEOUT");
        var clock = Stopwatch.StartNew(); int passes = 0;
        do
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); passes++;
            if (!weak.IsAlive) break;
            if (clock.ElapsedMilliseconds >= timeoutMilliseconds) break;
            Thread.Sleep(Math.Clamp(timeoutMilliseconds - (int)clock.ElapsedMilliseconds, 0, 10));
        } while (passes < 20 && clock.ElapsedMilliseconds < timeoutMilliseconds);
        clock.Stop(); bool unloaded = !weak.IsAlive;
        return new(name, unloaded, !unloaded, clock.Elapsed.TotalMilliseconds, passes, registrationsBefore, [], retainedOwners,
            "Actual collectible ALC weak reference. Observation stops at 20 GC attempts or the configured deadline, whichever occurs first; measured elapsed includes GC/scheduling. Fixed stateless plugin has no user finalizers. Managed callback lease is an ownership control, not invocation of a native OS callback.");
    }
    public static string Source(int factor, int cycle = 0, string parameter = "deltaRaw") =>
        "using System.Runtime.CompilerServices;\npublic static class ReloadGameplay\n{\n    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]\n    public static long Step(long stateRaw, long " + parameter + ") => checked(stateRaw + checked(" + parameter + " * " + factor.ToString(System.Globalization.CultureInfo.InvariantCulture) + "));\n}\n// candidate cycle " + cycle.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n";
    private static string[] ReferencePaths() => [typeof(object).Assembly.Location, Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")];
    private void EnsureOwner() { if (Environment.CurrentManagedThreadId != ownerManagedThreadId) throw new ReloadException("CODE_WRONG_EXECUTION_THREAD"); }
    private CSharpCompilation Compile(string source) => CSharpCompilation.Create(AssemblyName,
        [CSharpSyntaxTree.ParseText(SourceText.From(source, ReloadFormat.Utf8), new CSharpParseOptions(LanguageVersion.CSharp14), "gameplay.cs")], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, checkOverflow: true, deterministic: true, nullableContextOptions: NullableContextOptions.Enable));
    private static CompilerDiagnostic[] Errors(CSharpCompilation value) => value.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(Diagnostic).ToArray();
    private static CompilerDiagnostic Diagnostic(Microsoft.CodeAnalysis.Diagnostic value) => new(value.Id, value.Severity.ToString(), value.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    private static (byte[], byte[], CompilerDiagnostic[]) Emit(CSharpCompilation value)
    {
        using var pe = new MemoryStream(); using var pdb = new MemoryStream(); var result = value.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: AssemblyName + ".pdb"));
        return (pe.ToArray(), pdb.ToArray(), result.Diagnostics.Select(Diagnostic).ToArray());
    }
    private static bool ValidAbi(CSharpCompilation candidate)
    {
        var root = (CompilationUnitSyntax)candidate.SyntaxTrees.Single().GetRoot();
        if (root.DescendantNodes().OfType<MethodDeclarationSyntax>().Count() != 1 || root.DescendantNodes().OfType<TypeDeclarationSyntax>().Count() != 1 ||
            root.DescendantNodes().Any(n => n is FieldDeclarationSyntax or PropertyDeclarationSyntax or EventDeclarationSyntax or EventFieldDeclarationSyntax or ConstructorDeclarationSyntax or DestructorDeclarationSyntax or
                AwaitExpressionSyntax or AnonymousFunctionExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or LocalFunctionStatementSyntax)) return false;
        var type = candidate.GetTypeByMetadataName("ReloadGameplay"); var methods = type?.GetMembers().OfType<IMethodSymbol>().ToArray();
        return type is { IsStatic: true } && methods is [{ IsStatic: true, Name: "Step", ReturnType.SpecialType: SpecialType.System_Int64, IsGenericMethod: false }] &&
            methods[0].Parameters is [{ Type.SpecialType: SpecialType.System_Int64, RefKind: RefKind.None }, { Type.SpecialType: SpecialType.System_Int64, RefKind: RefKind.None }];
    }
    private static bool SameShape(CSharpCompilation oldValue, CSharpCompilation newValue)
    {
        static CompilationUnitSyntax Shape(CSharpCompilation c)
        {
            var root = (CompilationUnitSyntax)c.SyntaxTrees.Single().GetRoot(); var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            return root.ReplaceNode(method, method.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default));
        }
        return SyntaxFactory.AreEquivalent(Shape(oldValue), Shape(newValue));
    }
    private static void SaveResult(string output, CodeUpdateResult result) => File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result, CoreClrJsonContext.Default.CodeUpdateResult) + "\n", ReloadFormat.Utf8);
}
