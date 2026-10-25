[CmdletBinding()]param([string]$ArtifactRoot='artifacts/instant-game-light-lod-20261021')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot $ArtifactRoot
$taskProof=Get-Content (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json
if($taskProof.status-cne'passed'){throw 'Completed verification required'}
foreach($f in $taskProof.sourceHashes){if((Get-FileHash (Join-Path $taskRoot $f.path)).Hash.ToLowerInvariant()-cne$f.sha256){throw ('Source changed: '+$f.path)}}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskConsumer=Read-SdkConsumerReport (Join-Path $taskBase 'consumer/report.json')
$taskArchive=Join-Path $taskBase 'superseded';$null=New-Item -ItemType Directory -Path $taskArchive -Force
$taskTargets=[Collections.Generic.List[string]]::new()
foreach($name in @('EngineSdk','EngineSdk-v2')){
    $dir=Join-Path $taskBase $name
    if(Test-Path $dir){Copy-Item -LiteralPath (Join-Path $dir 'binary-sdk.json') -Destination (Join-Path $taskArchive ($name+'-manifest.json'));$taskTargets.Add($dir)}
}
if(Test-Path (Join-Path $taskBase 'preflight-window/window.json')){Copy-Item -LiteralPath (Join-Path $taskBase 'preflight-window/window.json') -Destination (Join-Path $taskArchive 'preflight-window.json')}
foreach($name in @('preflight','preflight-window','reload-origin-fixture','light-reload-product.work')){$taskTargets.Add((Join-Path $taskBase $name))}
foreach($cache in @($taskConsumer.runs.emscriptenCache|Select-Object -Unique)){
    if(-not$cache.StartsWith((Join-Path $taskRoot '.cache/e7-lod-'),[StringComparison]::OrdinalIgnoreCase)){throw 'Private EM_CACHE boundary'}
    $taskTargets.Add($cache)
}
foreach($dir in Get-ChildItem (Join-Path $taskConsumer.consumer 'B') -Directory|Where-Object Name -Match '\.render(?:\.work)?$'){$taskTargets.Add($dir.FullName)}
foreach($run in $taskConsumer.runs){foreach($name in @('obj','bin')){$taskTargets.Add((Join-Path $run.game $name))}}
foreach($stage in @('ea32298db7b94f38ac6cb144cc23e4af','44ac3467b58b4b43b21238c315a0df24','66dfcbb3b87246e595f4288d6e28127c')){
    $dir=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$stage)
    foreach($obj in Get-ChildItem $dir -Directory -Filter obj -Recurse|Sort-Object {$_.FullName.Length}){
        if(-not@($taskTargets|Where-Object {$obj.FullName.StartsWith($_+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){$taskTargets.Add($obj.FullName)}
    }
}
$taskProtected=@([IO.Path]::GetFullPath($taskProof.sdk),[IO.Path]::GetFullPath($taskConsumer.sdk))
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID)
$taskRows=[Collections.Generic.List[object]]::new();[long]$taskBytes=0;[long]$taskFiles=0
foreach($raw in @($taskTargets|Select-Object -Unique)){
    $path=[IO.Path]::GetFullPath($raw)
    if(-not$path.StartsWith($taskRoot+'\',[StringComparison]::OrdinalIgnoreCase)-or$path-ieq$taskRoot){throw 'Cleanup escaped workspace'}
    if(@($taskProtected|Where-Object {$path-ieq$_-or$path.StartsWith($_+'\',[StringComparison]::OrdinalIgnoreCase)-or$_.StartsWith($path+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){throw 'Protected product'}
    if(-not(Test-Path -LiteralPath $path)){continue}
    for($ancestor=$path;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Test-Path -LiteralPath $ancestor)-and((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}}
    $entries=@(Get-ChildItem -LiteralPath $path -Recurse -Force)
    if(@($entries|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
    if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($path,[StringComparison]::OrdinalIgnoreCase)-ge0-or([string]$_.ExecutablePath).StartsWith($path+'\',[StringComparison]::OrdinalIgnoreCase)}).Count){throw ('Active process references '+$path)}
    $files=@($entries|Where-Object {-not$_.PSIsContainer});[long]$bytes=0;foreach($file in $files){$bytes+=$file.Length}
    Remove-Item -LiteralPath $path -Recurse -Force
    $taskFiles+=$files.Count;$taskBytes+=$bytes;$taskRows.Add([ordered]@{path=$path;files=$files.Count;logicalBytes=$bytes;status='deleted'})
}
[ordered]@{status='completed';deletedFiles=$taskFiles;logicalBytes=$taskBytes;targets=$taskRows.ToArray();scope='Only superseded task SDKs/products, private caches and obj; final SDK, source-free S/G/B and current evidence retained.'}|ConvertTo-Json -Depth 8|Set-Content (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Deleted '+$taskFiles+' files / '+$taskBytes+' logical bytes')
