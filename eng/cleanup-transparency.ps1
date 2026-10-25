[CmdletBinding()]param([string]$Evidence='artifacts/instant-game-transparency-20261021')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=[IO.Path]::GetFullPath((Join-Path $taskRoot $Evidence))
if(-not$taskEvidence.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cleanup outside workspace'}
foreach($taskRequired in @('delivery/report.json','windows-v3/report.json')){
    $taskReport=Get-Content -LiteralPath (Join-Path $taskEvidence $taskRequired) -Raw|ConvertFrom-Json
    if($taskReport.status-cne'passed'){throw 'Successful final products required before cleanup'}
}
$taskDeleted=[Collections.Generic.List[object]]::new()
$taskExportStages=@('65f5aa536b094d3b9126827da51d9797','bd588fae625b4df7a25220bf15b4e86a')|ForEach-Object {[IO.Path]::GetFullPath((Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)))}
function Remove-TransparencyPrivate([string]$Path){
    $taskPath=[IO.Path]::GetFullPath($Path)
    if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cnotin$taskExportStages){throw 'Cleanup path escaped named task directories'}
    if(-not(Test-Path -LiteralPath $taskPath)){return}
    $taskAll=@((Get-Item -LiteralPath $taskPath -Force))+@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force)
    if(@($taskAll|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Cleanup reparse point'}
    $taskFiles=@($taskAll|Where-Object {-not$_.PSIsContainer});$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
Remove-TransparencyPrivate (Join-Path $taskEvidence 'EngineSdk')
foreach($taskOld in @('consumer','consumer-v2','consumer-v3','consumer-v4')){
    $taskOldRoot=Join-Path $taskEvidence $taskOld
    if(-not(Test-Path -LiteralPath $taskOldRoot)){continue}
    foreach($taskRuntimeCopy in Get-ChildItem -LiteralPath $taskOldRoot -Directory -Filter 'consumer-runtime-*'){
        # Failure logs, original reports, owner markers and small authored game sources remain.
        foreach($taskPart in @('S','B')){Remove-TransparencyPrivate (Join-Path $taskRuntimeCopy.FullName $taskPart)}
    }
}
foreach($taskPart in @('delivery/cache','delivery/cli','builder-compatibility/bin','builder-compatibility/obj')){Remove-TransparencyPrivate (Join-Path $taskEvidence $taskPart)}
$taskFinal=Get-Content -LiteralPath (Join-Path $taskEvidence 'delivery/report.json') -Raw|ConvertFrom-Json
foreach($taskRun in $taskFinal.runs|Where-Object runtime -CNE Wasm){
    foreach($taskPart in @('bin','obj')){Remove-TransparencyPrivate (Join-Path $taskRun.game $taskPart)}
    if($taskRun.finalWindowsRebuild.previousProduct){Remove-TransparencyPrivate $taskRun.finalWindowsRebuild.previousProduct}
}
foreach($taskStage in $taskExportStages){
    if(-not(Test-Path -LiteralPath $taskStage)){continue}
    $taskHolders=@(Get-CimInstance Win32_Process | Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskStage,[StringComparison]::OrdinalIgnoreCase)-ge0})
    if($taskHolders.Count){throw 'Export stage still has a process reference'}
    $taskLogRoot=Join-Path $taskEvidence ('export-metadata/'+[IO.Path]::GetFileName($taskStage));$null=[IO.Directory]::CreateDirectory($taskLogRoot)
    foreach($taskLog in Get-ChildItem -LiteralPath $taskStage -File|Where-Object Extension -In @('.json','.log')){Copy-Item -LiteralPath $taskLog.FullName -Destination (Join-Path $taskLogRoot $taskLog.Name)}
    Remove-TransparencyPrivate $taskStage
}
$taskTotalFiles=0L;$taskTotalBytes=0L;foreach($taskEntry in $taskDeleted){$taskTotalFiles+=[long]$taskEntry['files'];$taskTotalBytes+=[long]$taskEntry['logicalBytes']}
$taskReceipt=[ordered]@{status='completed';deleted=$taskDeleted.ToArray();files=$taskTotalFiles;logicalBytes=$taskTotalBytes;kept='Final SDK, source-free consumer SDK/game/products, reports, PNGs, GPU profiles and failure logs/source. Shared tool/package/engine caches unchanged.'}
$taskReceipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
$taskReceipt|Select-Object status,files,logicalBytes
