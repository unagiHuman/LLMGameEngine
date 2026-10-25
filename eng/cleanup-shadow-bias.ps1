[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-shadow-bias-20261022'
foreach($taskProof in @('sdk-summary.json','quality-summary.json','windows/report.json','browser-driver/report.json','api-cook-v3/report.json','contracts.json','consumer-v3/report.json')){if((Get-Content -LiteralPath (Join-Path $taskBase $taskProof) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed proof required'}}
$taskStages=@('d1247896517a475c9b581f47ab97d86c','eff40a2e6dc9404cb859689ba14fd8f2')|ForEach-Object{Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
$taskTestObj=Join-Path $taskRoot 'tests/ReceiverPlaneShadow/obj'
function Assert-TaskPath([string]$Candidate){
 $taskPath=[IO.Path]::GetFullPath($Candidate)
 if(-not$taskPath.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cnotin$taskStages-and$taskPath-cne$taskTestObj){throw 'Outside exact cleanup scope'}
 if(-not(Test-Path -LiteralPath $taskPath)){return $taskPath}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 if(@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 return $taskPath
}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskFinal=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json');$taskPaths=@()
foreach($taskName in @('consumer','consumer-v2')){
 $taskFailed=Read-SdkConsumerReport (Join-Path $taskBase ($taskName+'/report.json'));if($taskFailed.status-cne'failed'){throw 'Expected failed prototype'}
 $taskAuthoring=Join-Path $taskFailed.consumer 'B/CoreCLR.render.work/authoring';$taskKeep=Join-Path $taskBase ('failures/'+$taskName);$null=New-Item -ItemType Directory -Path $taskKeep -Force
 if(Test-Path -LiteralPath $taskAuthoring){foreach($taskFile in Get-ChildItem -LiteralPath $taskAuthoring -File){Copy-Item -LiteralPath $taskFile.FullName -Destination $taskKeep}}
 $taskPaths+=Join-Path $taskFailed.consumer 'S';$taskPaths+=Join-Path $taskFailed.consumer 'B'
}
$taskOldSdk=Join-Path $taskBase 'EngineSdk';$taskKeep=Join-Path $taskBase 'failures/initial-sdk';$null=New-Item -ItemType Directory -Path $taskKeep -Force
foreach($taskFrom in @((Join-Path $taskOldSdk 'binary-sdk.json'),(Join-Path $taskOldSdk 'sources/src/Engine.Rendering.WebGpu.Cook/WebGpuShadowShader.cs'))){Copy-Item -LiteralPath $taskFrom -Destination $taskKeep}
foreach($taskStage in $taskStages){if(Test-Path -LiteralPath $taskStage){foreach($taskLog in Get-ChildItem -LiteralPath $taskStage -Filter '*.binlog' -File -Recurse){$taskRelative=[IO.Path]::GetRelativePath($taskStage,$taskLog.FullName);$taskTo=Join-Path $taskBase ('export-metadata/'+[IO.Path]::GetFileName($taskStage)+'/'+$taskRelative);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskLog.FullName -Destination $taskTo}}}
$taskPaths+=@('EngineSdk','prototype/bin','prototype/game','prototype/packages','prototype/cli','prototype/render','prototype/render.work','api-bin','api-cook','api-cook-v2','api-cook-v3/cache','browser-driver/profile')|ForEach-Object{Join-Path $taskBase $_}
$taskPaths+=$taskStages;$taskPaths+=$taskTestObj
foreach($taskRun in $taskFinal.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
 $taskPath=Assert-TaskPath $taskCandidate;if(-not(Test-Path -LiteralPath $taskPath)){continue}
 if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Path in use: '+$taskPath)}
 $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -File -Recurse -Force);$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskTempBytes=0L;foreach($taskName in @('consumer','consumer-v2','consumer-v3')){foreach($taskReceipt in Get-ChildItem -LiteralPath (Join-Path $taskBase $taskName) -Filter 'temp-cleanup-*.json' -File){$taskTemp=Get-Content -LiteralPath $taskReceipt.FullName -Raw|ConvertFrom-Json;if($taskTemp.Status-cne'Deleted'){throw 'Temp cleanup incomplete'};$taskTempBytes+=[long]$taskTemp.FreedBytes}}
$taskBytes=0L;$taskCount=0L;foreach($taskRow in $taskDeleted){$taskBytes+=[long]$taskRow.logicalBytes;$taskCount+=[long]$taskRow.files}
[ordered]@{status='completed';workspaceFiles=$taskCount;workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();kept='Final EngineSdk-v2 and source-free S/G/B, game sources, failed game sources and authoring inputs, shader proof WGSL, logs/binlogs, PNG/JSON. Shared caches and other tasks untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskBytes+' workspace bytes; Temp '+$taskTempBytes+'; total '+($taskBytes+$taskTempBytes))
