[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=Join-Path $taskRoot 'artifacts/instant-game-ssgi-20261023'
if((Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Successful final acceptance required'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v3/report.json')
$taskStages=@('0224ebe4645943f595bdcc58e431fc9b','c5460ee565d3407dab9ac68999a675b9','0c16f216ab2247a19143adcfa117e43a','b6dd765163bb4bc9b7e9f79c308a045c')|ForEach-Object {Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$_)}
function Assert-PrivatePath([string]$Path){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    if(-not$taskAbsolute.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskAbsolute-cnotin$taskStages){throw 'Outside exact SSGI cleanup scope'}
    for($taskAncestor=$taskAbsolute;$taskAncestor-and$taskAncestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){
        if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected ancestor'}
    }
    if(Test-Path -LiteralPath $taskAbsolute -PathType Container){if(@(Get-ChildItem -LiteralPath $taskAbsolute -Force -Recurse|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}}
    return $taskAbsolute
}
# Preserve the complete optional reference snapshot outside the accepted source-free SDK.
$taskSource=Assert-PrivatePath (Join-Path $taskBase 'EngineSdk-v4/sources');$taskAudit=Assert-PrivatePath (Join-Path $taskBase 'accepted-source-audit')
if(Test-Path -LiteralPath $taskSource){if(Test-Path -LiteralPath $taskAudit){throw 'Audit exists'};Move-Item -LiteralPath $taskSource -Destination $taskAudit}
$taskHistory=Join-Path $taskBase 'visual-history';$null=[IO.Directory]::CreateDirectory($taskHistory)
foreach($taskPair in @(@('windows-prototype-v8/gi-on.png','fixed-rays-on.png'),@('windows-prototype-v9/gi-on.png','rotated-rays-on.png'),@('windows-prototype-v9/ssgi-quality.json','prototype-quality.json'))){
    $taskFrom=Join-Path $taskBase $taskPair[0];if(Test-Path -LiteralPath $taskFrom){Copy-Item -LiteralPath $taskFrom -Destination (Join-Path $taskHistory $taskPair[1])}
}
$taskFailure=Join-Path $taskBase 'failures/opaque-donor-alpha';$null=[IO.Directory]::CreateDirectory($taskFailure)
foreach($taskFile in @('plan.json','scene.json','native/surface.dpv','reload.json')){
    $taskFrom=Join-Path $taskBase ('cook-v4/'+$taskFile);if(Test-Path -LiteralPath $taskFrom){$taskTo=Join-Path $taskFailure $taskFile;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskFrom -Destination $taskTo}
}
$taskPaths=@('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','EngineSdk-v4','prototype/bin','prototype/obj','preflight-browser/driver/profile','final-browser/driver/profile','color-contracts/unused-cook')|ForEach-Object {Join-Path $taskBase $_}
foreach($taskOld in @('consumer-v1','consumer-v2')){
    $taskOldReport=Read-SdkConsumerReport (Join-Path $taskBase ($taskOld+'/report.json'));$taskPaths+=$taskOldReport.consumer
}
foreach($taskFolder in Get-ChildItem -LiteralPath $taskBase -Directory){if($taskFolder.Name-match '^(cook-(v[0-9]+|diagnostic)(\.work)?|windows-prototype(-v[0-9]+)?)$'){$taskPaths+=$taskFolder.FullName}}
$taskPaths+=$taskStages
foreach($taskRun in $taskReport.runs){$taskPaths+=@(($taskRun.product+'.render'),($taskRun.product+'.render.work'),(Join-Path $taskRun.game 'bin'),(Join-Path $taskRun.game 'obj'))}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID);$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths|Select-Object -Unique){
    $taskPath=Assert-PrivatePath $taskCandidate;if(-not(Test-Path -LiteralPath $taskPath)){continue}
    if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('In use: '+$taskPath)}
    $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Force -Recurse);$taskFiles=@($taskItems|Where-Object {-not$_.PSIsContainer})
    if($taskPath-ceq$taskStages[-1]){foreach($taskLog in $taskFiles|Where-Object Extension -In @('.binlog','.log')){$taskTo=Join-Path $taskBase ('export-metadata/final/'+[IO.Path]::GetRelativePath($taskPath,$taskLog.FullName));$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTo));Copy-Item -LiteralPath $taskLog.FullName -Destination $taskTo}}
    $taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
    Remove-Item -LiteralPath $taskPath -Recurse -Force
    $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskTemp=0L;foreach($taskName in @('consumer-v1','consumer-v2','consumer-v3')){foreach($taskReceipt in Get-ChildItem -LiteralPath (Join-Path $taskBase $taskName) -Filter 'temp-cleanup-*.json' -File){$taskClean=Get-Content -LiteralPath $taskReceipt.FullName -Raw|ConvertFrom-Json;if($taskClean.Status-cne'Deleted'){throw 'Temp still retained'};$taskTemp+=[long]$taskClean.FreedBytes}}
$taskTotal=0L;foreach($taskItem in $taskDeleted){$taskTotal+=[long]$taskItem.logicalBytes}
[ordered]@{status='completed';workspaceLogicalBytes=$taskTotal;tempLogicalBytes=$taskTemp;totalLogicalBytes=$taskTotal+$taskTemp;deleted=$taskDeleted.ToArray();kept='Accepted source-free SDK / three game sources and runtime products / optional source audit / final PNG and JSON / necessary failures and small logs. Shared caches and other tasks untouched.'}|ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+($taskTotal+$taskTemp)+' logical bytes including owned Temp')
