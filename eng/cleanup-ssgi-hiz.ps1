[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-hiz-20261023'
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v2/report.json')
$taskCompletion=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskCompletion.status-cne'passed'){throw 'Complete acceptance required'}
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path)
 $valid=$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
 foreach($id in @('87d02f2e118747f496cb44b78860beb8','5e17c96ac5ba4bfa882b0a4fc1335ce6','3b94f7c7e88c4b14aebdaa17bd82df77')){if($absolute-ieq(Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id))){$valid=$true}}
 if(-not$valid){throw ('Outside task scope: '+$absolute)}
 for($ancestor=$absolute;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if(Test-Path -LiteralPath $absolute -PathType Container){if(@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
 return $absolute
}
$taskFailure=Assert-TaskPath (Join-Path $taskBase 'failures');$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($name in @('EngineSdk-v2','EngineSdk-v3')){Copy-Item -LiteralPath (Join-Path $taskBase ($name+'/binary-sdk.json')) -Destination (Join-Path $taskFailure ($name+'-manifest.json'))}
foreach($pair in @(@('EngineSdk-v2/sources/src/Engine.Rendering/ScreenSpaceGlobalIllumination.cs','before-fusion.cs'),@('EngineSdk-v2/tools/ssgi-hiz/web/main.mjs','before-scene-count-fix.mjs'))){Copy-Item -LiteralPath (Join-Path $taskBase $pair[0]) -Destination (Join-Path $taskFailure $pair[1])}
$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit');if(Test-Path -LiteralPath $taskAudit){throw 'Audit already exists'}
$taskSources=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v3/sources');Move-Item -LiteralPath $taskSources -Destination $taskAudit
$taskPaths=@('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','legacy-plan/bin','legacy-plan/obj','preflight-browser/driver/profile','accepted-browser/driver/profile')|ForEach-Object{Join-Path $taskBase $_}
foreach($directory in Get-ChildItem -LiteralPath (Join-Path $taskBase 'consumer-v1') -Directory -Filter 'consumer-runtime-*'){$taskPaths+=$directory.FullName}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
foreach($id in @('87d02f2e118747f496cb44b78860beb8','5e17c96ac5ba4bfa882b0a4fc1335ce6','3b94f7c7e88c4b14aebdaa17bd82df77')){$taskPaths+=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id)}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){$path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue};if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Task path in use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $path -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -File -Filter '*temp*cleanup*.json' -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskWorkspaceBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskWorkspaceBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskWorkspaceBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only this Hi-Z task private intermediates. Final source-free SDK/G/B, audit sources, failure originals and GPU/image evidence retained. Logical deletion includes copy-then-delete Temp relocation and is not a physical free-space measurement.'}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
