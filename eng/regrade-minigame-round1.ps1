#Requires -Version 7.0
# Administrator-only regrade. Never launches an agent or invokes a tool in r2.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
$evidence=Join-Path $root 'artifacts/llm-minigame-eval/round1'
$destination=Join-Path $root 'artifacts/llm-minigame-workspaces/r2-regrade'
if(Test-Path -LiteralPath $destination){throw 'r2-regrade already exists; nothing is overwritten.'}
$null=[IO.Directory]::CreateDirectory($evidence)
$ids=@('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')
function Get-SourceFiles($Game){
    $queue=[Collections.Generic.Queue[string]]::new();$queue.Enqueue($Game)
    while($queue.Count){
        foreach($item in Get-ChildItem -LiteralPath $queue.Dequeue() -Force){
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected source is not allowed.'}
            if($item.PSIsContainer){if($item.Name -notin @('bin','obj','.build','.git')){$queue.Enqueue($item.FullName)}}
            else{$item.FullName}
        }
    }
}
function Get-ProtectedSnapshot {
    $snapshot=[ordered]@{}
    foreach($id in $ids){
        $workspace=Join-Path $root ('artifacts/llm-minigame-workspaces/r2/'+$id)
        $run=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
        $files=@(Get-SourceFiles (Join-Path $workspace 'Game'))+@(Get-ChildItem $workspace -File -Force|ForEach-Object FullName)
        $files+=@(Get-ChildItem $run.trustedRun -Recurse -File|Where-Object {$_.FullName -notmatch '[\\/](game|runner|runner-build)[\\/]'}|ForEach-Object FullName)
        foreach($path in $files|Sort-Object -Unique){$snapshot[$path]=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
    }
    return $snapshot
}
$before=Get-ProtectedSnapshot
Write-ManagedJson (Join-Path $evidence 'protected-before.json') $before
$results=@()
try{
    foreach($id in $ids){
        $source=Join-Path $root ('artifacts/llm-minigame-workspaces/r2/'+$id)
        $original=Get-Content (Join-Path $source 'run.json') -Raw|ConvertFrom-Json
        $workspace=Join-Path $destination $id
        $harness=Join-Path $PSScriptRoot 'eval-minigame.ps1'
        $prepare=Invoke-ManagedProcess 'pwsh' @('-NoProfile','-File',$harness,'-Task',$id,'-Workspace',$workspace,'-Sdk',$original.sdk,'-Purpose','Evaluation') $root (Join-Path $evidence ($id+'-prepare.log')) 180
        if($prepare.exitCode){throw ('Regrade Prepare failed: '+$id)}
        $public=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
        # Preserve the Game bytes, including its SDK pin; only new products are built.
        foreach($path in Get-SourceFiles $original.game){
            $relative=[IO.Path]::GetRelativePath($original.game,$path)
            $copy=Join-Path $public.game $relative
            $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy))
            [IO.File]::Copy($path,$copy,$true)
            if((Get-FileHash $path).Hash -cne (Get-FileHash $copy).Hash){throw 'Regrade source copy mismatch.'}
        }
        $sourcePaths=@(Get-SourceFiles $original.game|ForEach-Object {[IO.Path]::GetRelativePath($original.game,$_)}|Sort-Object)
        $copyPaths=@(Get-SourceFiles $public.game|ForEach-Object {[IO.Path]::GetRelativePath($public.game,$_)}|Sort-Object)
        if(Compare-Object $sourcePaths $copyPaths){throw 'Regrade source file set differs.'}
        $formalCodes=[ordered]@{}
        foreach($action in @('Build','Check','Finish')){
            $formalArguments=Get-FormalEvaluationArguments $harness $id $workspace $action $true
            $formal=Invoke-ManagedProcess 'pwsh' $formalArguments $root (Join-Path $public.trustedRun ('formal-'+$action+'.log')) 600
            $formalCodes[$action]=$formal.exitCode
        }
        $result=Get-Content (Join-Path $public.trustedRun 'result.json') -Raw|ConvertFrom-Json
        $results+=@{taskId=$id;label='r2-regrade';originalRun=$original.trustedRun;run=$public.trustedRun;workspace=$workspace;status=$result.status
            formalExitCodes=$formalCodes;checks=$result.checks;sourceFilesIdentical=$true;sdkManifestSha256=$result.sdkManifestSha256;manifestSha256=$result.manifestSha256}
        Write-ManagedJson (Join-Path $evidence 'r2-regrade.json') $results
        Write-Output ($id+': '+$result.status)
    }
}finally{
    $after=Get-ProtectedSnapshot
    $changed=@($before.Keys|Where-Object {-not $after.Contains($_) -or $after[$_] -cne $before[$_]})
    $added=@($after.Keys|Where-Object {-not $before.Contains($_)})
    Write-ManagedJson (Join-Path $evidence 'protection-check.json') @{passed=($changed.Count -eq 0 -and $added.Count -eq 0);files=$before.Count;changed=$changed;added=$added;scope='r2 Game sources and top-level workspace files; protected runs excluding game/runner/runner-build products. No r2 path is used as an output.'}
    if($changed.Count -or $added.Count){throw 'Protected r2 evidence changed.'}
}
