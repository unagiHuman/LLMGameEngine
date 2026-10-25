[CmdletBinding()]param([string]$ConsumerReport='artifacts/instant-game-ssgi-importance-20261023/consumer-v3/report.json',[string]$ExportId='aae766ba738e4eb49052525af786b6c8')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=[IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/instant-game-ssgi-importance-20261023'))
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskReport=Read-SdkConsumerReport (Join-Path $taskRoot $ConsumerReport)
if($taskReport.status-cne'passed'-or-not(Test-Path -LiteralPath (Join-Path $taskBase 'completion.json'))){throw 'Completed verification required'}
if($ExportId-cnotmatch'^[a-f0-9]{32}$'){throw 'Exact export identity required'}
$taskStage=[IO.Path]::GetFullPath((Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$ExportId)))
$taskOldStage=[IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/binary-sdk-export/62c1f45a42df43b89a95a562e948dd51'))
$taskV2Stage=[IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/binary-sdk-export/5c523b67c6a945889d0981c5f6480fad'))
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path)
 if(-not($absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$absolute-ieq$taskStage-or$absolute-ieq$taskOldStage-or$absolute-ieq$taskV2Stage)){throw ('Outside this task: '+$absolute)}
 for($parent=$absolute;$parent-and$parent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$parent=[IO.Path]::GetDirectoryName($parent)){if((Test-Path -LiteralPath $parent)-and((Get-Item -LiteralPath $parent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if((Test-Path -LiteralPath $absolute -PathType Container)-and@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected descendant'}
 return $absolute
}
$taskSdkOriginal=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v3');$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit')
if(-not(Test-Path -LiteralPath $taskAudit)){throw 'Source audit must be preserved before cleanup'}
if((Get-FileHash -LiteralPath (Join-Path $taskSdkOriginal 'binary-sdk.json')).Hash-cne(Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash){throw 'SDK copy differs'}
Copy-Item -LiteralPath (Join-Path $taskSdkOriginal 'binary-sdk.json') -Destination (Join-Path $taskBase 'sdk-manifest.json')
$taskOldSdk=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v1');Copy-Item -LiteralPath (Join-Path $taskOldSdk 'binary-sdk.json') -Destination (Join-Path $taskBase 'failed-v1-sdk-manifest.json')
$taskV2Sdk=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v2');Copy-Item -LiteralPath (Join-Path $taskV2Sdk 'binary-sdk.json') -Destination (Join-Path $taskBase 'failed-v2-sdk-manifest.json')
Copy-Item -LiteralPath (Join-Path $taskBase 'v2-accepted-source-audit/source-manifest.json') -Destination (Join-Path $taskBase 'failed-v2-source-manifest.json')
$taskFailed=Assert-TaskPath (Join-Path $taskBase 'consumer-v1/consumer-runtime-ws7-b44b1449')
$taskFailedV2=Assert-TaskPath (Join-Path $taskBase 'consumer-v2/consumer-runtime-ws7-271e7aca')
$taskSmokeSummary=[ordered]@{status='passed';scope='Provisional focused debugging from SDK-v1; final evidence uses SDK-v3 and fresh caches';window=(Get-Content (Join-Path $taskBase 'smoke-v2-windows/window.json') -Raw|ConvertFrom-Json);quality=(Get-Content (Join-Path $taskBase 'smoke-v2-windows/importance-quality.json') -Raw|ConvertFrom-Json)}
if($taskSmokeSummary.window.status-cne'passed'-or$taskSmokeSummary.quality.status-cne'passed'){throw 'Provisional evidence must be inspected before reducing it'}
$taskSmokeSummary|ConvertTo-Json -Depth 10|Set-Content (Join-Path $taskBase 'smoke-v2-summary.json') -Encoding utf8
$taskV2Summary=[ordered]@{scope='SDK-v2 Windows checks before the Chrome i64 failure; final evidence is SDK-v3';sdkManifestSha256=(Get-FileHash -LiteralPath (Join-Path $taskV2Sdk 'binary-sdk.json')).Hash.ToLowerInvariant();runtimes=@{}}
foreach($runtime in @('CoreCLR','NativeAOT')){$d=Join-Path $taskBase ('v2-accepted-windows/'+$runtime);$taskV2Summary.runtimes[$runtime]=@{window=(Get-Content (Join-Path $d 'window.json') -Raw|ConvertFrom-Json);quality=(Get-Content (Join-Path $d 'importance-quality.json') -Raw|ConvertFrom-Json);gpuRejection=(Get-Content (Join-Path $d 'offscreen-rejection.json') -Raw|ConvertFrom-Json)}}
$taskV2Summary|ConvertTo-Json -Depth 12|Set-Content (Join-Path $taskBase 'v2-windows-summary.json') -Encoding utf8
$taskPaths=@($taskSdkOriginal,$taskStage,$taskOldStage,$taskV2Stage,$taskOldSdk,$taskV2Sdk,(Join-Path $taskFailed 'S'),(Join-Path $taskFailed 'B'),(Join-Path $taskFailedV2 'S'),(Join-Path $taskFailedV2 'B'),(Join-Path $taskBase 'smoke-cache'),(Join-Path $taskBase 'smoke-v2-windows'),(Join-Path $taskBase 'v2-accepted-windows'),(Join-Path $taskBase 'v2-accepted-source-audit'),(Join-Path $taskBase 'web-cook-v3'))
foreach($game in @('CoreCLR','Smoke')){foreach($part in @('bin','obj')){$taskPaths+=Join-Path $taskFailed ('G/'+$game+'/'+$part)}}
foreach($game in @('CoreCLR','NativeAOT','Wasm')){foreach($part in @('bin','obj')){$taskPaths+=Join-Path $taskFailedV2 ('G/'+$game+'/'+$part)}}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
foreach($probe in @('preflight','legacy-plan','capacity','device-probe')){foreach($part in @('bin','obj')){$taskPaths+=Join-Path $taskBase ($probe+'/'+$part)}}
$taskPaths+=Join-Path $taskBase 'accepted-browser/driver/profile'
foreach($p in @('v2-accepted-browser/driver/profile','wgsl-probe-v3/profile','wgsl-probe-v3-html/profile','wgsl-cooked-probe-v3/profile')){$taskPaths+=Join-Path $taskBase $p}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){
 $path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue}
 if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('In use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $path -Recurse -Force;$taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -File -Filter '*temp*cleanup*.json' -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only this importance task intermediates and its exact SDK export stage. Final source-free S/G/B, audit, images, measurements and failed logs retained. Logical byte accounting includes Temp relocation; not a physical free-space measurement.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
