#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')][string]$Task,
    [Parameter(Mandatory)][string]$Workspace,
    [ValidateSet('Prepare','Build','Check','Finish')][string]$Action='Prepare',
    [string]$Sdk,
    [ValidateSet('Evaluation','NegativeControl','Calibration')][string]$Purpose='Evaluation',
    [ValidateSet('Unknown','Yes','No')][string]$HumanIntervention='Unknown',
    [Nullable[long]]$Tokens,
    [string]$TokenReason='Agent token telemetry was not supplied.',
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskWorkspace=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Workspace))
$taskHome=Join-Path $taskRoot 'artifacts/llm-minigame-eval'
$taskKey=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskWorkspace.ToLowerInvariant())))
$taskRun=Join-Path $taskHome ('runs/'+$taskKey)
$taskStatePath=Join-Path $taskRun 'state.json'
$taskUtf8=[Text.UTF8Encoding]::new($false)
function Write-EvalJson($Path,$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 40)+"`n",$taskUtf8)}
function Get-EvalHash($Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Assert-EvalPath($Path,$Boundary){
    $full=[IO.Path]::GetFullPath($Path);$base=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Boundary))
    if(-not $full.StartsWith($base+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Path must be inside $base"}
    for($part=$full;$part;$part=[IO.Path]::GetDirectoryName($part)){
        if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Redirected evaluation paths are not supported.'}
    }
}
function Read-EvalManifest {
    $path=Join-Path $taskRoot 'eval/minigames/manifest.json'
    $manifest=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    if($manifest.schemaVersion -ne 1 -or $manifest.contract -cne 'llm-minigame-eval-v1'){throw 'Unsupported evaluator manifest.'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($file in $manifest.files){
        if(-not $seen.Add($file.path)){throw 'Duplicate frozen path.'}
        $source=[IO.Path]::GetFullPath((Join-Path $taskRoot $file.path));Assert-EvalPath $source $taskRoot
        if((Get-EvalHash $source) -cne $file.sha256){throw ('Frozen evaluator changed: '+$file.path)}
    }
    # Reject extra checker/task files as well as changed or missing files.
    foreach($file in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'eval/minigames') -Recurse -File){
        $relative=[IO.Path]::GetRelativePath($taskRoot,$file.FullName).Replace('\','/')
        if($relative -cne 'eval/minigames/manifest.json' -and -not $seen.Contains($relative)){throw ('Unlisted evaluator file: '+$relative)}
    }
    return $manifest
}
function Invoke-EvalProcess([string]$Exe,[string[]]$Arguments,[string]$Log,[int]$Timeout=180){
    $info=[Diagnostics.ProcessStartInfo]::new($Exe);$info.WorkingDirectory=$taskRoot
    $info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
    foreach($argument in $Arguments){$info.ArgumentList.Add($argument)}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $process=[Diagnostics.Process]::Start($info)
    try{
        $out=$process.StandardOutput.ReadToEndAsync();$err=$process.StandardError.ReadToEndAsync()
        $timedOut=-not $process.WaitForExit($Timeout*1000)
        if($timedOut){$process.Kill($true);$process.WaitForExit()}
        [IO.File]::WriteAllText($Log,$out.GetAwaiter().GetResult()+"`n"+$err.GetAwaiter().GetResult(),$taskUtf8)
        return [pscustomobject]@{exitCode=if($timedOut){124}else{$process.ExitCode};timedOut=$timedOut;log=$Log;elapsedSeconds=$watch.Elapsed.TotalSeconds}
    }finally{$process.Dispose()}
}
function Get-EvalSources([string]$Game){
    $queue=[Collections.Generic.Queue[string]]::new();$queue.Enqueue($Game)
    while($queue.Count){
        foreach($item in Get-ChildItem -LiteralPath $queue.Dequeue() -Force){
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Game sources contain a redirected path.'}
            if($item.PSIsContainer){if($item.Name -notin @('bin','obj','.build','.git')){$queue.Enqueue($item.FullName)}}
            elseif($item.Name -notmatch '^packages\.binary-.*\.lock\.json$'){$item.FullName}
        }
    }
}
function Get-EvalChanges($State){
    $current=@{};foreach($file in Get-EvalSources $State.game){$current[[IO.Path]::GetRelativePath($State.game,$file).Replace('\','/')]=$file}
    $paths=@(@($current.Keys)+@($State.initialSources.Keys)|Sort-Object -Unique)
    $changed=0;$added=0;$removed=0;$binary=0
    foreach($path in $paths){
        $old=Join-Path $taskRun ('baseline/'+$path);$new=$current[$path]
        if($new -and $State.initialSources.Contains($path) -and (Get-EvalHash $new) -ceq $State.initialSources[$path]){continue}
        $changed++
        if(-not(Test-Path -LiteralPath $old)){$old=Join-Path $taskRun 'empty'}
        if(-not $new){$new=Join-Path $taskRun 'empty'}
        $diff=@(& git diff --no-index --numstat -- $old $new 2>$null)
        if($LASTEXITCODE -gt 1){throw 'Cannot measure source diff.'}
        foreach($line in $diff){if($line -match '^(\d+)\s+(\d+)\s+'){$added+=[int]$Matches[1];$removed+=[int]$Matches[2]}elseif($line -match '^-\s+-\s+'){$binary++}}
    }
    return @{files=$changed;linesAdded=$added;linesRemoved=$removed;binaryFiles=$binary}
}
function Save-EvalResult($State,$Checks,[string]$Status){
    $now=[DateTimeOffset]::UtcNow
    # ConvertFrom-Json may materialize an ISO string as DateTime. Cast without a lossy culture-specific string roundtrip.
    $started=[DateTimeOffset]$State.startedAt
    $result=[ordered]@{schemaVersion=1;runId=$taskKey;taskId=$Task;purpose=$State.purpose;status=$Status
        startedAt=$started.ToUniversalTime().ToString('O');endedAt=$now.ToString('O');elapsedSeconds=($now-$started).TotalSeconds
        completed=$State.completed;checks=$Checks;buildFailures=$State.buildFailures;buildAttempts=$State.buildAttempts
        checkerInvocations=$State.checkerInvocations;changedFiles=$null;linesAdded=$null;linesRemoved=$null
        humanIntervention=$State.humanIntervention;tokens=$State.tokens;tokenReason=$State.tokenReason
        manifestSha256=$State.manifestSha256;sdkManifestSha256=$State.sdkManifestSha256;workspace=$taskWorkspace
        counterScope='All Build/Check/Finish calls through this harness, including agent Check calls. Direct external builds cannot be observed.'}
    try{$changes=Get-EvalChanges $State;$result.changedFiles=$changes.files;$result.linesAdded=$changes.linesAdded;$result.linesRemoved=$changes.linesRemoved;$result.binaryChangedFiles=$changes.binaryFiles}
    catch{$result.changeMeasurementError=$_.Exception.Message}
    Write-EvalJson (Join-Path $taskRun 'result.json') $result
    Write-EvalJson (Join-Path $taskWorkspace 'result.json') $result
    Write-EvalJson $taskStatePath $State
    return $result
}

if($Action -ceq 'Prepare'){
    if(Test-Path -LiteralPath $taskWorkspace){throw 'Workspace must be a new directory; nothing is overwritten or deleted.'}
    if(Test-Path -LiteralPath $taskRun){throw 'A run for this workspace already exists.'}
    # Keep editable games separate from engine inputs and trusted evaluator state.
    Assert-EvalPath $taskWorkspace (Join-Path $taskRoot 'artifacts')
    if($taskWorkspace.Equals($taskHome,[StringComparison]::OrdinalIgnoreCase) -or $taskWorkspace.StartsWith($taskHome+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Workspace cannot be inside trusted evaluator storage.'}
    $manifest=Read-EvalManifest
    if(-not $Sdk){
        $ancestor=$taskRoot
        while($ancestor -and -not(Test-Path -LiteralPath (Join-Path $ancestor 'artifacts/engine-sdk/current.json'))){$ancestor=[IO.Path]::GetDirectoryName($ancestor)}
        if(-not $ancestor){throw 'Select the published SDK with -Sdk or publish artifacts/engine-sdk/current.json.'}
        $Sdk=(Get-Content -LiteralPath (Join-Path $ancestor 'artifacts/engine-sdk/current.json') -Raw|ConvertFrom-Json).sdk
    }
    $Sdk=[IO.Path]::GetFullPath($Sdk);$sdkManifestPath=Join-Path $Sdk 'binary-sdk.json'
    $sdkHash=Get-EvalHash $sdkManifestPath
    $sdkManifest=Get-Content -LiteralPath $sdkManifestPath -Raw | ConvertFrom-Json -AsHashtable
    . (Join-Path $Sdk 'dotnet-host.ps1');$dotnet=Resolve-BinarySdkDotnet -SdkRoot $Sdk
    $null=[IO.Directory]::CreateDirectory($taskRun);$null=[IO.Directory]::CreateDirectory($taskWorkspace)
    $sourceFree=Join-Path $taskRoot ('artifacts/es/'+$sdkHash.Substring(0,12))
    if(-not(Test-Path -LiteralPath $sourceFree)){
        $null=[IO.Directory]::CreateDirectory($sourceFree)
        # Copy exactly the signed-by-hash build payload; sources/ is never copied.
        foreach($file in $sdkManifest.files){
            $source=Join-Path $Sdk $file.path;$target=Join-Path $sourceFree $file.path
            Assert-EvalPath $source $Sdk;Assert-EvalPath $target $sourceFree
            if((Get-EvalHash $source) -cne $file.sha256 -or (Get-Item -LiteralPath $source).Length -ne $file.bytes){throw 'SDK payload differs from its manifest.'}
            $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target));[IO.File]::Copy($source,$target,$false)
        }
        [IO.File]::Copy($sdkManifestPath,(Join-Path $sourceFree 'binary-sdk.json'),$false)
    }
    if(Test-Path -LiteralPath (Join-Path $sourceFree 'sources')){throw 'Evaluation SDK must not contain reference sources.'}
    if((Get-EvalHash (Join-Path $sourceFree 'binary-sdk.json')) -cne $sdkHash){throw 'Source-free SDK manifest changed.'}
    $game=Join-Path $taskWorkspace 'Game'
    $creation=Invoke-EvalProcess 'pwsh' @('-NoProfile','-File',(Join-Path $sourceFree 'new-game.ps1'),'-Template','game-skeleton','-Name','MiniGame','-OutputDirectory',$game,'-Dotnet',$dotnet) (Join-Path $taskRun 'generate.log')
    if($creation.exitCode -ne 0){throw ('SDK game generation failed: '+$creation.log)}
    [IO.File]::Copy((Join-Path $taskRoot 'eval/minigames/shared/SkeletonRules.cs.txt'),(Join-Path $game 'GameRules.cs'),$true)
    [IO.File]::Copy((Join-Path $taskRoot 'eval/minigames/shared/EvaluationContract.cs'),(Join-Path $game 'EvaluationContract.cs'),$false)
    [IO.File]::Copy((Join-Path $taskRoot 'eval/minigames/shared/SkeletonAdapter.cs.txt'),(Join-Path $game 'MiniGame.cs'),$false)
    # Preserve the EXACT v6 empty-state defaults, outside the SDK template and thin adapter.
    # Only their initial projection is used; all ticks/updates/checkpoints/rendering use the skeleton.
    $legacy=[IO.File]::ReadAllText((Join-Path $taskRoot 'eval/minigames/shared/EmptyGame.cs.txt')).Replace('MiniGameEntry','LegacyEmptyEntry').Replace('EmptyMiniGame','LegacyEmptyGame')
    $legacy+="`npublic static class EvaluationInitialState { public static System.Collections.Generic.Dictionary<string,System.Text.Json.JsonElement> Create() { using var legacy = new LegacyEmptyGame(); using var doc = System.Text.Json.JsonDocument.Parse(legacy.Inspect()); return System.Linq.Enumerable.ToDictionary(System.Linq.Enumerable.Where(doc.RootElement.EnumerateObject(), p => p.Name != `"tick`"), p => p.Name, p => p.Value.Clone()); } }`n"
    [IO.File]::WriteAllText((Join-Path $game 'EvaluationInitialState.cs'),$legacy,$taskUtf8)
    [IO.File]::Copy((Join-Path $taskRoot ('eval/minigames/'+$Task+'/task.md')),(Join-Path $taskWorkspace 'task.md'),$false)
    [IO.File]::WriteAllText((Join-Path $taskRun 'empty'),'',$taskUtf8)
    # Capture an immutable-by-hash checker snapshot outside the editable workspace.
    foreach($file in $manifest.files){$copy=Join-Path $taskRun ('frozen/'+$file.path);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy));[IO.File]::Copy((Join-Path $taskRoot $file.path),$copy,$false)}
    [IO.File]::Copy((Join-Path $taskRoot 'eval/minigames/manifest.json'),(Join-Path $taskRun 'manifest.json'),$false)
    $state=[ordered]@{schemaVersion=1;taskId=$Task;workspace=$taskWorkspace;game=$game;sdk=$sourceFree;dotnet=$dotnet;purpose=$Purpose
        startedAt=[DateTimeOffset]::UtcNow.ToString('O');manifestSha256=Get-EvalHash (Join-Path $taskRoot 'eval/minigames/manifest.json');sdkManifestSha256=$sdkHash
        formalGpu=$Gpu.IsPresent;buildAttempts=0;buildFailures=0;checkerInvocations=0;initialSources=@{};attempts=@();humanIntervention='Unknown';tokens=$null;tokenReason=$TokenReason;completed=$false}
    Write-EvalJson $taskStatePath $state
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'eval-workspace-tools.ps1') -StatePath $taskStatePath
    if($LASTEXITCODE){throw 'Workspace check entry installation failed.'}
    $initial=@{}
    foreach($file in Get-EvalSources $game){
        $relative=[IO.Path]::GetRelativePath($game,$file).Replace('\','/');$initial[$relative]=Get-EvalHash $file
        $copy=Join-Path $taskRun ('baseline/'+$relative);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy));[IO.File]::Copy($file,$copy,$false)
    }
    $state.initialSources=$initial
    Write-EvalJson $taskStatePath $state
    Write-EvalJson (Join-Path $taskWorkspace 'run.json') @{taskId=$Task;runId=$taskKey;trustedRun=$taskRun;sdk=$sourceFree;game=$game;action='Implement task.md, then use -Action Check or -Action Finish with the original workspace.'}
    Write-Output ('Prepared empty '+$Task+' game: '+$taskWorkspace)
    exit 0
}

if(-not(Test-Path -LiteralPath $taskStatePath)){throw 'Prepare this workspace first.'}
$state=Get-Content -LiteralPath $taskStatePath -Raw | ConvertFrom-Json -AsHashtable
if($state.taskId -cne $Task -or $state.workspace -cne $taskWorkspace){throw 'Run identity mismatch.'}
if($state.completed){throw 'Run is already finished; use a new workspace.'}
Assert-EvalPath $taskWorkspace (Join-Path $taskRoot 'artifacts')
# Exclusive open prevents concurrent Check/Build calls from losing attempt counts.
$lease=[IO.File]::Open((Join-Path $taskRun 'lease'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try{
    if($Action -cne 'Build'){$state.checkerInvocations++}
    $state.humanIntervention=$HumanIntervention;$state.tokens=$Tokens;$state.tokenReason=if($null -ne $Tokens){$null}else{$TokenReason}
    $checks=[ordered]@{integrity='pending';build='not-run';headless='not-run';replay='not-run';capture='unverified: GPU check not requested'}
    Write-EvalJson $taskStatePath $state
    try{
        if((Get-EvalHash (Join-Path $taskRoot 'eval/minigames/manifest.json')) -cne $state.manifestSha256){throw 'Evaluator manifest changed since preparation.'}
        $null=Read-EvalManifest
        $frozen=Get-Content (Join-Path $taskRun 'manifest.json') -Raw | ConvertFrom-Json -AsHashtable
        if((Get-EvalHash (Join-Path $taskRun 'manifest.json')) -cne $state.manifestSha256){throw 'Frozen manifest snapshot changed.'}
        foreach($file in $frozen.files){if((Get-EvalHash (Join-Path $taskRun ('frozen/'+$file.path))) -cne $file.sha256){throw 'Frozen checker snapshot changed.'}}
        if((Get-EvalHash (Join-Path $state.sdk 'binary-sdk.json')) -cne $state.sdkManifestSha256){throw 'SDK manifest changed.'}
        if((Get-EvalHash (Join-Path $taskWorkspace 'task.md')) -cne (Get-EvalHash (Join-Path $taskRun ('frozen/eval/minigames/'+$Task+'/task.md')))){throw 'Task specification changed.'}
        if((Get-EvalHash (Join-Path $state.game 'EvaluationContract.cs')) -cne (Get-EvalHash (Join-Path $taskRun 'frozen/eval/minigames/shared/EvaluationContract.cs'))){throw 'Public evaluation contract changed.'}
        $checks.integrity='passed'
    }catch{
        $checks.integrity='failed: '+$_.Exception.Message
        $null=Save-EvalResult $state $checks 'disqualified';exit 1
    }
    $state.buildAttempts++;$attempt=Join-Path $taskRun ('attempt-'+$state.buildAttempts);$null=[IO.Directory]::CreateDirectory($attempt)
    Write-EvalJson $taskStatePath $state
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_CLI_UI_LANGUAGE='en'
    $product=Join-Path $attempt 'game'
    $build=Invoke-EvalProcess 'pwsh' @('-NoProfile','-File',(Join-Path $state.sdk 'build-game.ps1'),'-Project',$state.game,'-Runtime','CoreCLR','-OutputDirectory',$product,'-Dotnet',$state.dotnet) (Join-Path $attempt 'build.log') 300
    $attemptRecord=@{number=$state.buildAttempts;action=$Action;startedAt=[DateTimeOffset]::UtcNow.ToString('O');buildExit=$build.exitCode;buildSeconds=$build.elapsedSeconds;directory=$attempt}
    $state.attempts+=@($attemptRecord)
    $buildText=Get-Content -LiteralPath $build.log -Raw
    $warningMatch=[regex]::Match($buildText,'(?m)^\s*(\d+) Warning\(s\)')
    $checks.build=@{passed=($build.exitCode -eq 0);exitCode=$build.exitCode;timedOut=$build.timedOut;elapsedSeconds=$build.elapsedSeconds;warnings=if($warningMatch.Success){[int]$warningMatch.Groups[1].Value}else{$null};log=$build.log}
    if($build.exitCode -ne 0){$state.buildFailures++;$null=Save-EvalResult $state $checks 'failed';exit 1}
    $attemptRecord.productSha256=Get-EvalHash (Join-Path $product 'MiniGame.dll')
    $checks.build.productSha256=$attemptRecord.productSha256
    if($Action -ceq 'Build'){$null=Save-EvalResult $state $checks 'built';exit 0}
    $runner=Join-Path $taskRun 'runner'
    if(-not(Test-Path -LiteralPath (Join-Path $runner 'Runner.dll'))){
        $compile=Invoke-EvalProcess $state.dotnet @('build',(Join-Path $taskRun 'frozen/eval/minigames/shared/Runner.csproj'),'-c','Release','--configfile',(Join-Path $state.sdk 'NuGet.Config'),'--artifacts-path',(Join-Path $taskRun 'runner-build'),('-p:NuGetLockFilePath='+(Join-Path $taskRun 'runner-build/packages.lock.json')),'-o',$runner,'-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false') (Join-Path $attempt 'runner-build.log')
        if($compile.exitCode -ne 0){throw ('Evaluator infrastructure build failed: '+$compile.log)}
    }
    $env:MINIGAME_SHADERS=Join-Path $state.sdk 'shaders'
    $replay=Join-Path $taskRun ('frozen/eval/minigames/'+$Task+'/check/replay.json')
    $checkerOutput=Join-Path $attempt 'checker.json'
    $check=Invoke-EvalProcess $state.dotnet @((Join-Path $runner 'Runner.dll'),(Join-Path $product 'MiniGame.dll'),$replay,$checkerOutput,$Gpu.IsPresent.ToString().ToLowerInvariant()) (Join-Path $attempt 'checker.log') 30
    $attemptRecord.checkerExit=$check.exitCode
    if(Test-Path -LiteralPath $checkerOutput){
        $observed=Read-EvaluationEvidence $checkerOutput $check.timedOut
        $checks.headless=@{passed=($observed.cases.Count -gt 0 -and @($observed.cases | Where-Object {($_.ticks -as [long]) -le 0 -or ($_.error -and $_.error -notlike 'EXPECT_*') -or $_.disposeError}).Count -eq 0);cases=$observed.cases;error=$observed.error}
    }else{$checks.headless=@{passed=$false;error='No checker output; crash or timeout.'}}
    $checks.replay=@{passed=($check.exitCode -eq 0);exitCode=$check.exitCode;timedOut=$check.timedOut;elapsedSeconds=$check.elapsedSeconds;productSha256=$attemptRecord.productSha256;output=$checkerOutput}
    if($Gpu){$checks.capture=if($check.exitCode -eq 0){'passed: representative nonblack/nonsolid capture'}else{'not passed or not reached; see case evidence'}}
    $state.completed=($Action -ceq 'Finish')
    $status=if($check.exitCode -eq 0){'passed'}else{'failed'}
    $result=Save-EvalResult $state $checks $status
    Write-Output ($result|ConvertTo-Json -Depth 8)
    exit $(if($status -ceq 'passed'){0}else{1})
}catch{
    $checks.infrastructureError=$_.Exception.Message
    $null=Save-EvalResult $state $checks 'infrastructure-error'
    throw
}finally{$lease.Dispose()}
