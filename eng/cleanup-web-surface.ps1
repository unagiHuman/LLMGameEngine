[CmdletBinding()]param([string]$ArtifactRoot='artifacts/instant-game-web-surface-20261021')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=Join-Path $taskRoot $ArtifactRoot
$taskProof=Get-Content (Join-Path $taskEvidence 'completion.json') -Raw|ConvertFrom-Json
if($taskProof.status-cne'passed'){throw 'Completed verification required'}
foreach($taskFile in $taskProof.sourceHashes){if((Get-FileHash (Join-Path $taskRoot $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw ('Source changed: '+$taskFile.path)}}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskOld=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer-v1/report.json')
foreach($taskRun in $taskOld.runs){$taskManifest=Get-Content (Join-Path $taskRun.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json;foreach($taskFile in $taskManifest.files|Where-Object path -Like '*.cs'){if((Get-FileHash (Join-Path $taskRun.game $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Retain edited old game'}}}
$taskFailureDirectory=Join-Path $taskEvidence 'failures';$null=New-Item -ItemType Directory -Path $taskFailureDirectory -Force
Copy-Item -LiteralPath (Join-Path $taskEvidence 'EngineSdk-v1/binary-sdk.json') -Destination (Join-Path $taskFailureDirectory 'sdk-v1-manifest.json')
Copy-Item -LiteralPath (Join-Path $taskEvidence 'EngineSdk-v1/shaders/browser-surface/surface.dpv') -Destination (Join-Path $taskFailureDirectory 'sdk-v1-surface.dpv')
Copy-Item -LiteralPath (Join-Path $taskEvidence 'preflight-products-v11/surface.dpv') -Destination (Join-Path $taskFailureDirectory 'preflight-default-mismatch.dpv')
$taskTargets=[Collections.Generic.List[string]]::new()
foreach($taskPath in @('EngineSdk-v1','preflight','tool','fixed-preflight')){$taskTargets.Add((Join-Path $taskEvidence $taskPath))}
$taskTargets.Add($taskOld.consumer)
foreach($taskPath in Get-ChildItem -LiteralPath $taskEvidence -Directory|Where-Object Name -Match '^preflight-products-v\d+$'){$taskTargets.Add($taskPath.FullName)}
foreach($taskReportName in @('consumer-v1','consumer-v2')){$taskReport=Get-Content (Join-Path $taskEvidence ($taskReportName+'/report.json')) -Raw|ConvertFrom-Json;foreach($taskCache in @($taskReport.runs.emscriptenCache|Select-Object -Unique)){if(-not$taskCache.StartsWith((Join-Path $taskRoot '.cache/e7-surface-'),[StringComparison]::OrdinalIgnoreCase)){throw 'Cache path'};$taskTargets.Add($taskCache)}}
foreach($taskStage in @('e726fd752f7a460888c757a2619a25e3','1c5de7e1591e4aa693cd6514d8aed604')){
    $taskStageRoot=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$taskStage)
    foreach($taskObj in Get-ChildItem -LiteralPath $taskStageRoot -Directory -Filter obj -Recurse){$taskTargets.Add($taskObj.FullName)}
    foreach($taskPart in @('browser-surface/build','browser-surface/tool','browser-surface/fixed','browser-surface/products/native-cook','browser-surface/products/web-cache')){$taskTargets.Add((Join-Path $taskStageRoot $taskPart))}
}
$taskProtected=@([IO.Path]::GetFullPath($taskProof.sdk),[IO.Path]::GetFullPath($taskProof.consumer))
$taskPlanned=[Collections.Generic.List[object]]::new()
foreach($taskTarget in @($taskTargets|Sort-Object -Unique)){
    if(-not(Test-Path -LiteralPath $taskTarget)){continue}
    $taskFull=[IO.Path]::GetFullPath((Resolve-Path -LiteralPath $taskTarget).ProviderPath)
    if(-not$taskFull.StartsWith($taskRoot+'\',[StringComparison]::OrdinalIgnoreCase)-or$taskProtected.Where({$taskFull.StartsWith($_,[StringComparison]::OrdinalIgnoreCase)}).Count){throw ('Protected path: '+$taskFull)}
    for($taskParent=$taskFull;$taskParent.Length-ge$taskRoot.Length;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Reparse ancestor'};if($taskParent-ieq$taskRoot){break}}
    $taskEntries=@(Get-ChildItem -LiteralPath $taskFull -Recurse -Force)
    if(@($taskEntries|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Reparse child'}
    $taskFiles=@($taskEntries|Where-Object {-not$_.PSIsContainer});$taskPlanned.Add([ordered]@{path=$taskFull;files=$taskFiles.Count;bytes=($taskFiles|Measure-Object Length -Sum).Sum})
}
# Remove descendants from a selected parent; count every file only once.
$taskSelected=@($taskPlanned|Where-Object {$taskCandidate=$_; -not@($taskPlanned|Where-Object {$_.path-ne$taskCandidate.path-and$taskCandidate.path.StartsWith($_.path+'\',[StringComparison]::OrdinalIgnoreCase)}).Count})
$taskAllProcesses=@(Get-CimInstance Win32_Process)
foreach($taskTarget in $taskSelected){if(@($taskAllProcesses|Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskTarget.path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Active target: '+$taskTarget.path)}}
$taskSelected|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskEvidence 'cleanup-plan.json') -Encoding utf8
foreach($taskTarget in $taskSelected){Remove-Item -LiteralPath $taskTarget.path -Force -Recurse -ErrorAction Stop}
$taskTotalFiles=0L;$taskTotalBytes=0L;foreach($taskTarget in $taskSelected){$taskTotalFiles+=$taskTarget.files;$taskTotalBytes+=$taskTarget.bytes}
[ordered]@{status='completed';observedUtc=[DateTimeOffset]::UtcNow.ToString('o');targets=$taskSelected;files=$taskTotalFiles;logicalBytes=$taskTotalBytes;freeBytes=(Get-PSDrive C).Free;preserved=@('EngineSdk-v2','consumer-v2 S/G/B','source','final evidence','small failure logs and DPV');scope='Private obsolete products and caches only; shared toolchain and needed NuGet cache retained. Logical sizes differ from physical recovery.'}|ConvertTo-Json -Depth 8|Set-Content (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output (Join-Path $taskEvidence 'cleanup.json')
