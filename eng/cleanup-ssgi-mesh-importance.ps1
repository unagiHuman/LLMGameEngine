[CmdletBinding()]param([switch]$Final)
$ErrorActionPreference='Stop';$taskWorkspace=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskRoot=Join-Path $taskWorkspace 'artifacts/instant-game-ssgi-mesh-importance-20261024'
$taskTargets=[Collections.Generic.List[string]]::new()
foreach($taskVersion in @('preflight-v1','preflight-v2','preflight-v3')){foreach($taskMode in @('reference','candidate','reference-proof','candidate-proof','overlap-proof')){$taskTargets.Add((Join-Path $taskRoot ($taskVersion+'/'+$taskMode+'/cooked.work')))}}
if($Final){
 $taskCompletion=Get-Content -LiteralPath (Join-Path $taskRoot 'completion.json') -Raw|ConvertFrom-Json;if($taskCompletion.status-cne'passed'-or-not(Test-Path -LiteralPath (Join-Path $taskRoot 'accepted-source-audit/source-manifest.json'))){throw 'Accepted products and separate source audit required before final cleanup'}
 $taskFailureSource=Join-Path $taskRoot 'quality-browser-v1/site/main.mjs';if(Test-Path $taskFailureSource){Copy-Item -LiteralPath $taskFailureSource -Destination (Join-Path $taskRoot 'failed-fixture-main.mjs')}
 foreach($taskName in @('quality-browser-v1','quality-browser-v2','quality-browser-v3','quality-final','quality-final-ownership')){foreach($taskChild in @('profile','site')){$taskTargets.Add((Join-Path $taskRoot ($taskName+'/'+$taskChild)))}}
 foreach($taskName in @('preflight-v1','preflight-v2','preflight-v3','game-preflight')){foreach($taskChild in @('bin','obj')){$taskTargets.Add((Join-Path $taskRoot ($taskName+'/'+$taskChild)))}}
 $taskTargets.Add((Join-Path $taskRoot 'accepted-browser/driver/profile'))
 foreach($taskName in @('EngineSdk','EngineSdk-v2','device-query/bin','device-query/obj')){$taskTargets.Add((Join-Path $taskRoot $taskName))}
 foreach($taskVersion in @('preflight-v1','preflight-v2')){foreach($taskMode in @('reference','candidate','reference-proof','candidate-proof')){$taskTargets.Add((Join-Path $taskRoot ($taskVersion+'/'+$taskMode+'/cooked')))}}
 . (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskConsumer=Read-SdkConsumerReport (Join-Path $taskRoot 'consumer/report.json')
 foreach($taskRun in $taskConsumer.runs){foreach($taskName in @('bin','obj','.render','.render.work')){$taskTargets.Add((Join-Path $taskRun.game $taskName))}}
 foreach($taskRun in $taskConsumer.runs){$taskTargets.Add($taskRun.product+'.render');$taskTargets.Add($taskRun.product+'.render.work')}
}
$taskLedger=Join-Path $taskRoot 'cleanup.json';$taskRows=[Collections.Generic.List[object]]::new();if(Test-Path $taskLedger){foreach($taskRow in (Get-Content $taskLedger -Raw|ConvertFrom-Json).paths){$taskRows.Add($taskRow)}}
$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object CommandLine)
foreach($taskTarget in $taskTargets){
 if(-not(Test-Path -LiteralPath $taskTarget)){continue};$taskPath=(Resolve-Path -LiteralPath $taskTarget).Path
 if(-not$taskPath.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cleanup path escaped task'}
 if($Final-and($taskPath-eq$taskCompletion.sdk-or$taskCompletion.sdk.StartsWith($taskPath+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase))){throw 'Accepted source-free SDK is protected'}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskWorkspace,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected cleanup ancestor'}}
 if(@($taskProcesses|Where-Object {$_.CommandLine.IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Active target: '+$taskPath)}
 $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force);if(@($taskItems|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected cleanup child'}
 $taskFiles=@($taskItems|Where-Object {-not$_.PSIsContainer});$taskBytes=[long](($taskFiles|Measure-Object Length -Sum).Sum)
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskRows.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes;deletedUtc=[DateTime]::UtcNow.ToString('o')})
}
$taskTotal=[long](($taskRows|ForEach-Object {[long]$_.logicalBytes}|Measure-Object -Sum).Sum)
[ordered]@{status='passed';logicalBytes=$taskTotal;paths=$taskRows.ToArray()}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $taskLedger -Encoding utf8
Write-Output ('Owned intermediate cleanup: '+$taskTotal+' logical bytes')
