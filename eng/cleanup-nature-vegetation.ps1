[CmdletBinding()]param([string]$TaskDirectory='artifacts/instant-game-nature-vegetation-20261024')
$ErrorActionPreference='Stop';$taskWorkspace=Split-Path $PSScriptRoot -Parent
$taskBase=[IO.Path]::GetFullPath((Join-Path $taskWorkspace $TaskDirectory))
if(-not$taskBase.StartsWith((Join-Path $taskWorkspace 'artifacts')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Task root must be inside artifacts'}
$taskCompletion=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskCompletion.status-cne'passed'){throw 'Completed verification required'}
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded; preserve the original evidence'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v2/report.json')
if((Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskCompletion.sdkManifestSha256){throw 'SDK pin changed'}
if(-not(Test-Path -LiteralPath (Join-Path $taskBase 'accepted-source-audit/source-manifest.json'))-or-not(Test-Path -LiteralPath (Join-Path $taskBase 'failed-fixtures/README.json'))){throw 'Source and failure snapshots required'}
$taskRelative=@('EngineSdk','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4','authoring-probe/bin','authoring-probe/obj','game-probe/bin','game-probe/obj','tool-probe','browser-pipeline-probe','browser-pipeline-probe-run/profile','browser-pipeline-probe-run-v2/profile','accepted-browser-final/driver/profile','trusted-input/profile','device-query-final/bin','device-query-final/obj')
foreach($taskRun in $taskReport.runs){foreach($taskSuffix in @('.render','.render.work')){$taskRelative+=[IO.Path]::GetRelativePath($taskBase,$taskRun.product+$taskSuffix)}}
$taskProcesses=Get-CimInstance Win32_Process|Where-Object {$_.CommandLine}
$taskTargets=@(foreach($taskRelativePath in $taskRelative){
 $taskPath=[IO.Path]::GetFullPath((Join-Path $taskBase $taskRelativePath))
 if(-not$taskPath.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cleanup target escapes this task'}
 if(-not(Test-Path -LiteralPath $taskPath)){continue}
 if($taskPath.StartsWith($taskReport.sdk,[StringComparison]::OrdinalIgnoreCase)){throw 'Accepted SDK is a cleanup target'}
 if($taskProcesses|Where-Object {$_.CommandLine.Contains($taskPath,[StringComparison]::OrdinalIgnoreCase)}){throw ('Active process references '+$taskPath)}
 $taskRoot=Get-Item -LiteralPath $taskPath -Force;if($taskRoot.Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected cleanup target'}
 $taskQueue=[Collections.Generic.Queue[IO.DirectoryInfo]]::new();$taskQueue.Enqueue($taskRoot);[long]$taskBytes=0;[long]$taskFiles=0
 while($taskQueue.Count){foreach($taskItem in $taskQueue.Dequeue().EnumerateFileSystemInfos()){
  if($taskItem.Attributes-band[IO.FileAttributes]::ReparsePoint){throw ('Redirected child '+$taskItem.FullName)}
  if($taskItem-is[IO.DirectoryInfo]){$taskQueue.Enqueue($taskItem)}else{$taskFiles++;$taskBytes+=$taskItem.Length}
 }}
 [ordered]@{path=$taskPath;files=$taskFiles;logicalBytes=$taskBytes}
})
# Every absolute target has been checked before the first recursive deletion.
foreach($taskTarget in $taskTargets){Remove-Item -LiteralPath $taskTarget.path -Recurse -Force}
$taskBytes=[long](($taskTargets|ForEach-Object {$_.logicalBytes}|Measure-Object -Sum).Sum)
[ordered]@{status='passed';scope='Only dated N2 task duplicates and own stopped browser profiles; accepted Source-free SDK, three products, game sources, failure logs/images and source audit retained';logicalBytes=$taskBytes;targets=$taskTargets}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Cleaned logical bytes: '+$taskBytes)
