[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=Join-Path $taskRoot 'artifacts/instant-game-alpha-lights-20261022'
foreach($taskName in @('consumer-v2/report.json','windows/report.json','contracts.json','browser-driver/report.json','prototype/gpu/light-gpu.json')){if((Get-Content -LiteralPath (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed acceptance required'}}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskRuntime=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer-v2/report.json')
$taskStages=@('6ce4d51ab48a48719d7918d1a29aa96e','d80229b03fa44e89b7aef7ca134dd52c')|ForEach-Object{Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
function Assert-TaskCleanupPath([string]$Candidate){
 $taskPath=[IO.Path]::GetFullPath($Candidate)
 if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and-not($taskStages-ccontains$taskPath)){throw 'Outside exact task cleanup scope'}
 if(-not(Test-Path -LiteralPath $taskPath)){return $taskPath}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 if(@(Get-ChildItem -LiteralPath $taskPath -Force -Recurse|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 return $taskPath
}
$taskPaths=@('build','tool','prototype/bin','prototype/build','prototype/obj','prototype/render.work','prototype/profile','prototype/profile-v2','prototype/profile-v3','prototype/site','browser-driver/profile','EngineSdk')|ForEach-Object{Join-Path $taskEvidence $_}
$taskPaths+=@($taskStages)
$taskFailed=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer/report.json');if($taskFailed.status-cne'failed'){throw 'Expected retained failed proof'}
foreach($taskPart in @('S','B/CoreCLR','B/NativeAOT','B/CoreCLR.render','B/NativeAOT.render','B/CoreCLR.render.work','B/NativeAOT.render.work','B/Wasm.render.work')){$taskPaths+=Join-Path $taskFailed.consumer $taskPart}
foreach($taskRun in $taskRuntime.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskWasm=$taskRuntime.runs|Where-Object runtime -CEQ Wasm
$taskOld=Assert-TaskCleanupPath (Join-Path $taskWasm.product 'site-before-adapter')
if(Test-Path -LiteralPath $taskOld){$taskKept=Join-Path $taskEvidence 'web-before-adapter';$null=New-Item -ItemType Directory -Path $taskKept -Force;foreach($taskFile in @('main.mjs','publication.json')){Copy-Item -LiteralPath (Join-Path $taskOld $taskFile) -Destination $taskKept};$taskPaths+=$taskOld}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
 $taskPath=Assert-TaskCleanupPath $taskCandidate
 if(-not(Test-Path -LiteralPath $taskPath)){continue}
 if(@(Get-CimInstance Win32_Process|Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Path in use: '+$taskPath)}
 if($taskPath-ceq(Join-Path $taskEvidence 'EngineSdk')){Copy-Item -LiteralPath (Join-Path $taskPath 'binary-sdk.json') -Destination (Join-Path $taskEvidence 'sdk-first-candidate-manifest.json');Copy-Item -LiteralPath (Join-Path $taskPath 'web/browser-scene/engine/webgpu-sorted-alpha.mjs') -Destination (Join-Path $taskEvidence 'candidate-sorted-alpha-before-fix.mjs')}
 if($taskStages-ccontains$taskPath){$taskKept=Join-Path $taskEvidence ('export-metadata/'+[IO.Path]::GetFileName($taskPath));$null=New-Item -ItemType Directory -Path $taskKept -Force;Get-ChildItem -LiteralPath $taskPath -File|Where-Object Extension -In @('.log','.json')|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $taskKept}}
 $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force -File);$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskReceipts=@(Get-ChildItem -LiteralPath (Join-Path $taskEvidence 'consumer-v2') -Filter 'temp-cleanup-*.json' -File);if($taskReceipts.Count-ne1){throw 'One owned Temp cleanup receipt required'};$taskTemp=Get-Content -LiteralPath $taskReceipts[0].FullName -Raw|ConvertFrom-Json
if($taskTemp.Status-cne'Deleted'){throw 'Temp cleanup incomplete'}
$taskFirstTemp=Get-Content -LiteralPath (@(Get-ChildItem -LiteralPath (Join-Path $taskEvidence 'consumer') -Filter 'temp-cleanup-*.json' -File)[0].FullName) -Raw|ConvertFrom-Json;if($taskFirstTemp.Status-cne'Deleted'){throw 'First Temp cleanup incomplete'};$taskTempTotal=[long]$taskTemp.FreedBytes+[long]$taskFirstTemp.FreedBytes
$taskBytes=0L;$taskFiles=0L;foreach($taskRow in $taskDeleted){$taskBytes+=[long]$taskRow.logicalBytes;$taskFiles+=[long]$taskRow.files}
[ordered]@{status='completed';workspaceFiles=$taskFiles;workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTempTotal;totalLogicalBytes=$taskBytes+$taskTempTotal;deleted=$taskDeleted.ToArray();kept='Final normal SDK, source-free S/G/B, shader proof products, PNG/JSON/logs, failed verification originals. Shared tool and engine caches untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskFiles+' workspace files / '+$taskBytes+' logical bytes; Temp '+$taskTemp.FreedBytes+' bytes')
