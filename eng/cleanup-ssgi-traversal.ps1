[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-traversal-20261023'
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json')
$taskCompletion=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskCompletion.status-cne'passed'){throw 'Complete acceptance required'}
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path)
 $valid=$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
 foreach($id in @('f919c3614d26423cba0dabca77c49d8c','9954b282a8b64fdb8aa007ef24a05c4d','463fdb1923cc4bdba4cd27e8fcbfb729','35921206e3d94d7fa3884b8b3e9fcfea')){if($absolute-ieq(Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id))){$valid=$true}}
 if(-not$valid){throw ('Outside task scope: '+$absolute)}
 for($ancestor=$absolute;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if(Test-Path -LiteralPath $absolute -PathType Container){if(@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
 return $absolute
}
$taskFailure=Assert-TaskPath (Join-Path $taskBase 'failures');$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($name in @('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4')){Copy-Item -LiteralPath (Join-Path $taskBase ($name+'/binary-sdk.json')) -Destination (Join-Path $taskFailure ($name+'-manifest.json'))}
foreach($pair in @(@('EngineSdk-v1/sources/src/Engine.Rendering/ScreenSpaceHierarchicalRay.cs','ray-v1.cs'),@('EngineSdk-v2/sources/src/Engine.Rendering/ScreenSpaceHierarchicalRay.cs','ray-v2.cs'),@('EngineSdk-v1/tools/ssgi-traversal/Desktop.cs','desktop-unavailable-timing-v1.cs'))){Copy-Item -LiteralPath (Join-Path $taskBase $pair[0]) -Destination (Join-Path $taskFailure $pair[1])}
Copy-Item -LiteralPath (Join-Path $taskBase 'EngineSdk-v3/sources/src/Engine.Rendering/ScreenSpaceHierarchicalRay.cs') -Destination (Join-Path $taskFailure 'ray-package-overflow-v3.cs')
$taskRejected=Assert-TaskPath (Join-Path $taskBase 'consumer-v2/consumer-runtime-ws7-17a25441/B/CoreCLR.render.work/native/cook-0013')
Copy-Item -LiteralPath $taskRejected -Destination (Join-Path $taskFailure 'package-overflow-v3') -Recurse
$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit');if(Test-Path -LiteralPath $taskAudit){throw 'Audit already exists'}
$taskSources=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v4/sources');Move-Item -LiteralPath $taskSources -Destination $taskAudit
$taskPaths=@('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4','legacy-plan/bin','legacy-plan/obj','preflight/bin','preflight/obj','device-probe/bin','device-probe/obj','preflight-cook-v4','preflight-cook-v4.work','preflight-browser/driver/profile','accepted-browser/driver/profile')|ForEach-Object{Join-Path $taskBase $_}
foreach($oldConsumer in @('consumer-v1','consumer-v2')){foreach($directory in Get-ChildItem -LiteralPath (Join-Path $taskBase $oldConsumer) -Directory -Filter 'consumer-runtime-*'){$taskPaths+=$directory.FullName}}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
foreach($id in @('f919c3614d26423cba0dabca77c49d8c','9954b282a8b64fdb8aa007ef24a05c4d','463fdb1923cc4bdba4cd27e8fcbfb729','35921206e3d94d7fa3884b8b3e9fcfea')){$taskPaths+=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id)}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){$path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue};if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Task path in use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $path -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -File -Filter '*temp*cleanup*.json' -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskWorkspaceBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskWorkspaceBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskWorkspaceBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only this traversal task private intermediates. Final source-free SDK/G/B, audit sources, failure originals and GPU/image evidence retained. Logical deletion includes copy-then-delete Temp relocation and is not a physical free-space measurement.'}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
