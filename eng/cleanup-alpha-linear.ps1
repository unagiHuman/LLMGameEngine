[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskEvidence=Join-Path $taskRoot 'artifacts/instant-game-alpha-linear-20261021'
foreach($taskName in @('consumer/report.json','windows/report.json','material/run/report.json')){if((Get-Content -LiteralPath (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed verification required'}}
$taskBrowser=Get-Content -LiteralPath (Join-Path $taskEvidence 'browser/010-browser-disposed.json') -Raw|ConvertFrom-Json
if(-not$taskBrowser.report.disposed-or$taskBrowser.report.gpu.resources-ne0-or$taskBrowser.report.audio.state-cne'closed'){throw 'Completed browser disposal required'}
$taskStages=@('201e3af6d56a4e51a0c9a9efb6e1cb62','17974b3a6eab4a939dd0b5b74130c889')|ForEach-Object{Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
$taskPaths=@('EngineSdk','build','tool','browser-probe-site','probe/bin','probe/obj','material-final/bin','material-final/obj','material/bin','material/obj','cook/cache','cook/native-cook','cook-v2/cache','cook-v2/native-cook')|ForEach-Object{Join-Path $taskEvidence $_}
$taskPaths+=@($taskStages)
$taskMetadata=Join-Path $taskEvidence 'superseded-sdk';$null=[IO.Directory]::CreateDirectory($taskMetadata)
foreach($taskName in @('binary-sdk.json','sources/source-manifest.json')){$taskFrom=Join-Path $taskEvidence ('EngineSdk/'+$taskName);if(Test-Path -LiteralPath $taskFrom){Copy-Item -LiteralPath $taskFrom -Destination (Join-Path $taskMetadata ([IO.Path]::GetFileName($taskName)))}}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
    $taskPath=[IO.Path]::GetFullPath($taskCandidate)
    if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-notin$taskStages){throw 'Outside named task directories'}
    if(-not(Test-Path -LiteralPath $taskPath)){continue}
    for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){
        if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}
    }
    $taskResolved=(Resolve-Path -LiteralPath $taskPath).ProviderPath
    if(-not$taskResolved.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Resolved path outside workspace'}
    $taskHolders=@(Get-CimInstance Win32_Process|Where-Object{$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0})
    if($taskHolders.Count){throw ('Path in use: '+$taskPath)}
    $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force)
    if(@($taskItems|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected subtree'}
    if($taskPath-in$taskStages){$taskLogs=Join-Path $taskEvidence ('export-metadata/'+[IO.Path]::GetFileName($taskPath));$null=[IO.Directory]::CreateDirectory($taskLogs);Get-ChildItem -LiteralPath $taskPath -File|Where-Object Extension -In @('.log','.json')|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskLogs $_.Name)}}
    $taskFiles=@($taskItems|Where-Object{-not$_.PSIsContainer});$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskFilesTotal=0L;$taskBytesTotal=0L;foreach($taskEntry in $taskDeleted){$taskFilesTotal+=[long]$taskEntry['files'];$taskBytesTotal+=[long]$taskEntry['logicalBytes']}
[ordered]@{status='completed';files=$taskFilesTotal;logicalBytes=$taskBytesTotal;deleted=$taskDeleted.ToArray();kept='EngineSdk-v2, source-free consumer S/G/B, original failed and accepted shader products, small logs/JSON/PNG. Shared tool/engine caches untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskFilesTotal+' files / '+$taskBytesTotal+' logical bytes')
