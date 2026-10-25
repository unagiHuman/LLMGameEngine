[CmdletBinding()]param()
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-interval-web-20261023'
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v1/report.json');$taskCompletion=Get-Content (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskCompletion.status-cne'passed'-or$taskCompletion.manifestSha256-cne(Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()){throw 'Exact SDK acceptance required'}
$taskExports=@('3514a46cc9eb4c4fb82f9cebd756feb8','2e116b6317cc42f69614f1a7d5487a98','4818391eb4344dffa9fa8c54d084f24e')
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path);$valid=$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
 foreach($id in $taskExports){if($absolute-ieq(Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id))){$valid=$true}}
 if(-not$valid){throw ('Outside task: '+$absolute)}
 for($ancestor=$absolute;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if((Test-Path -LiteralPath $absolute -PathType Container)-and@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 return $absolute
}
$taskFailure=Assert-TaskPath (Join-Path $taskBase 'failures');$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($v in 1..3){$f=Join-Path $taskBase ('EngineSdk-v'+$v+'/binary-sdk.json');if(Test-Path -LiteralPath $f){Copy-Item -LiteralPath $f -Destination (Join-Path $taskFailure ('sdk-v'+$v+'-manifest.json'))}}
foreach($pair in @(@('EngineSdk-v2/sources/src/Engine.Rendering/ScreenSpaceGlobalIllumination.cs','v2-graph-order.cs'),@('EngineSdk-v2/tools/ssgi-interval-web/web/main.mjs','v2-main-check-count.mjs'))){$f=Join-Path $taskBase $pair[0];if(Test-Path -LiteralPath $f){Copy-Item -LiteralPath $f -Destination (Join-Path $taskFailure $pair[1])}}
$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit');if(Test-Path -LiteralPath $taskAudit){throw 'Audit exists'}
$taskSources=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v3/sources');Move-Item -LiteralPath $taskSources -Destination $taskAudit
$taskPaths=@();foreach($v in 1..3){$taskPaths+=Join-Path $taskBase ('EngineSdk-v'+$v)}
foreach($n in @('preflight','legacy-plan','view-oracle','device-probe')){foreach($part in @('bin','obj')){$taskPaths+=Join-Path $taskBase ($n+'/'+$part)}}
foreach($n in @('accepted-browser/driver/profile','trusted-input/profile')){$taskPaths+=Join-Path $taskBase $n}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
foreach($id in $taskExports){$taskPaths+=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id)}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){$path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue};if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('In use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum;Remove-Item -LiteralPath $path -Recurse -Force;$taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -File -Filter '*temp*cleanup*.json' -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Owned interval-web task intermediates only. Final S/G/B, source audit, failed originals, images and logs retained. Logical bytes include copy-then-delete Temp relocation, not physical free-space growth.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
