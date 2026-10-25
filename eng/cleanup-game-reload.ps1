$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-reload-20261021'
$taskCompletion=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskCompletion.status-cne'passed'){throw 'Completed verification required before cleanup'}
foreach($taskSource in $taskCompletion.sourceFiles){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskSource.path)).Hash.ToLowerInvariant()-cne$taskSource.sha256){throw 'Functional source changed after verification'}}
$taskHistory=Join-Path $taskBase 'failures';$null=[IO.Directory]::CreateDirectory($taskHistory)
foreach($taskName in @('reload-tool-build.log','reload-game-build.log','reload-game-build2.log','reload-game-build3.log','reload-game-build4.log','reload-cook-preflight.log','reload-window-preflight.log','reload-transaction-preflight.log','reload-transaction-preflight2.log','reload-transaction-preflight3.log')){
    $taskSource=Join-Path $taskRoot ('artifacts/'+$taskName);if(Test-Path -LiteralPath $taskSource){Move-Item -LiteralPath $taskSource -Destination (Join-Path $taskHistory $taskName)}
}
foreach($taskName in @('plan.json','scene.json','reload.json','native/surface.dpv')){
    $taskSource=Join-Path $taskBase ('preflight-cook/'+$taskName)
    if(Test-Path -LiteralPath $taskSource){$taskTarget=Join-Path $taskHistory ('native-preflight/'+$taskName);$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget));Copy-Item -LiteralPath $taskSource -Destination $taskTarget}
}
if(Test-Path -LiteralPath (Join-Path $taskBase 'windows-v1/report.json')){Copy-Item -LiteralPath (Join-Path $taskBase 'windows-v1/report.json') -Destination (Join-Path $taskHistory 'windows-v1-summary.json')}
if(Test-Path -LiteralPath (Join-Path $taskBase 'EngineSdk-v1/binary-sdk.json')){Copy-Item -LiteralPath (Join-Path $taskBase 'EngineSdk-v1/binary-sdk.json') -Destination (Join-Path $taskHistory 'sdk-v1-manifest.json')}
$taskTargets=[Collections.Generic.List[string]]::new()
foreach($taskRelative in @('EngineSdk-v1','debug-browser','preflight-build','preflight-tool','preflight-game','preflight-game-product','preflight-cook','preflight-cook.work','preflight-invalid','preflight-window','preflight-reload-window','preflight-reload-window2','preflight-reload-window3','windows-v1','budget-v2/products.work')){$taskTargets.Add((Join-Path $taskBase $taskRelative))}
$taskOldReport=Get-Content -LiteralPath (Join-Path $taskBase 'consumer-v1/runtime-report.json') -Raw|ConvertFrom-Json;$taskTargets.Add($taskOldReport.consumer)
$taskNewReport=Get-Content -LiteralPath (Join-Path $taskBase 'consumer-v2/runtime-report.json') -Raw|ConvertFrom-Json
foreach($taskDir in Get-ChildItem -LiteralPath (Join-Path $taskNewReport.consumer 'B') -Directory|Where-Object Name -Match '\.render(?:\.work)?$'){$taskTargets.Add($taskDir.FullName)}
foreach($taskReport in @($taskOldReport,$taskNewReport)){foreach($taskCache in @($taskReport.runs.emscriptenCache|Select-Object -Unique)){$taskTargets.Add($taskCache)}}
foreach($taskExport in @('6428b87b59b6416b8d3fb9800d53296a','88ee794b63ea45f7ba0aa239883acbcb')){
    $taskExportRoot=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$taskExport)
    foreach($taskObj in Get-ChildItem -LiteralPath $taskExportRoot -Directory -Filter obj -Recurse|Sort-Object {$_.FullName.Length}){if(-not@($taskTargets|Where-Object {$taskObj.FullName.StartsWith($_+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){$taskTargets.Add($taskObj.FullName)}}
}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID)
$taskRows=[Collections.Generic.List[object]]::new();[long]$taskBytes=0;[long]$taskFiles=0
foreach($taskRaw in @($taskTargets|Select-Object -Unique)){
    $taskPath=[IO.Path]::GetFullPath($taskRaw)
    if(-not$taskPath.StartsWith($taskRoot+'\',[StringComparison]::OrdinalIgnoreCase)-or$taskPath-ieq$taskRoot){throw 'Cleanup escaped workspace'}
    if(-not(Test-Path -LiteralPath $taskPath)){continue}
    for($taskAncestor=$taskPath;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected cleanup ancestor'}}
    $taskEntries=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force)
    if(@($taskEntries|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected cleanup child'}
    if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0-or([string]$_.ExecutablePath).StartsWith($taskPath+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){throw ('Active process uses cleanup target '+$taskPath)}
    $taskFileEntries=@($taskEntries|Where-Object {-not$_.PSIsContainer});[long]$taskSize=0;foreach($taskFile in $taskFileEntries){$taskSize+=$taskFile.Length}
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskBytes+=$taskSize;$taskFiles+=$taskFileEntries.Count;$taskRows.Add([ordered]@{path=$taskPath;files=$taskFileEntries.Count;logicalBytes=$taskSize;status='deleted'})
}
[ordered]@{status='completed';targets=$taskRows.ToArray();deletedFiles=$taskFiles;logicalBytes=$taskBytes;scope='Only obsolete task products and private caches; latest SDK, source-free S/G/B, PNG/JSON/NDJSON, failure logs and needed shared tool/package caches retained.'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
'Deleted '+$taskFiles+' disposable files / '+$taskBytes+' logical bytes'
