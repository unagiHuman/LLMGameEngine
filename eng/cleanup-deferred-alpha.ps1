[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskEvidence=Join-Path $taskRoot 'artifacts/instant-game-deferred-alpha-20261021'
foreach($taskName in @('consumer-v2/report.json','windows/report.json','contracts.json')){if((Get-Content -LiteralPath (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed acceptance required'}}
$taskBrowser=Get-Content -LiteralPath (Join-Path $taskEvidence 'browser/010-browser-disposed.json') -Raw|ConvertFrom-Json
if(-not$taskBrowser.report.disposed-or$taskBrowser.report.gpu.resources-ne0-or$taskBrowser.report.audio.state-cne'closed'){throw 'Completed browser disposal required'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskRuntime=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer-v2/report.json')
function Assert-TaskCleanupPath([string]$Candidate){
    $taskPath=[IO.Path]::GetFullPath($Candidate)
    if(-not$taskPath.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Outside workspace'}
    if(-not(Test-Path -LiteralPath $taskPath)){return $taskPath}
    for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){
        if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}
    }
    $taskResolved=(Resolve-Path -LiteralPath $taskPath).ProviderPath
    if(-not$taskResolved.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Resolved outside workspace'}
    if(@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected subtree'}
    return $taskResolved
}
$taskPrototypeServer=Get-Content -LiteralPath (Join-Path $taskEvidence 'prototype/server.json') -Raw|ConvertFrom-Json
$taskProcess=Get-CimInstance Win32_Process -Filter ('ProcessId='+$taskPrototypeServer.pid)
if($taskProcess){if(-not([string]$taskProcess.CommandLine).Contains((Join-Path $taskEvidence 'prototype/site'))){throw 'Prototype process binding mismatch'};Stop-Process -Id $taskPrototypeServer.pid}
$taskStage=Join-Path $taskRoot 'artifacts/binary-sdk-export/eee39684565343cd9813533d506417fb'
$taskPaths=@('build','native','tool','prototype/bin','prototype/obj','prototype/render.work','prototype/site','prototype/window','consumer/consumer-runtime-ws7-55d76008')|ForEach-Object{Join-Path $taskEvidence $_}
$taskPaths+=@($taskStage)
foreach($taskRun in $taskRuntime.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskWasm=$taskRuntime.runs|Where-Object runtime -CEQ 'Wasm'
foreach($taskName in @('site-initial','site-diagnostic')){
    $taskPath=Assert-TaskCleanupPath (Join-Path $taskWasm.product $taskName)
    if(Test-Path -LiteralPath $taskPath){
        $taskKept=Join-Path $taskEvidence ('web-failures/'+$taskName);$null=[IO.Directory]::CreateDirectory($taskKept)
        foreach($taskFile in @('main.mjs','gpu-scene.mjs','publication.json')){Copy-Item -LiteralPath (Join-Path $taskPath $taskFile) -Destination $taskKept}
        $taskPaths+=$taskPath
    }
}
$taskFailed=Assert-TaskCleanupPath (Join-Path $taskEvidence 'consumer/consumer-runtime-ws7-55d76008')
if(Test-Path -LiteralPath $taskFailed){$taskKept=Join-Path $taskEvidence 'consumer/failed-game';$null=[IO.Directory]::CreateDirectory($taskKept);foreach($taskName in @('Desktop.cs','game-sdk-manifest.json')){Copy-Item -LiteralPath (Join-Path $taskFailed ('G/CoreCLR/'+$taskName)) -Destination $taskKept}}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
    $taskPath=Assert-TaskCleanupPath $taskCandidate
    if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cne$taskStage){throw 'Outside named task directories'}
    if(-not(Test-Path -LiteralPath $taskPath)){continue}
    if(@(Get-CimInstance Win32_Process|Where-Object{$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Path in use: '+$taskPath)}
    if($taskPath-ceq$taskStage){$taskKept=Join-Path $taskEvidence 'export-metadata';$null=[IO.Directory]::CreateDirectory($taskKept);Get-ChildItem -LiteralPath $taskPath -File|Where-Object Extension -In @('.log','.json')|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $taskKept}}
    $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force -File);$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskTemp=@(Get-Content -LiteralPath (Join-Path $taskEvidence 'consumer/temp-cleanup-ws7-55d76008.json') -Raw|ConvertFrom-Json;Get-Content -LiteralPath (Join-Path $taskEvidence 'consumer-v2/temp-cleanup-ws7-a47dcf29.json') -Raw|ConvertFrom-Json)
$taskBytes=0L;$taskFiles=0L;foreach($taskRow in $taskDeleted){$taskBytes+=[long]$taskRow.logicalBytes;$taskFiles+=[long]$taskRow.files}
$taskTempBytes=0L;foreach($taskRow in $taskTemp){if($taskRow.Status-cne'Deleted'){throw 'Temp cleanup incomplete'};$taskTempBytes+=[long]$taskRow.FreedBytes}
[ordered]@{status='completed';workspaceFiles=$taskFiles;workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();kept='Final normal EngineSdk, source-free S/G/B, native and browser PNG/JSON/logs, failed game and Web metadata, original small Cook products. Shared engine/tool caches untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskFiles+' workspace files / '+$taskBytes+' workspace logical bytes; Temp '+$taskTempBytes+' bytes')
