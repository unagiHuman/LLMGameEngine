[CmdletBinding()]param()
$ErrorActionPreference='Stop';$taskWorkspace=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskRoot=Join-Path $taskWorkspace 'artifacts/instant-game-ssgi-screen-20261024'
$taskCompletion=Get-Content -LiteralPath (Join-Path $taskRoot 'completion.json') -Raw|ConvertFrom-Json
if($taskCompletion.status-cne'passed'-or-not(Test-Path -LiteralPath (Join-Path $taskRoot 'accepted-source-audit/source-manifest.json'))){throw 'Accepted product/source evidence required'}
$taskFailed=Join-Path $taskRoot 'failed-fixtures';$null=[IO.Directory]::CreateDirectory($taskFailed)
foreach($taskName in @('diagnosis','quality')){$taskFrom=Join-Path $taskRoot ($taskName+'/site/main.mjs');if(Test-Path $taskFrom){Copy-Item -LiteralPath $taskFrom -Destination (Join-Path $taskFailed ($taskName+'.mjs'))}}
$taskTargets=[Collections.Generic.List[string]]::new()
foreach($taskName in @('diagnosis','diagnosis-v2','quality','quality-v2')){foreach($taskChild in @('profile','site')){$taskTargets.Add((Join-Path $taskRoot ($taskName+'/'+$taskChild)))}}
foreach($taskName in @('preflight','game-preflight','native-quality','plane-oracle','device-query')){foreach($taskChild in @('bin','obj')){$taskTargets.Add((Join-Path $taskRoot ($taskName+'/'+$taskChild)))}}
foreach($taskName in @('preflight/candidate/cooked.work','preflight/reference/cooked','preflight/candidate/cooked','EngineSdk','accepted-browser/driver/profile')){$taskTargets.Add((Join-Path $taskRoot $taskName))}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskConsumer=Read-SdkConsumerReport (Join-Path $taskRoot 'consumer/report.json')
foreach($taskRun in $taskConsumer.runs){$taskTargets.Add($taskRun.product+'.render');$taskTargets.Add($taskRun.product+'.render.work')}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object CommandLine);$taskRows=[Collections.Generic.List[object]]::new()
$taskLedger=Join-Path $taskRoot 'cleanup.json';if(Test-Path $taskLedger){foreach($taskRow in (Get-Content $taskLedger -Raw|ConvertFrom-Json).paths){$taskRows.Add($taskRow)}}
foreach($taskTarget in $taskTargets){
 if(-not(Test-Path -LiteralPath $taskTarget)){continue};$taskPath=(Resolve-Path -LiteralPath $taskTarget).Path
 if(-not$taskPath.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cleanup escaped dated task directory'}
 if($taskPath-eq$taskCompletion.sdk-or$taskCompletion.sdk.StartsWith($taskPath+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Canonical SDK protected'}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskWorkspace,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 if(@($taskProcesses|Where-Object {$_.CommandLine.IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Active path: '+$taskPath)}
 $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force);if(@($taskItems|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 $taskFiles=@($taskItems|Where-Object {-not$_.PSIsContainer});$taskBytes=[long](($taskFiles|Measure-Object Length -Sum).Sum)
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskRows.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes;deletedUtc=[DateTime]::UtcNow.ToString('o')})
}
[ordered]@{status='passed';logicalBytes=[long](($taskRows|ForEach-Object {[long]$_.logicalBytes}|Measure-Object -Sum).Sum);paths=$taskRows.ToArray()}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $taskLedger -Encoding utf8
