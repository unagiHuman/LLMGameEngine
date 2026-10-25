[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=Join-Path $taskRoot 'artifacts/instant-game-shadow-follow-20261022'
foreach($taskName in @('consumer-v2/report.json','windows/report.json','contracts-delivered.json','browser-driver/report.json','prototype/gpu/cascade-gpu.json')){if((Get-Content -LiteralPath (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed acceptance required'}}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskRuntime=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer-v2/report.json')
$taskStage=Join-Path $taskRoot 'artifacts/binary-sdk-export/302912c5c7f442b6b19641d30ce6ae3c'
function Assert-TaskCleanupPath([string]$Candidate){
 $taskPath=[IO.Path]::GetFullPath($Candidate)
 if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cne$taskStage){throw 'Outside exact task cleanup scope'}
 if(-not(Test-Path -LiteralPath $taskPath)){return $taskPath}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 if(@(Get-ChildItem -LiteralPath $taskPath -Force -Recurse|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 return $taskPath
}
$taskPaths=@('build','tool','prototype/bin','prototype/build','prototype/obj','prototype/render.work','prototype/cook.work','prototype/cook-v2.work','prototype/profile','prototype/site','browser-driver/profile')|ForEach-Object{Join-Path $taskEvidence $_}
$taskPaths+=@($taskStage)
$taskFailed=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer/report.json');if($taskFailed.status-cne'failed'){throw 'Retained failed build required'}
$taskFailedWasm=Assert-TaskCleanupPath (Join-Path $taskFailed.consumer 'B/Wasm')
$taskKeepWasm=Join-Path $taskEvidence 'failed-wasm';$null=New-Item -ItemType Directory -Path $taskKeepWasm -Force
foreach($taskName in @('TransparencyGame.js','TransparencyGame.wasm')){$taskFrom=Join-Path $taskFailedWasm $taskName;$taskTo=Join-Path $taskKeepWasm $taskName;Copy-Item -LiteralPath $taskFrom -Destination $taskTo;if((Get-FileHash -LiteralPath $taskFrom).Hash-cne(Get-FileHash -LiteralPath $taskTo).Hash){throw 'Failed WASM retention mismatch'}}
$taskPaths+=Join-Path $taskFailed.consumer 'S'
$taskPaths+=Join-Path $taskFailed.consumer 'B'

foreach($taskRun in $taskRuntime.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskWasm=$taskRuntime.runs|Where-Object runtime -CEQ Wasm
$taskOld=Assert-TaskCleanupPath (Join-Path $taskWasm.product 'site-before-adapter')
if(Test-Path -LiteralPath $taskOld){$taskKept=Join-Path $taskEvidence 'web-before-adapter';$null=New-Item -ItemType Directory -Path $taskKept -Force;foreach($taskFile in @('main.mjs','publication.json')){Copy-Item -LiteralPath (Join-Path $taskOld $taskFile) -Destination $taskKept};$taskPaths+=$taskOld}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
 $taskPath=Assert-TaskCleanupPath $taskCandidate
 if(-not(Test-Path -LiteralPath $taskPath)){continue}
 if(@(Get-CimInstance Win32_Process|Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Path in use: '+$taskPath)}
 if($taskPath-ceq$taskStage){$taskKept=Join-Path $taskEvidence 'export-metadata';$null=New-Item -ItemType Directory -Path $taskKept -Force;Get-ChildItem -LiteralPath $taskPath -File|Where-Object Extension -In @('.log','.json')|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $taskKept}}
 $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force -File);$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskReceipts=@(Get-ChildItem -LiteralPath (Join-Path $taskEvidence 'consumer-v2') -Filter 'temp-cleanup-*.json' -File);if($taskReceipts.Count-ne1){throw 'One owned Temp receipt required'};$taskTemp=Get-Content -LiteralPath $taskReceipts[0].FullName -Raw|ConvertFrom-Json
if($taskTemp.Status-cne'Deleted'){throw 'Temp cleanup incomplete'}
$taskFirstReceipts=@(Get-ChildItem -LiteralPath (Join-Path $taskEvidence 'consumer') -Filter 'temp-cleanup-*.json' -File);if($taskFirstReceipts.Count-ne1){throw 'First cleanup receipt'};$taskFirstTemp=Get-Content -LiteralPath $taskFirstReceipts[0].FullName -Raw|ConvertFrom-Json;if($taskFirstTemp.Status-cne'Deleted'){throw 'First Temp cleanup incomplete'};$taskTempTotal=[long]$taskTemp.FreedBytes+[long]$taskFirstTemp.FreedBytes
$taskBytes=0L;$taskFiles=0L;foreach($taskRow in $taskDeleted){$taskBytes+=[long]$taskRow.logicalBytes;$taskFiles+=[long]$taskRow.files}
[ordered]@{status='completed';workspaceFiles=$taskFiles;workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTempTotal;totalLogicalBytes=$taskBytes+$taskTempTotal;deleted=$taskDeleted.ToArray();kept='Final normal SDK, source-free S/G/B, shader proof products, PNG/JSON/logs, failed verification originals. Shared tool and engine caches untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskFiles+' workspace files / '+$taskBytes+' logical bytes; Temp '+$taskTemp.FreedBytes+' bytes')
