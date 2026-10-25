[CmdletBinding()]param([string]$Evidence='artifacts/instant-game-transparency-20261021')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=[IO.Path]::GetFullPath((Join-Path $taskRoot $Evidence))
foreach($taskName in @('consumer-v6/report.json','windows-final/report.json')){if((Get-Content (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Final verification required'}}
$taskBrowser=Get-Content (Join-Path $taskEvidence 'browser-final/010-browser-disposed.json') -Raw|ConvertFrom-Json
if(-not$taskBrowser.report.disposed-or$taskBrowser.report.gpu.resources-ne0-or$taskBrowser.report.audio.state-cne'closed'){throw 'Final browser cleanup required'}
$taskStage=[IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/binary-sdk-export/374b908c8b554a44984de5ca30968d35'))
$taskPaths=[Collections.Generic.List[string]]::new();$taskPaths.Add((Join-Path $taskEvidence 'EngineSdk-v2'))
foreach($taskFolder in Get-ChildItem (Join-Path $taskEvidence 'consumer-v5') -Directory -Filter 'consumer-runtime-*'){
    foreach($taskPart in @('S','B')){$taskPaths.Add((Join-Path $taskFolder.FullName $taskPart))}
}
foreach($taskPart in @('builder-compatibility/bin','builder-compatibility/obj')){$taskPaths.Add((Join-Path $taskEvidence $taskPart))}
$taskPaths.Add($taskStage)
$taskArchive=Join-Path $taskEvidence 'superseded-sdk-v2';$null=[IO.Directory]::CreateDirectory($taskArchive)
foreach($taskName in @('binary-sdk.json','sources/source-manifest.json')){$taskFrom=Join-Path $taskEvidence ('EngineSdk-v2/'+$taskName);if(Test-Path $taskFrom){Copy-Item -LiteralPath $taskFrom -Destination (Join-Path $taskArchive ([IO.Path]::GetFileName($taskName)))}}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
    $taskPath=[IO.Path]::GetFullPath($taskCandidate)
    if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cne$taskStage){throw 'Deletion outside named task directories'}
    if(-not(Test-Path -LiteralPath $taskPath)){continue}
    for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){
        if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Deletion redirected through ancestor'}
    }
    $taskResolved=(Resolve-Path -LiteralPath $taskPath).ProviderPath
    if(-not$taskResolved.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Resolved target outside workspace'}
    $taskHolders=@(Get-CimInstance Win32_Process | Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0})
    if($taskHolders.Count){throw 'Deletion target still in use'}
    $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force)
    if(@($taskFiles|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Deletion subtree reparse point'}
    if($taskPath-ceq$taskStage){$taskLogs=Join-Path $taskEvidence 'export-metadata/374b908c8b554a44984de5ca30968d35';$null=[IO.Directory]::CreateDirectory($taskLogs);Get-ChildItem -LiteralPath $taskStage -File|Where-Object Extension -In @('.log','.json')|ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskLogs $_.Name)}}
    $taskOnlyFiles=@($taskFiles|Where-Object {-not$_.PSIsContainer});$taskBytes=($taskOnlyFiles|Measure-Object Length -Sum).Sum
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskOnlyFiles.Count;logicalBytes=$taskBytes})
}
$taskFilesTotal=0L;$taskBytesTotal=0L;foreach($taskEntry in $taskDeleted){$taskFilesTotal+=[long]$taskEntry['files'];$taskBytesTotal+=[long]$taskEntry['logicalBytes']}
[ordered]@{status='completed';files=$taskFilesTotal;logicalBytes=$taskBytesTotal;deleted=$taskDeleted.ToArray();kept='EngineSdk-v3, consumer-v6 S/G/B, final and prior small records/images, failure game source. Shared engine/tool/package caches unchanged.'}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $taskEvidence 'cleanup-final.json') -Encoding utf8
Write-Output ('Removed '+$taskFilesTotal+' files / '+$taskBytesTotal+' logical bytes')
