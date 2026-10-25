[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-lod-hysteresis-20261022'
if((Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Successful verification required'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v2/report.json')
$taskStages=@('7cc99c97ea3e404f8225d22fb3eb2da9','acf0b591771d4818ac2320a7b7ead97f')|ForEach-Object {Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
$taskFailure=Join-Path $taskBase 'failures/initial-sdk';$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($taskSource in @('binary-sdk.json','sources/src/Engine.Rendering.WebGpu.Tool/SurfaceGameCook.cs')){Copy-Item -LiteralPath (Join-Path $taskBase ('EngineSdk/'+$taskSource)) -Destination $taskFailure}
$taskOldReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer/report.json')
$taskFailureProduct=Join-Path $taskFailure 'native-budget';$null=[IO.Directory]::CreateDirectory($taskFailureProduct)
$taskOldCore=$taskOldReport.runs|Where-Object runtime -CEQ CoreCLR
foreach($taskRelative in @('render/native/surface.dpv','render/plan.json','render/scene.json','render/reload.json')){Copy-Item -LiteralPath (Join-Path $taskOldCore.product $taskRelative) -Destination $taskFailureProduct}
$taskPaths=@('EngineSdk','prototype/bin','prototype/obj','browser-driver/profile','preflight/browser-driver/profile','preflight-v2/browser-driver/profile','preflight-v3/browser-driver/profile')|ForEach-Object {Join-Path $taskBase $_}
$taskPaths+=$taskStages;$taskPaths+=Join-Path $taskOldReport.consumer 'S';$taskPaths+=Join-Path $taskOldReport.consumer 'B'
foreach($taskRun in $taskReport.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
 $taskPath=[IO.Path]::GetFullPath($taskCandidate)
 if(-not$taskPath.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cnotin$taskStages){throw 'Outside exact cleanup scope'}
 if(-not(Test-Path -LiteralPath $taskPath)){continue}
 for($taskAncestor=$taskPath;$taskAncestor-and$taskAncestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force)
 if(@($taskItems|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('In use: '+$taskPath)}
 if($taskPath-cin$taskStages){foreach($taskLog in $taskItems|Where-Object {-not$_.PSIsContainer-and$_.Extension-in@('.binlog','.log')}){$taskTo=Join-Path $taskBase ('export-metadata/'+[IO.Path]::GetFileName($taskPath)+'/'+[IO.Path]::GetRelativePath($taskPath,$taskLog.FullName));$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskLog.FullName -Destination $taskTo}}
 $taskFiles=@($taskItems|Where-Object {-not$_.PSIsContainer});$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskTemp=0L;foreach($taskConsumer in @('consumer','consumer-v2')){foreach($taskReceipt in Get-ChildItem -LiteralPath (Join-Path $taskBase $taskConsumer) -Filter 'temp-cleanup-*.json' -File){$taskClean=Get-Content -LiteralPath $taskReceipt.FullName -Raw|ConvertFrom-Json;if($taskClean.Status-cne'Deleted'){throw 'Temp retained'};$taskTemp+=[long]$taskClean.FreedBytes}}
$taskBytes=0L;foreach($taskItem in $taskDeleted){$taskBytes+=[long]$taskItem.logicalBytes}
[ordered]@{status='completed';workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTemp;totalLogicalBytes=$taskBytes+$taskTemp;deleted=$taskDeleted.ToArray();kept='Accepted SDK, source-free S/G/B, source and executable games, PNG/JSON evidence, small logs and binlogs. Shared caches and other tasks untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+($taskBytes+$taskTemp)+' logical bytes including Temp')
