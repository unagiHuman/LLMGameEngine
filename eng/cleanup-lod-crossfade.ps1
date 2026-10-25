[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-lod-crossfade-20261022'
if((Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Successful verification required'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json')
$taskOld=Read-SdkConsumerReport (Join-Path $taskBase 'consumer/report.json')
$taskStages=@('ce0accb5b5bb4632a5a89ed122747311','cc5416160c5e4e8ca25906152b97bbb4','9784039a0c8c482ea162337b64c98944')|ForEach-Object {Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
$taskFailure=Join-Path $taskBase 'failures/initial-sdk';$null=[IO.Directory]::CreateDirectory($taskFailure)
# Preserve the rejected export's changed controller snapshot and small diagnostics.
foreach($taskSource in @('sources/src/Engine.Rendering/RenderSceneLodCrossfadeState.cs','templates/browser-surface/SceneVerification.cs.template')){
 $taskFrom=Join-Path $taskBase ('EngineSdk/'+$taskSource)
 if(Test-Path -LiteralPath $taskFrom){$taskTo=Join-Path $taskFailure $taskSource;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskFrom -Destination $taskTo}
}
$taskWebFailure=Join-Path $taskBase 'failures/web-varying';$null=[IO.Directory]::CreateDirectory($taskWebFailure)
foreach($taskSource in @('binary-sdk.json','sources/src/Engine.Rendering/MaterialGBufferAuthoring.cs','sources/src/Engine.Rendering.WebGpu.Cook/WebGpuGBufferAuthoring.cs','templates/browser-surface/web/main.mjs')){
 $taskFrom=Join-Path $taskBase ('EngineSdk-v2/'+$taskSource)
 if(Test-Path -LiteralPath $taskFrom){$taskTo=Join-Path $taskWebFailure $taskSource;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskFrom -Destination $taskTo}
}
$taskBadWasm=$taskOld.runs|Where-Object runtime -CEQ Wasm
Get-ChildItem -LiteralPath (Join-Path $taskBadWasm.product 'render/web/plan') -Filter 'gbuffer-vertex-*' -File|Copy-Item -Destination $taskWebFailure
$taskPaths=@('EngineSdk','EngineSdk-v2','prototype/bin','prototype/obj','prototype/render.work','prototype/render/.work','browser-driver/profile','preflight/product','preflight/product/render.work','preflight/browser-driver/profile','preflight-v2/product','preflight-v2/browser-driver/profile','final-browser/browser-driver/profile')|ForEach-Object {Join-Path $taskBase $_}
$taskPaths+=$taskStages
$taskPaths+=Join-Path $taskOld.consumer 'S';$taskPaths+=Join-Path $taskOld.consumer 'B'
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
$taskTemp=0L;foreach($taskConsumer in @('consumer','consumer-v3')){foreach($taskReceipt in Get-ChildItem -LiteralPath (Join-Path $taskBase $taskConsumer) -Filter 'temp-cleanup-*.json' -File){$taskClean=Get-Content -LiteralPath $taskReceipt.FullName -Raw|ConvertFrom-Json;if($taskClean.Status-cne'Deleted'){throw 'Temp retained'};$taskTemp+=[long]$taskClean.FreedBytes}}
$taskBytes=0L;foreach($taskItem in $taskDeleted){$taskBytes+=[long]$taskItem.logicalBytes}
[ordered]@{status='completed';workspaceLogicalBytes=$taskBytes;tempLogicalBytes=$taskTemp;totalLogicalBytes=$taskBytes+$taskTemp;deleted=$taskDeleted.ToArray();kept='Accepted SDK, source-free S/G/B, source and executable games, PNG/JSON evidence, small logs and binlogs. Shared caches and other tasks untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+($taskBytes+$taskTemp)+' logical bytes including Temp')
