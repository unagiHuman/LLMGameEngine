#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$BuildLogsRoot,
    [string[]]$BinaryLogs,
    [string[]]$EngineSourceRoots
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$SdkRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SdkRoot,$taskRoot))
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
Assert-EngineBuildDirectory $OutputDirectory $taskRoot
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh compile-input verifier output directory.'}
if($OutputDirectory -ieq $SdkRoot -or $OutputDirectory.StartsWith($SdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Verifier evidence must not alter the binary SDK tree.'}
if(-not $BuildLogsRoot -and -not $BinaryLogs){throw 'Specify BuildLogsRoot or explicit BinaryLogs.'}
if(-not $EngineSourceRoots){$EngineSourceRoots=@(Join-Path $taskRoot 'src')}
$EngineSourceRoots=@($EngineSourceRoots | ForEach-Object {[IO.Path]::GetFullPath($_,$taskRoot)})
$taskPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
if($BuildLogsRoot){
    $BuildLogsRoot=[IO.Path]::GetFullPath($BuildLogsRoot,$taskRoot)
    foreach($taskLog in Get-ChildItem -LiteralPath $BuildLogsRoot -File -Recurse -Force -Filter '*.binlog'){$null=$taskPaths.Add($taskLog.FullName)}
}
foreach($taskLog in $BinaryLogs){$null=$taskPaths.Add([IO.Path]::GetFullPath($taskLog,$taskRoot))}
if($taskPaths.Count -eq 0){throw 'No build binlogs were supplied.'}
foreach($taskLog in $taskPaths){if(-not [IO.File]::Exists($taskLog)){throw ('Build binlog is missing: '+$taskLog)}}
$taskSdkDirectory=Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) 'sdk/10.0.403'
foreach($taskAssembly in @('Microsoft.Build.dll','Microsoft.Build.Framework.dll')){
    if(-not [IO.File]::Exists((Join-Path $taskSdkDirectory $taskAssembly))){throw 'The fixed SDK 10.0.403 replay assemblies are required next to Dotnet.'}
}
$taskReaderTools=@('Microsoft.Build.dll','Microsoft.Build.Framework.dll') | ForEach-Object {[ordered]@{path=(Join-Path $taskSdkDirectory $_);sha256=(Get-FileHash -LiteralPath (Join-Path $taskSdkDirectory $_) -Algorithm SHA256).Hash.ToLowerInvariant()}}
$null=[IO.Directory]::CreateDirectory($OutputDirectory)

# Reflection avoids compiling another MSBuild project or touching game obj/bin.
# Only project/task identities, actual Csc parameters, selected PublishAot and
# diagnostic codes are retained; commands and environment values are not read.
$taskReaderSource=@'
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

public sealed class BinarySdkCompileInputsReaderV1
{
    private sealed class TaskRow
    {
        public string Project = "", Name = "", Target = "";
        public bool Finished, Succeeded, SourcesObserved, ReferencesObserved;
        public List<string> Sources = new(), References = new();
    }
    private readonly object gate = new();
    private readonly Dictionary<Type, Dictionary<string, PropertyInfo>> properties = new();
    private readonly Dictionary<string, string> projects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskRow> running = new(StringComparer.Ordinal);
    private readonly List<TaskRow> csc = new(), native = new();
    private readonly Dictionary<string, int> started = new(StringComparer.OrdinalIgnoreCase), evaluated = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Dictionary<string, object>> diagnostics = new(), references = new();
    private readonly HashSet<string> publishAot = new(StringComparer.OrdinalIgnoreCase);
    private bool buildFinished, buildSucceeded;
    private int events, itemObservations, unmatchedFinishes, warnings, errors;

    private object Read(object value, string name)
    {
        if (value == null) return null;
        if (!properties.TryGetValue(value.GetType(), out var map)) properties.Add(value.GetType(), map = new(StringComparer.Ordinal));
        if (!map.TryGetValue(name, out var property)) map.Add(name, property = value.GetType().GetProperty(name));
        return property?.GetValue(value);
    }
    private string Text(object value, string name) => Read(value, name) as string ?? "";
    private int Number(object value, string name) => Read(value, name) is int number ? number : -1;
    private string Context(object args, int level)
    {
        object c = Read(args, "BuildEventContext");
        string key = Number(c, "SubmissionId") + "|" + Number(c, "NodeId") + "|" + Number(c, "ProjectContextId") + "|" + Number(c, "ProjectInstanceId");
        if (level > 0) key += "|" + Number(c, "TargetId");
        if (level > 1) key += "|" + Number(c, "TaskId");
        return key;
    }
    private string Project(object args) => Text(args, "ProjectFile") is string path && path.Length > 0 ? path : projects.GetValueOrDefault(Context(args, 0), "");
    private static void Count(Dictionary<string, int> counts, string path) { if (path.Length > 0) counts[path] = counts.GetValueOrDefault(path) + 1; }
    private static string Canonical(string path, string project)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("Empty recorded input path.");
        if (path.Contains("$(", StringComparison.Ordinal) || path.Contains("@(", StringComparison.Ordinal)) throw new InvalidDataException("Unresolved recorded input path.");
        return Path.GetFullPath(path, Path.GetDirectoryName(Path.GetFullPath(project)));
    }
    private string Spec(object value) => value is string text ? text : Text(value, "ItemSpec");
    private IEnumerable<(string Key, object Value)> Entries(object value)
    {
        if (value is not IEnumerable sequence) yield break;
        foreach (object entry in sequence)
        {
            if (entry is DictionaryEntry pair) yield return (pair.Key as string ?? "", pair.Value);
            else yield return (Text(entry, "Key"), Read(entry, "Value"));
        }
    }
    private void Items(object args)
    {
        object items = Read(args, "Items");
        if (items == null) return;
        itemObservations++;
        foreach (var pair in Entries(items))
        {
            if (!pair.Key.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase)) continue;
            if (pair.Value is IEnumerable sequence && pair.Value is not string)
            {
                foreach (object item in sequence) references.Add(new() { ["project"] = Project(args), ["itemSpec"] = Spec(item) });
            }
            else references.Add(new() { ["project"] = Project(args), ["itemSpec"] = Spec(pair.Value) });
        }
    }
    private void GlobalProperties(object args)
    {
        foreach (var pair in Entries(Read(args, "GlobalProperties")))
            if (pair.Key.Equals("PublishAot", StringComparison.OrdinalIgnoreCase)) publishAot.Add(pair.Value as string ?? "");
    }
    private static bool NativeTarget(string target) => target == "IlcCompile" || target == "LinkNative";
    private void Parameter(object args)
    {
        if (!running.TryGetValue(Context(args, 2), out var task) || task.Name != "Csc") return;
        string kind = Read(args, "Kind")?.ToString() ?? "";
        if (kind != "TaskInput") return;
        string parameter = Text(args, "ParameterName"); if (parameter.Length == 0) parameter = Text(args, "ItemType");
        if (parameter != "Sources" && parameter != "References") return;
        if (parameter == "Sources") task.SourcesObserved = true; else task.ReferencesObserved = true;
        if (Read(args, "Items") is not IEnumerable sequence) throw new InvalidDataException("Recorded Csc parameter has no item list.");
        foreach (object item in sequence)
        {
            string path = Canonical(Spec(item), task.Project);
            if (parameter == "Sources") task.Sources.Add(path); else task.References.Add(path);
        }
    }
    public void Observe(object sender, object args)
    {
        lock (gate)
        {
            events++;
            switch (args.GetType().Name)
            {
                case "ProjectStartedEventArgs":
                    string project = Text(args, "ProjectFile"); Count(started, project); projects[Context(args, 0)] = project; GlobalProperties(args); Items(args); break;
                case "ProjectEvaluationStartedEventArgs": Count(evaluated, Text(args, "ProjectFile")); break;
                case "ProjectEvaluationFinishedEventArgs": Items(args); break;
                case "TargetStartedEventArgs": targets[Context(args, 1)] = Text(args, "TargetName"); break;
                case "TargetFinishedEventArgs": targets.Remove(Context(args, 1)); break;
                case "TaskStartedEventArgs":
                    var row = new TaskRow { Project = Project(args), Name = Text(args, "TaskName"), Target = targets.GetValueOrDefault(Context(args, 1), "") };
                    if (row.Name == "Csc" || NativeTarget(row.Target) || row.Name == "ILCompiler")
                    { running[Context(args, 2)] = row; if (row.Name == "Csc") csc.Add(row); else native.Add(row); }
                    break;
                case "TaskFinishedEventArgs":
                    if (running.Remove(Context(args, 2), out var ended)) { ended.Finished = true; ended.Succeeded = Read(args, "Succeeded") is bool ok && ok; }
                    else if (Text(args, "TaskName") == "Csc" || Text(args, "TaskName") == "ILCompiler") unmatchedFinishes++;
                    break;
                case "TaskParameterEventArgs": Parameter(args); break;
                case "BuildWarningEventArgs": warnings++; diagnostics.Add(new() { ["kind"] = "warning", ["code"] = Text(args, "Code"), ["file"] = Text(args, "File"), ["line"] = Number(args, "LineNumber") }); break;
                case "BuildErrorEventArgs": errors++; diagnostics.Add(new() { ["kind"] = "error", ["code"] = Text(args, "Code"), ["file"] = Text(args, "File"), ["line"] = Number(args, "LineNumber") }); break;
                case "BuildFinishedEventArgs": buildFinished = true; buildSucceeded = Read(args, "Succeeded") is bool succeeded && succeeded; break;
            }
        }
    }
    private static object[] ProjectRows(Dictionary<string, int> rows) => rows.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => (object)new Dictionary<string, object> { ["projectPath"] = Path.GetFullPath(p.Key), ["eventCount"] = p.Value }).ToArray();
    private static object[] TaskRows(List<TaskRow> rows) => rows.Select(r => (object)new Dictionary<string, object> {
        ["projectPath"] = r.Project, ["task"] = r.Name, ["target"] = r.Target, ["finished"] = r.Finished, ["succeeded"] = r.Succeeded,
        ["sourcesObserved"] = r.SourcesObserved, ["referencesObserved"] = r.ReferencesObserved,
        ["sources"] = r.Sources.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
        ["references"] = r.References.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray() }).ToArray();
    public Dictionary<string, object> Result() { lock (gate) return new() {
        ["eventCount"] = events, ["buildFinished"] = buildFinished, ["buildSucceeded"] = buildSucceeded,
        ["projectStarted"] = ProjectRows(started), ["projectEvaluated"] = ProjectRows(evaluated),
        ["publishAotValues"] = publishAot.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
        ["projectItemObservationCount"] = itemObservations, ["projectReferenceItems"] = references.ToArray(),
        ["cscTasks"] = TaskRows(csc), ["nativeTasks"] = TaskRows(native), ["unmatchedFinishes"] = unmatchedFinishes,
        ["unfinishedTasks"] = running.Count, ["warningCount"] = warnings, ["errorCount"] = errors, ["diagnostics"] = diagnostics.ToArray() }; }
}
'@
$taskChecks=[Collections.Generic.List[object]]::new();$taskLogs=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-CompileInput([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not $Passed){throw $Name}}
function Test-CompileInputWithin([string]$Path,[string]$Boundary){
    $taskPath=[IO.Path]::GetFullPath($Path);$taskBoundary=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Boundary))
    $taskPath -ieq $taskBoundary -or $taskPath.StartsWith($taskBoundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
}
try{
    $null=[Reflection.Assembly]::LoadFrom((Join-Path $taskSdkDirectory 'Microsoft.Build.Framework.dll'))
    $taskBuildAssembly=[Reflection.Assembly]::LoadFrom((Join-Path $taskSdkDirectory 'Microsoft.Build.dll'))
    $taskReplayType=$taskBuildAssembly.GetType('Microsoft.Build.Logging.BinaryLogReplayEventSource',$true)
    if(-not('BinarySdkCompileInputsReaderV1' -as [type])){Add-Type -TypeDefinition $taskReaderSource -ErrorAction Stop}
    $taskIndex=0
    foreach($taskPath in @($taskPaths | Sort-Object)){
        # Sort-Object can decorate the value with a PSObject wrapper. Reflection
        # requires the actual CLR string rather than that pipeline wrapper.
        $taskPath=[IO.Path]::GetFullPath([string]$taskPath)
        $taskIndex++;$taskName='log-'+$taskIndex.ToString('D3');$taskSource=$null;$taskDelegate=$null;$taskLogFailure=$null;$taskData=$null;$taskBeforeHash=$null
        try{
            $taskBeforeHash=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()
            $taskReader=[BinarySdkCompileInputsReaderV1]::new();$taskSource=[Activator]::CreateInstance($taskReplayType);$taskEvent=$taskReplayType.GetEvent('AnyEventRaised')
            $taskDelegate=[Delegate]::CreateDelegate($taskEvent.EventHandlerType,$taskReader,[BinarySdkCompileInputsReaderV1].GetMethod('Observe'));$taskEvent.AddEventHandler($taskSource,$taskDelegate)
            $null=$taskReplayType.GetMethod('Replay',[type[]]@([string])).Invoke($taskSource,[object[]]@([string]$taskPath));$taskData=$taskReader.Result()
            Confirm-CompileInput ($taskName+'-binlog-stable') ((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskBeforeHash)
            Confirm-CompileInput ($taskName+'-build-finished-success') ($taskData.buildFinished -and $taskData.buildSucceeded)
            Confirm-CompileInput ($taskName+'-no-errors-or-warnings') ($taskData.errorCount -eq 0 -and $taskData.warningCount -eq 0)
            $taskStarted=@($taskData.projectStarted);$taskEvaluated=@($taskData.projectEvaluated)
            Confirm-CompileInput ($taskName+'-one-unique-game-project-started') ($taskStarted.Count -eq 1)
            $taskGame=[string]$taskStarted[0].projectPath
            Confirm-CompileInput ($taskName+'-one-unique-game-project-evaluated') ($taskEvaluated.Count -eq 1 -and $taskEvaluated[0].projectPath -ieq $taskGame)
            Confirm-CompileInput ($taskName+'-no-engine-project-evaluation-or-start') (@(@($taskStarted)+@($taskEvaluated) | Where-Object {[IO.Path]::GetFileNameWithoutExtension($_.projectPath).StartsWith('Engine.',[StringComparison]::OrdinalIgnoreCase)}).Count -eq 0)
            Confirm-CompileInput ($taskName+'-one-successful-game-csc') (@($taskData.cscTasks).Count -eq 1 -and $taskData.cscTasks[0].projectPath -ieq $taskGame -and $taskData.cscTasks[0].finished -and $taskData.cscTasks[0].succeeded -and $taskData.unmatchedFinishes -eq 0 -and $taskData.unfinishedTasks -eq 0)
            $taskCsc=$taskData.cscTasks[0]
            Confirm-CompileInput ($taskName+'-actual-csc-sources-and-references-recorded') ($taskCsc.sourcesObserved -and $taskCsc.referencesObserved -and @($taskCsc.sources).Count -gt 0 -and @($taskCsc.references).Count -gt 0)
            $taskForbidden=@($taskCsc.sources | Where-Object {
                $taskInput=$_;$taskForbiddenPath=Test-CompileInputWithin $taskInput $SdkRoot
                foreach($taskEngineSource in $EngineSourceRoots){if(Test-CompileInputWithin $taskInput $taskEngineSource){$taskForbiddenPath=$true}}
                $taskForbiddenPath -or $taskInput -imatch '(^|[\\/])src[\\/]Engine\.[^\\/]+[\\/]'
            })
            Confirm-CompileInput ($taskName+'-no-engine-or-sdk-tree-in-csc-sources') ($taskForbidden.Count -eq 0)
            Confirm-CompileInput ($taskName+'-no-recorded-project-reference-items') (@($taskData.projectReferenceItems).Count -eq 0)
            # This current XML check supplements the historical evaluation records.
            # Its digest is reported and is not described as captured binlog bytes.
            [xml]$taskProjectXml=Get-Content -LiteralPath $taskGame -Raw
            $taskProjectHash=(Get-FileHash -LiteralPath $taskGame -Algorithm SHA256).Hash.ToLowerInvariant()
            Confirm-CompileInput ($taskName+'-current-game-project-has-no-project-reference') ($taskProjectXml.SelectNodes('//ProjectReference').Count -eq 0)
            $taskEngineDlls=@($taskCsc.references | Where-Object {[IO.Path]::GetFileName($_) -ilike 'Engine.*.dll'})
            Confirm-CompileInput ($taskName+'-engine-dll-references-from-binary-sdk') ($taskEngineDlls.Count -gt 0 -and @($taskEngineDlls | Where-Object {-not(Test-CompileInputWithin $_ (Join-Path $SdkRoot 'lib'))}).Count -eq 0)
            Confirm-CompileInput ($taskName+'-publish-aot-profile-recorded') (@($taskData.publishAotValues).Count -eq 1 -and $taskData.publishAotValues[0] -iin @('true','false'))
            $taskRuntime=if($taskData.publishAotValues[0] -ieq 'true'){'NativeAOT'}else{'CoreCLR'}
            $taskIlcTasks=@($taskData.nativeTasks | Where-Object {$_.target -ceq 'IlcCompile' -or $_.task -ceq 'ILCompiler'})
            if($taskRuntime -ceq 'NativeAOT'){
                Confirm-CompileInput ($taskName+'-actual-native-whole-program-task') ($taskIlcTasks.Count -gt 0 -and @($taskIlcTasks | Where-Object {-not $_.finished -or -not $_.succeeded -or $_.projectPath -ine $taskGame}).Count -eq 0)
                Confirm-CompileInput ($taskName+'-native-csc-no-coreclr-reload-or-roslyn') (@($taskCsc.references | Where-Object {[IO.Path]::GetFileName($_) -imatch '^(Engine\.Reload\.CoreClr|Microsoft\.CodeAnalysis)\.'}).Count -eq 0)
            }else{Confirm-CompileInput ($taskName+'-coreclr-has-no-native-task') (@($taskData.nativeTasks).Count -eq 0)}
            $taskData['runtime']=$taskRuntime;$taskData['engineDllReferences']=$taskEngineDlls;$taskData['currentProjectSha256']=$taskProjectHash;$taskData['forbiddenSourcePaths']=$taskForbidden
        }catch{
            $taskException=$_.Exception;while($taskException.InnerException){$taskException=$taskException.InnerException};$taskLogFailure=$taskException.ToString()
        }finally{
            if($taskSource -and $taskDelegate){$taskEvent.RemoveEventHandler($taskSource,$taskDelegate)}
            if($taskSource -is [IDisposable]){$taskSource.Dispose()}
        }
        $taskLogReport=[ordered]@{path=$taskPath;status=$(if($taskLogFailure){'failed'}else{'passed'});binlogSha256=$taskBeforeHash;data=$taskData;failure=$taskLogFailure}
        Write-EngineBuildReceipt (Join-Path $OutputDirectory ($taskName+'.json')) ([pscustomobject]$taskLogReport)
        $taskLogs.Add($taskLogReport)
    }
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    $taskFailed=@($taskLogs | Where-Object status -CNE 'passed').Count
    Write-EngineBuildReceipt (Join-Path $OutputDirectory 'report.json') ([pscustomobject][ordered]@{schema=1;status=$(if($taskFailure -or $taskFailed -or $taskLogs.Count -ne $taskPaths.Count){'failed'}else{'passed'});noGameBuild=$true;actualGameBuildCalls=0;reader='SDK 10.0.403 BinaryLogReplayEventSource';readerTools=$taskReaderTools;sdkDirectory=$taskSdkDirectory;sdkRoot=$SdkRoot;engineSourceRoots=$EngineSourceRoots;inputBinlogs=$taskPaths.Count;completedBinlogs=$taskLogs.Count;checks=$taskChecks.ToArray();logs=$taskLogs.ToArray();failure=$taskFailure;scope='Existing fresh game Build/Publish binlogs only; actual Csc Sources/References and executed project/native task graph. Current project XML is supplementary and identified by its read-time hash. No game Build, Restore, Publish or Runner executed; no command or environment values retained.'})
}
if($taskFailure -or @($taskLogs | Where-Object status -CNE 'passed').Count -or $taskLogs.Count -ne $taskPaths.Count){throw ('Binary SDK Compile input verification failed. See '+(Join-Path $OutputDirectory 'report.json'))}
