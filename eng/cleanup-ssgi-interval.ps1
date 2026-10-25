[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-interval-20261023'
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v4/report.json')
$taskCompletion=Get-Content (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskCompletion.status-cne'passed'-or$taskCompletion.manifestSha256-cne(Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()){throw 'Complete acceptance of this exact SDK required'}
$taskExports=@('ed4f51a190484e4e8392daa13086fe18','5b26c0349fd442a78c8203ba0c33c35f','ae3fe812082148d6a7c9dc478ea30c4e','65a6f71757784934ba2fc8fb88bd06e5','c12fe30779e54eec93e63bf4ea0f86bb','bfb676e3f48548ef91b99839baf14640','e5c41673bea14b3c80dc5cee61e39db2','93a30a14438b41b984507d1c51a41235','d0a08420d72c4e90a17a88a586ed7d8a')
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path);$valid=$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
 foreach($id in $taskExports){if($absolute-ieq(Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id))){$valid=$true}}
 if(-not$valid){throw ('Outside task scope: '+$absolute)}
 for($ancestor=$absolute;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if(Test-Path -LiteralPath $absolute -PathType Container){if(@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
 return $absolute
}
$taskFailure=Assert-TaskPath (Join-Path $taskBase 'failures');$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($v in 1..9){$f=Join-Path $taskBase ('EngineSdk-v'+$v+'/binary-sdk.json');if(Test-Path -LiteralPath $f){Copy-Item -LiteralPath $f -Destination (Join-Path $taskFailure ('sdk-v'+$v+'-manifest.json'))}}
foreach($pair in @(@('preflight-cook.work/native/cook-0013','package-overflow-initial'),@('preflight-cook-outlined.work/native/cook-0013','package-overflow-outline3'),@('preflight-cook-outlined5.work/native/cook-0013','package-overflow-outline5'))){$f=Assert-TaskPath (Join-Path $taskBase $pair[0]);if(Test-Path -LiteralPath $f){Copy-Item -LiteralPath $f -Destination (Join-Path $taskFailure $pair[1]) -Recurse}}
foreach($v in @(5,7,8)){
 $dest=Join-Path $taskFailure ('slow-v'+$v);$null=[IO.Directory]::CreateDirectory($dest)
 foreach($file in @('ScreenSpaceGlobalIllumination.cs','ScreenSpaceHierarchicalRay.cs','ScreenSpaceRayDepthInterval.cs','RenderViewDepthBounds.cs')){$f=Join-Path $taskBase ('EngineSdk-v'+$v+'/sources/src/Engine.Rendering/'+$file);if(Test-Path -LiteralPath $f){Copy-Item -LiteralPath $f -Destination $dest}}
 $dpv=if($v-eq5){Join-Path $taskBase 'consumer-v1/consumer-runtime-ws7-0f79dd74/B/CoreCLR/render/native/surface.dpv'}elseif($v-eq7){Join-Path $taskBase 'preflight-cook-fast/native/surface.dpv'}else{Join-Path $taskBase 'consumer-v3/consumer-runtime-ws7-0f2dfc8e/B/CoreCLR/render/native/surface.dpv'}
 if(Test-Path -LiteralPath $dpv){Copy-Item -LiteralPath $dpv -Destination $dest}
}
$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit');if(Test-Path -LiteralPath $taskAudit){throw 'Audit already exists'}
$taskSources=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v9/sources');Move-Item -LiteralPath $taskSources -Destination $taskAudit
$taskPaths=@();foreach($v in 1..9){$taskPaths+=Join-Path $taskBase ('EngineSdk-v'+$v)}
foreach($n in @('preflight','legacy-plan','device-probe','interval-oracle')){foreach($part in @('bin','obj')){$taskPaths+=Join-Path $taskBase ($n+'/'+$part)}}
foreach($n in @('preflight-cook','preflight-cook-outlined','preflight-cook-outlined5','preflight-cook-outlined8','preflight-cook-v4','preflight-cook-fast','preflight-cook-v8','preflight-cook-v9')){$taskPaths+=@((Join-Path $taskBase $n),(Join-Path $taskBase ($n+'.work')))}
foreach($n in @('preflight-tool-v8','preflight-fast-game','accepted-browser/driver/profile','accepted-browser-v9/driver/profile')){$taskPaths+=Join-Path $taskBase $n}
foreach($n in @('consumer-v1','consumer-v2','consumer-v3')){foreach($d in Get-ChildItem -LiteralPath (Join-Path $taskBase $n) -Directory -Filter 'consumer-runtime-*'){$taskPaths+=$d.FullName}}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
foreach($id in $taskExports){$taskPaths+=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$id)}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){$path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue};if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Task path in use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $path -Recurse -Force;$taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -File -Filter '*temp*cleanup*.json' -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskWorkspaceBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskWorkspaceBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskWorkspaceBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only owned interval-task intermediates. Final source-free S/G/B, audit sources, failures, logs and images retained. Logical deletion includes copy-then-delete Temp relocation, not measured physical free space.'}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
