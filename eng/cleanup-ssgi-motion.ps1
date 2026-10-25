[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-motion-20261023'
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
. (Join-Path $PSScriptRoot 'sdk-temp-workspace.ps1')
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded'}
$taskComplete=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json')
if($taskComplete.status-cne'passed'-or$taskReport.status-cne'passed'){throw 'Final three-runtime / GPU / browser / input acceptance required'}
$taskStageIds=@(Get-ChildItem -LiteralPath $taskBase -Filter 'sdk-v*.log' -File|ForEach-Object{[regex]::Matches([IO.File]::ReadAllText($_.FullName),'binary-sdk-export[\\/]([a-f0-9]{32})[\\/]')|ForEach-Object{$_.Groups[1].Value}}|Sort-Object -Unique)
$taskStages=@($taskStageIds|ForEach-Object{Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)})
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path)
 if(-not$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$absolute-cnotin$taskStages){throw ('Outside task scope: '+$absolute)}
 for($ancestor=$absolute;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if(Test-Path -LiteralPath $absolute -PathType Container){if(@(Get-ChildItem -LiteralPath $absolute -Recurse -Force|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
 return $absolute
}
$taskFailure=Assert-TaskPath (Join-Path $taskBase 'failures');$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($name in @('EngineSdk-v3','EngineSdk-v4','EngineSdk-v5','EngineSdk-v6')){$from=Join-Path $taskBase ($name+'/binary-sdk.json');if(Test-Path -LiteralPath $from){Copy-Item -LiteralPath $from -Destination (Join-Path $taskFailure ($name+'-manifest.json'))}}
$taskPreserve=@(
 @('EngineSdk-v4/tools/ssgi-motion/Desktop.cs','Desktop-sdk-v4.cs'),
 @('EngineSdk-v4/sources/src/Engine.Rendering/ScreenSpaceGlobalIlluminationTemporal.cs','temporal-before-representative.cs'),
 @('EngineSdk-v5/tools/ssgi-motion/web/gpu-scene.mjs','gpu-scene-sdk-v5.mjs'),
 @('EngineSdk-v5/sources/src/Engine.Rendering.WebGpu/webgpu-authoring.mjs','authoring-before-semantic-frame.mjs'))
foreach($pair in $taskPreserve){$from=Join-Path $taskBase $pair[0];if(Test-Path -LiteralPath $from){Copy-Item -LiteralPath $from -Destination (Join-Path $taskFailure $pair[1])}}
$taskSource=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v6/sources');$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit')
if(Test-Path -LiteralPath $taskSource){if(Test-Path -LiteralPath $taskAudit){throw 'Audit already exists'};Move-Item -LiteralPath $taskSource -Destination $taskAudit}
$taskState=Get-Content -LiteralPath (Join-Path $taskBase 'work-state.json') -Raw|ConvertFrom-Json
$taskOldTemp=[IO.Path]::GetFullPath($taskState.oldTemp)
if(Test-Path -LiteralPath $taskOldTemp){
 [SdkTempCleanup]::Validate($taskOldTemp,[IO.Path]::GetTempPath())
 $taskOwner=Get-Content -LiteralPath (Join-Path $taskOldTemp '.sdk-verification-workspace.json') -Raw|ConvertFrom-Json
 if($taskOwner.root-cne$taskOldTemp){throw 'Old temp owner mismatch'}
 $from=Join-Path $taskOldTemp 'G/CoreCLR/Desktop.cs';if(Test-Path -LiteralPath $from){Copy-Item -LiteralPath $from -Destination (Join-Path $taskFailure 'Desktop-sdk-v3.cs')}
 $taskOldResult=Remove-SdkTempDirectory -Root $taskOldTemp
 $taskOldResult|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskBase 'old-temp-cleanup.json') -Encoding utf8
 if($taskOldResult.Status-cne'Deleted'){throw ('Old temp retained: '+$taskOldResult.Reason)}
}
$taskPaths=@('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4','EngineSdk-v5','EngineSdk-v6','preflight/bin','preflight/obj','preflight-full/bin','preflight-full/obj','motion-debug-cook','motion-debug-cook.work','motion-debug-cook-v2','motion-debug-cook-v2.work','motion-debug-cook-v3','motion-debug-cook-v3.work','diagnostic-browser/driver/profile','diagnostic-browser-v2/driver/profile','failures/browser-sdk-v5/driver/profile','accepted-browser/driver/profile')|ForEach-Object{Join-Path $taskBase $_}
foreach($old in @('consumer-v2')){foreach($runtime in Get-ChildItem -LiteralPath (Join-Path $taskBase $old) -Directory -Filter 'consumer-runtime-*' -ErrorAction SilentlyContinue){$taskPaths+=$runtime.FullName}}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
$taskPaths+=$taskStages
$taskDeleted=[Collections.Generic.List[object]]::new();$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID)
foreach($candidate in $taskPaths|Select-Object -Unique){
 $path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue}
 if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Task path in use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Recurse -Force -File);$bytes=($files|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $path -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemps=@(Get-ChildItem -LiteralPath $taskBase -Filter '*temp*cleanup*.json' -File -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted|Group-Object Root|ForEach-Object{$_.Group|Select-Object -Last 1})
$taskWorkspaceBytes=($taskDeleted.ToArray()|ForEach-Object{[double]$_['logicalBytes']}|Measure-Object -Sum).Sum
$taskTempBytes=($taskTemps|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskWorkspaceBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskWorkspaceBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemps;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only task-private intermediate SDKs, compiler/cache stages and recorded Temp roots. Final source-free SDK/G/B, audit source, original failure records and image/quality evidence retained. Logical deletions include copy-then-delete relocation and are not a physical disk saving measurement.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
