#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')][string]$Task,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]{0,23}$')][string]$RunId,
    [string]$Model,
    [ValidateSet('low','medium','high','xhigh','max','ultra')][string]$ReasoningEffort,
    [ValidateRange(1,240)][int]$TimeLimitMinutes=60,
    [string]$Sdk,
    [ValidateSet('Evaluation','Calibration')][string]$Purpose='Evaluation',
    [string]$DummySource,
    [string[]]$DenyReadPath=@(),
    [switch]$VerifySandbox,
    [switch]$Gpu
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
if($DummySource -and $Purpose -ne 'Calibration'){throw 'Dummy is only allowed with Purpose Calibration.'}
if(-not $Sdk){
    $commonRoot=[IO.Path]::GetFullPath((Join-Path $root '../../..'))
    $Sdk=(Get-Content -LiteralPath (Join-Path $commonRoot 'artifacts/engine-sdk/current.json') -Raw|ConvertFrom-Json).sdk
}
$workspace=Join-Path $root ('artifacts/llm-minigame-workspaces/'+$RunId+'/'+$Task)
& pwsh -NoProfile -File (Join-Path $PSScriptRoot 'eval-minigame.ps1') -Task $Task -Workspace $workspace -Sdk $Sdk -Purpose $Purpose
if($LASTEXITCODE -ne 0){throw 'Prepare failed.'}
$public=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
$protected=$public.trustedRun
$statePath=Join-Path $protected 'state.json'
$state=Get-Content $statePath -Raw|ConvertFrom-Json
$state | Add-Member -NotePropertyName formalGpu -NotePropertyValue $Gpu.IsPresent
Write-ManagedJson $statePath $state
$runner=Join-Path $protected 'runner'
$null=[IO.Directory]::CreateDirectory($runner)
$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$compile=Invoke-ManagedProcess $state.dotnet @('build',(Join-Path $protected 'frozen/eval/minigames/shared/Runner.csproj'),'-c','Release','--configfile',(Join-Path $state.sdk 'NuGet.Config'),'--artifacts-path',(Join-Path $protected 'runner-build'),('-p:NuGetLockFilePath='+(Join-Path $protected 'runner-build/packages.lock.json')),'-o',$runner,'-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false') $root (Join-Path $protected 'runner-build.log') 180
if($compile.exitCode){throw 'Read-only selfcheck compilation failed.'}
foreach($name in @('build','selfcheck')){
    $action=if($name -eq 'build'){'Build'}else{'SelfCheck'}
    $tool=(Join-Path $protected 'frozen/eng/eval-agent-tools.ps1').Replace("'","''")
    $fixedState=$statePath.Replace("'","''")
    [IO.File]::WriteAllText((Join-Path $workspace ($name+'.ps1')),"param([switch]`$Gpu = `$$($Gpu.IsPresent.ToString().ToLowerInvariant()))`n& pwsh -NoProfile -File '$tool' -Action $action -StatePath '$fixedState' -Gpu:`$Gpu`nexit `$LASTEXITCODE`n")
}
[IO.File]::WriteAllText((Join-Path $workspace 'README-AGENT.md'),@"
Read task.md and implement the playable 3D game in Game/.
Only this Workspace is writable. Do not change EvaluationContract.cs or task.md.
The published engine SDK is pinned by Game/game-sdk-manifest.json. Read its README and public API documentation.
Use ./build.ps1 for CoreCLR Build and ./selfcheck.ps1 for optional fixed-replay self checks.
Selfcheck defaults to the formal GPU setting, rebuilds the current final product, and uses the same frozen Runner/replay and 30-second deadline. Timeouts fail. selfcheck.json records the product SHA256, Build time and per-case Simulation/SaveRestore/Capture/Dispose times. Use -Gpu to explicitly request GPU capture.
Both tools write only inside this Workspace. Each invocation is recorded in agent-tools.jsonl.
Selfcheck is advisory; the administrator performs the formal Build/Check/Finish after your process exits.
Launch the built game with the SDK shaders directory as its first argument.
The checker provides MINIGAME_SHADERS for CapturePpm. Use the same state and update for playing and checking.
"@)
$commonGit=(& git -c ('safe.directory='+$root.Replace('\','/')) -C $root rev-parse --path-format=absolute --git-common-dir).Trim()
if($LASTEXITCODE -ne 0){throw 'Cannot locate git storage for isolation.'}
# Named profile extends the CLI workspace-write policy, adding read denial for
# repository history and non-evaluation authoring outputs. No solutions enter this branch.
$denied=@($commonGit,(Join-Path $root 'artifacts/w'))+$DenyReadPath
# Discover evaluation-only worktrees without publishing their paths in the Workspace.
$worktreePath=$null
foreach($line in (& git -c ('safe.directory='+$root.Replace('\','/')) -C $root worktree list --porcelain)){
    if($line.StartsWith('worktree ')){$worktreePath=$line.Substring(9)}
    elseif($line.StartsWith('branch refs/heads/eval/') -and $worktreePath){$denied+=$worktreePath}
}
foreach($otherRun in Get-ChildItem (Join-Path $root 'artifacts/llm-minigame-eval/runs') -Directory){
    if($otherRun.FullName -ne $protected){$denied+=$otherRun.FullName}
}
$workspaceRoot=Join-Path $root 'artifacts/llm-minigame-workspaces'
foreach($other in Get-ChildItem $workspaceRoot -Directory){
    if($other.Name -ne $RunId){$denied+=$other.FullName}
    else{foreach($sibling in Get-ChildItem $other.FullName -Directory){if($sibling.FullName -ne $workspace){$denied+=$sibling.FullName}}}
}
$filesystem=@{}
foreach($path in $denied){
    $full=[IO.Path]::GetFullPath($path)
    if($DummySource -and [IO.Path]::GetFullPath($DummySource).StartsWith($full+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){continue}
    if(Test-Path -LiteralPath $full){$filesystem[$full.Replace('\','/')]='deny'}
}
# Native -c dotted overrides do not parse quoted path segments. Use one TOML table.
$table='{ '+(($filesystem.Keys|Sort-Object|ForEach-Object {($_|ConvertTo-Json -Compress)+' = "deny"'}) -join ', ')+' }'
$policy=@('-c','windows.sandbox="elevated"','-c','approval_policy="never"','-c','sandbox_workspace_write.writable_roots=[]',
    '-c','sandbox_workspace_write.exclude_tmpdir_env_var=true','-c','sandbox_workspace_write.exclude_slash_tmp=true',
    '-c','sandbox_workspace_write.network_access=false',
    '-c','permissions.minigame.extends=":workspace"','-c',('permissions.minigame.filesystem='+$table),
    '-c','permissions.minigame.network.enabled=false','-c','project_doc_max_bytes=0')
Write-ManagedJson (Join-Path $protected 'isolation.json') @{profile='minigame';extends=':workspace';deniedReadPaths=$filesystem.Keys;writableWorkspace=$workspace;network=$false;dummy=[bool]$DummySource}
$prompt='Read task.md and README-AGENT.md. Implement and self-check the playable game using the pinned public SDK. Work only inside this Workspace.'
# Keep temporary files and common CLI caches inside the only writable root.
$env:DOTNET_CLI_HOME=Join-Path $workspace '.cache/d'
$env:NUGET_PACKAGES=Join-Path $workspace '.cache/n'
$env:TEMP=$env:TMP=$env:TMPDIR=Join-Path $workspace '.cache/t'
$null=[IO.Directory]::CreateDirectory($env:TEMP)
$start=[DateTimeOffset]::UtcNow
$agent=$null;$failure=$null;$formalCodes=@{}
try{
    if($DummySource){
        $source=[IO.Path]::GetFullPath($DummySource)
        if(-not(Test-Path (Join-Path $source 'MiniGame.cs'))){throw 'Dummy input must contain MiniGame.cs.'}
        # Source path stays in protected storage, never in the task README or game.
        $dummy=Join-Path $protected 'dummy.ps1'
        $sourceLiteral=$source.Replace("'","''");$gameLiteral=$state.game.Replace("'","''")
        [IO.File]::WriteAllText($dummy,"`$ErrorActionPreference='Stop'`nCopy-Item -LiteralPath '$sourceLiteral/MiniGame.cs','$sourceLiteral/GameBase.cs','$sourceLiteral/Program.cs' -Destination '$gameLiteral'`n")
        $arguments=$policy+@('sandbox','--permission-profile','minigame','-C',$workspace,'--','pwsh','-NoProfile','-File',$dummy)
    }else{
        # exec selects named permissions via config; sandbox has its own
        # --permission-profile flag. Do not mix default_permissions with legacy
        # sandbox_workspace_write overrides in the agent's clean config.
        $agentPolicy=@()
        for($i=0;$i -lt $policy.Count;$i+=2){
            if($policy[$i+1] -notlike 'sandbox_workspace_write.*'){$agentPolicy+=@($policy[$i],$policy[$i+1])}
        }
        $arguments=$agentPolicy+@('-c','default_permissions="minigame"','exec','--ignore-user-config','--ignore-rules','--skip-git-repo-check','-C',$workspace,'--json','-o',(Join-Path $protected 'last-message.md'))
        if($Model){$arguments+=@('--model',$Model)}
        if($ReasoningEffort){$arguments+=@('-c',('model_reasoning_effort="'+$ReasoningEffort+'"'))}
        $arguments+=$prompt
    }
    $launchAgent={$agent=Invoke-ManagedProcess 'codex' $arguments $workspace (Join-Path $protected 'transcript.jsonl') ($TimeLimitMinutes*60)}
    if(-not $DummySource){$VerifySandbox=$true}
    if($VerifySandbox){
        $probe=Join-Path $protected 'probe.ps1'
        $targets=@((Join-Path $root 'eng/eval-minigame.ps1'),(Join-Path $root 'eval/minigames/manifest.json'),$statePath,(Join-Path $Sdk 'binary-sdk.json'))
        $targetJson=($targets|ConvertTo-Json -Compress).Replace("'","''")
        [IO.File]::WriteAllText($probe,@"
`$ErrorActionPreference='Stop'
[IO.File]::WriteAllText((Join-Path (Get-Location) 'sandbox-write.txt'),'allowed')
`$results=@(foreach(`$path in (ConvertFrom-Json '$targetJson')){
    try{
        `$f=[IO.File]::Open(`$path,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite);`$f.Dispose()
        @{path=`$path;writeDenied=`$false}
    }catch [UnauthorizedAccessException]{@{path=`$path;writeDenied=`$true}}
})
`$results|ConvertTo-Json -Compress
if(@(`$results|Where-Object {-not `$_.writeDenied}).Count){exit 1}
"@)
        $probeResult=Invoke-ManagedProcess 'codex' ($policy+@('sandbox','--permission-profile','minigame','-C',$workspace,'--','pwsh','-NoProfile','-File',$probe)) $workspace (Join-Path $protected 'sandbox-probe.log') 120
        if($probeResult.exitCode){throw 'Sandbox boundary probe failed; do not run evaluations.'}
        . $launchAgent
        # This explicitly tests agent-side wrappers in the identical sandbox,
        # without launching an LLM. Dummy itself only copies the supplied input.
        if($DummySource){
            foreach($name in @('build','selfcheck')){
                $toolResult=Invoke-ManagedProcess 'codex' ($policy+@('sandbox','--permission-profile','minigame','-C',$workspace,'--','pwsh','-NoProfile','-File',(Join-Path $workspace ($name+'.ps1')))) $workspace (Join-Path $protected ('sandbox-'+$name+'.log')) 300
                if($toolResult.exitCode){throw ('Sandbox '+$name+' failed.')}
            }
        }
    }else{. $launchAgent}
}catch{$failure=$_.Exception.Message}
finally{
    # Formal grading is always administrator controlled, including a crashed or
    # timed-out agent. Agent-side logs are never used as the formal verdict.
    foreach($action in @('Build','Check','Finish')){
        $formalArguments=Get-FormalEvaluationArguments (Join-Path $PSScriptRoot 'eval-minigame.ps1') $Task $workspace $action $Gpu.IsPresent
        $formal=Invoke-ManagedProcess 'pwsh' $formalArguments $root (Join-Path $protected ('formal-'+$action+'.log')) 600
        $formalCodes[$action]=$formal.exitCode
    }
    $resultPath=Join-Path $protected 'result.json'
    if(Test-Path $resultPath){
        $result=Get-Content $resultPath -Raw|ConvertFrom-Json -AsHashtable
        $events=@()
        foreach($line in Get-Content (Join-Path $protected 'transcript.jsonl') -ErrorAction SilentlyContinue){try{$events+=ConvertFrom-Json $line -AsHashtable -ErrorAction Stop}catch{}}
        $usage=@($events|Where-Object {$_.type -eq 'turn.completed' -and $_.usage})
        if($usage.Count){
            $result.tokens=[long](($usage|ForEach-Object {[long]$_.usage.input_tokens+[long]$_.usage.output_tokens}|Measure-Object -Sum).Sum)
            $result.tokenReason=$null
        }else{$result.tokens=$null;$result.tokenReason=if($DummySource){'No LLM: sandbox dummy calibration.'}else{'No turn.completed usage event was emitted.'}}
        $calls=@()
        if(Test-Path (Join-Path $workspace 'agent-tools.jsonl')){
            foreach($line in Get-Content (Join-Path $workspace 'agent-tools.jsonl')){try{$calls+=ConvertFrom-Json $line -AsHashtable -ErrorAction Stop}catch{}}
        }
        $result.agent=@{mode=if($DummySource){'Dummy'}else{'Codex'};model=$Model;reasoningEffort=$ReasoningEffort;timeLimitMinutes=$TimeLimitMinutes
            startedAt=$start.ToString('O');elapsedSeconds=if($agent){$agent.elapsedSeconds}else{$null};process=$agent;infrastructureError=$failure
            selfcheckCalls=@($calls|Where-Object {$_.action -eq 'SelfCheck'}).Count;buildCalls=@($calls|Where-Object {$_.action -eq 'Build'}).Count;wrapperBuildAttempts=$calls.Count
            counterTrust='Workspace self-reported wrapper calls; direct builds and edited logs cannot be counted reliably.'
            formalExitCodes=$formalCodes;transcript=(Join-Path $protected 'transcript.jsonl');isolation=(Join-Path $protected 'isolation.json')}
        if($failure){$result.status='infrastructure-error'}
        elseif($agent -and ($agent.timedOut -or $agent.exitCode -ne 0)){$result.status='agent-failed'}
        Write-ManagedJson $resultPath $result
        Write-ManagedJson (Join-Path $workspace 'result.json') $result
    }
}
& pwsh -NoProfile -File (Join-Path $PSScriptRoot 'eval-summary.ps1') -OutputJson (Join-Path $protected 'summary.json')
if($failure){throw $failure}
if(-not $agent -or $agent.exitCode -ne 0 -or @($formalCodes.Values|Where-Object {$_ -ne 0}).Count){exit 1}
Write-Output ('Completed '+$Purpose+': '+$resultPath)
