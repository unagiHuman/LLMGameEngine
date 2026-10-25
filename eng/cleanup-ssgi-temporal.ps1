[CmdletBinding()]param()
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-temporal-20261023'
if(-not(Test-Path -LiteralPath $taskBase)){ $taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-temporal-20261023' }
. (Join-Path $taskRoot 'eng/sdk-consumer-report.ps1')
if(Test-Path -LiteralPath (Join-Path $taskBase 'cleanup.json')){throw 'Cleanup already recorded; preserve the existing receipt'}
$taskComplete=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json')
if($taskComplete.status-cne'passed'-or$taskReport.status-cne'passed'){throw 'Completed source-free acceptance required'}
$taskStageIds=@('71a35d2d1e034a77916d1325dfdf50a7','d18fc24d191544f29afbe3215ef5cfe8','c09d762633e446a2bb81a3980a15fb29','4384b7c58b39431c894073989660bdcd')
$taskStages=@($taskStageIds|ForEach-Object{Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)})
function Assert-TaskPath([string]$Path){
 $absolute=[IO.Path]::GetFullPath($Path)
 if(-not$absolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$absolute-cnotin$taskStages){throw ('Outside exact private scope: '+$absolute)}
 for($parent=$absolute;$parent-and$parent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$parent=[IO.Path]::GetDirectoryName($parent)){if((Test-Path -LiteralPath $parent)-and((Get-Item -LiteralPath $parent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
 if(Test-Path -LiteralPath $absolute -PathType Container){if(@(Get-ChildItem -LiteralPath $absolute -Force -Recurse|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
 return $absolute
}
$taskSource=Assert-TaskPath (Join-Path $taskBase 'EngineSdk-v4/sources');$taskAudit=Assert-TaskPath (Join-Path $taskBase 'accepted-source-audit')
if(Test-Path -LiteralPath $taskSource){if(Test-Path -LiteralPath $taskAudit){throw 'Audit already exists'};Move-Item -LiteralPath $taskSource -Destination $taskAudit}
$taskFailure=Join-Path $taskBase 'failures';$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($sdk in @('EngineSdk-v2','EngineSdk-v3','EngineSdk-v4')){$from=Join-Path $taskBase ($sdk+'/binary-sdk.json');if(Test-Path -LiteralPath $from){Copy-Item -LiteralPath $from -Destination (Join-Path $taskFailure ($sdk+'-manifest.json'))}}
foreach($relative in @('src/Engine.Rendering.Vulkan/RenderDeferredPipelineDefinition.cs','src/Engine.Rendering.Vulkan/RenderPipeline.cs','src/Engine.Rendering.WebGpu/webgpu-lighting.mjs')){$from=Join-Path $taskBase ('EngineSdk-v2/sources/'+$relative);if(Test-Path -LiteralPath $from){$to=Join-Path $taskFailure ('initial-source/'+$relative);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to));Copy-Item -LiteralPath $from -Destination $to}}
foreach($old in @('consumer-v1','consumer-v2')){
 $r=Read-SdkConsumerReport (Join-Path $taskBase ($old+'/report.json'))
 foreach($name in @('plan.json','scene.json')){$from=Join-Path $r.consumer ('B/CoreCLR.render/'+$name);if(Test-Path -LiteralPath $from){$to=Join-Path $taskFailure ($old+'/'+$name);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to));Copy-Item -LiteralPath $from -Destination $to}}
}
$taskPaths=@('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4','prototype/bin','prototype/obj','cook-v1.work','web-probe','final-browser/driver/profile','fixed-main-preflight/driver/profile','accepted-browser/driver/profile')|ForEach-Object{Join-Path $taskBase $_}
foreach($name in @('preflight-browser','preflight-browser-v2','preflight-browser-v3','preflight-browser-v4')){$taskPaths+=Join-Path $taskBase ($name+'/profile')}
foreach($old in @('consumer-v1','consumer-v2')){$r=Read-SdkConsumerReport (Join-Path $taskBase ($old+'/report.json'));$taskPaths+=$r.consumer}
foreach($run in $taskReport.runs){$taskPaths+=@(($run.product+'.render'),($run.product+'.render.work'),(Join-Path $run.game 'bin'),(Join-Path $run.game 'obj'))}
$taskPaths+=$taskStages
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($candidate in $taskPaths|Select-Object -Unique){
 $path=Assert-TaskPath $candidate;if(-not(Test-Path -LiteralPath $path)){continue}
 if(@($taskProcesses|Where-Object{([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Still in use: '+$path)}
 $files=@(Get-ChildItem -LiteralPath $path -Force -Recurse -File)
 if($path-cin$taskStages){foreach($file in $files|Where-Object Extension -In @('.binlog','.log')){$to=Join-Path $taskBase ('export-metadata/'+[IO.Path]::GetFileName($path)+'/'+[IO.Path]::GetRelativePath($path,$file.FullName));$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to));Copy-Item -LiteralPath $file.FullName -Destination $to}}
 $bytes=($files|Measure-Object Length -Sum).Sum;Remove-Item -LiteralPath $path -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$path;logicalBytes=$bytes;files=$files.Count})
}
$taskTemp=@(Get-ChildItem -LiteralPath $taskBase -Filter 'temp-cleanup-*.json' -File -Recurse|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json}|Where-Object Status -CEQ Deleted)
$taskWorkspaceBytes=($taskDeleted.ToArray()|ForEach-Object {[double]$_['logicalBytes']}|Measure-Object -Sum).Sum;$taskTempBytes=($taskTemp|Measure-Object FreedBytes -Sum).Sum
[ordered]@{status='passed';workspaceLogicalBytes=$taskWorkspaceBytes;ownedTempLogicalBytes=$taskTempBytes;totalLogicalBytes=$taskWorkspaceBytes+$taskTempBytes;deleted=$taskDeleted.ToArray();temp=$taskTemp;retainedSdk=$taskReport.sdk;retainedSourceAudit=$taskAudit;scope='Only this task private work and recorded Temp roots; accepted SDK/products/sources/evidence and other previews preserved.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
