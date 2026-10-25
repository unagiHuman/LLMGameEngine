[CmdletBinding()]param([string]$Directory='artifacts/instant-game-ssgi-mesh-probe-20261023')
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskBase=[IO.Path]::GetFullPath($Directory)
if($taskBase-cne(Join-Path $taskRoot 'artifacts/instant-game-ssgi-mesh-probe-20261023')){throw 'Exact task output required'}
$taskComplete=Get-Content -LiteralPath (Join-Path $taskBase 'completion.json') -Raw|ConvertFrom-Json;if($taskComplete.status-cne'passed'){throw 'Completed verification required before cleanup'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v2/report.json')
$taskPaths=[Collections.Generic.List[string]]::new()
foreach($name in @('EngineSdk-v1','EngineSdk-v2','EngineSdk-v3','cook-host','preflight/bin','preflight/obj','preflight-cook.work','preflight-cook-v2.work','encoding-preflight/bin','encoding-preflight/obj','encoding-preflight-v2/bin','encoding-preflight-v2/obj','encoding-preflight-v2/capacity-work','encoding/capacity-work','encoding/browser-profile','encoding/site','cube-target','cube-target-v2','cube-target-v3','cube-cache','cube-cache-v2','cube-cache-v3','cube-repository','accepted-browser/driver/profile','wgsl-probe/profile')){$taskPaths.Add((Join-Path $taskBase $name))}
foreach($run in $taskReport.runs){foreach($name in @('bin','obj')){$taskPaths.Add((Join-Path $run.game $name))};$taskPaths.Add($run.product+'.render');$taskPaths.Add($run.product+'.render.work')}
$taskOld=Read-SdkConsumerReport (Join-Path $taskBase 'consumer-v1/report.json')
Copy-Item -LiteralPath (Join-Path $taskOld.sdk 'binary-sdk.json') -Destination (Join-Path $taskBase 'baseline-sdk-v2.json')
$taskFailedSource=Join-Path $taskBase 'failed-browser-v1/source';$null=[IO.Directory]::CreateDirectory($taskFailedSource)
$taskOldWasm=$taskOld.runs|Where-Object runtime -CEQ Wasm
foreach($name in @('main.mjs','gpu-scene.mjs','publication.json')){Copy-Item -LiteralPath (Join-Path $taskOldWasm.product ('site/'+$name)) -Destination (Join-Path $taskFailedSource $name)}
$taskPaths.Add($taskOld.consumer)
# These exact export directories were created by this task's three SDK attempts.
foreach($stage in @('151f18ce4ae34c66897a68b94b79d777','532696608a324196821c5b115b528126','869237c0ceeb4ff6b4bce51f84f96243')){$taskPaths.Add((Join-Path $taskRoot ('artifacts/binary-sdk-export/'+$stage)))}
$taskDeleted=[Collections.Generic.List[object]]::new();$taskProcesses=@(Get-CimInstance Win32_Process|Where-Object ProcessId -NE $PID)
foreach($taskPath in $taskPaths|Select-Object -Unique){
 $taskPath=[IO.Path]::GetFullPath($taskPath);if(-not(Test-Path -LiteralPath $taskPath)){continue}
 $taskInBase=$taskPath.StartsWith($taskBase+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)
 $taskExport=$taskPath-in @((Join-Path $taskRoot 'artifacts/binary-sdk-export/151f18ce4ae34c66897a68b94b79d777'),(Join-Path $taskRoot 'artifacts/binary-sdk-export/532696608a324196821c5b115b528126'),(Join-Path $taskRoot 'artifacts/binary-sdk-export/869237c0ceeb4ff6b4bce51f84f96243'))
 if(-not$taskInBase-and-not$taskExport){throw 'Cleanup escaped exact owned paths'}
 if($taskPath-eq$taskReport.sdk-or$taskReport.sdk.StartsWith($taskPath+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Accepted SDK would be removed'}
 if(@($taskProcesses|Where-Object {([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Owned path still in use: '+$taskPath)}
 for($ancestor=$taskPath;$ancestor-and$ancestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$ancestor=[IO.Path]::GetDirectoryName($ancestor)){if((Get-Item -LiteralPath $ancestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected cleanup ancestor'}}
 $taskItems=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force);if(@($taskItems|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected cleanup child'}
 $taskBytes=[long](($taskItems|Where-Object {-not$_.PSIsContainer}|Measure-Object Length -Sum).Sum)
 Remove-Item -LiteralPath $taskPath -Recurse -Force;$taskDeleted.Add([ordered]@{path=$taskPath;logicalBytes=$taskBytes})
}
[ordered]@{status='passed';deleted=$taskDeleted.ToArray();logicalBytes=[long](($taskDeleted|ForEach-Object {[long]$_.logicalBytes}|Measure-Object -Sum).Sum);preservedSdk=$taskReport.sdk;preserved='Final S/G/B runtime products, reference sources, verification results, screenshots, failure JS and logs; shared tools/cache and earlier previews untouched'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskBase 'cleanup.json') -Encoding utf8
