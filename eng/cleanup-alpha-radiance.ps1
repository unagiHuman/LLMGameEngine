[CmdletBinding()]param()
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskEvidence=Join-Path $taskRoot 'artifacts/instant-game-alpha-radiance-20261022'
foreach($taskName in @('consumer/report.json','windows/report.json','contracts.json','browser-driver/report.json','prototype/guard.json')){if((Get-Content -LiteralPath (Join-Path $taskEvidence $taskName) -Raw|ConvertFrom-Json).status-cne'passed'){throw 'Completed acceptance required'}}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskRuntime=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer/report.json')
$taskStage=Join-Path $taskRoot 'artifacts/binary-sdk-export/c30057a55b284b3c9be79c6f58945559'
function Assert-TaskCleanupPath([string]$Candidate){
 $taskPath=[IO.Path]::GetFullPath($Candidate)
 if(-not$taskPath.StartsWith($taskEvidence+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and$taskPath-cne$taskStage){throw 'Outside exact task cleanup scope'}
 if(-not(Test-Path -LiteralPath $taskPath)){return $taskPath}
 for($taskParent=$taskPath;$taskParent-and$taskParent.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase);$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if((Get-Item -LiteralPath $taskParent -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Redirected ancestor'}}
 if(@(Get-ChildItem -LiteralPath $taskPath -Force -Recurse|Where-Object {$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Redirected child'}
 return $taskPath
}
$taskPaths=@('build','tool','prototype/bin','prototype/guard-bin','prototype/obj','prototype/render.work','prototype/guard-render.work','prototype/guard-render-v2.work','prototype/headless-profile','prototype/headless-site','browser-driver/profile')|ForEach-Object{Join-Path $taskEvidence $_}
$taskPaths+=@($taskStage)
foreach($taskRun in $taskRuntime.runs){$taskPaths+=($taskRun.product+'.render.work')}
$taskWasm=$taskRuntime.runs|Where-Object runtime -CEQ Wasm
$taskOld=Assert-TaskCleanupPath (Join-Path $taskWasm.product 'site-before-adapter')
if(Test-Path -LiteralPath $taskOld){$taskKept=Join-Path $taskEvidence 'web-before-adapter';$null=New-Item -ItemType Directory -Path $taskKept -Force;foreach($taskFile in @('main.mjs','publication.json')){Copy-Item -LiteralPath (Join-Path $taskOld $taskFile) -Destination $taskKept};$taskPaths+=$taskOld}
$taskDeleted=[Collections.Generic.List[object]]::new()
foreach($taskCandidate in $taskPaths){
 $taskPath=Assert-TaskCleanupPath $taskCandidate
 if(-not(Test-Path -LiteralPath $taskPath)){continue}
 if(@(Get-CimInstance Win32_Process|Where-Object {$_.ProcessId-ne$PID-and([string]$_.CommandLine).IndexOf($taskPath,[StringComparison]::OrdinalIgnoreCase)-ge0}).Count){throw ('Path in use: '+$taskPath)}
 if($taskPath-ceq$taskStage){$taskKept=Join-Path $taskEvidence 'export-metadata';$null=New-Item -ItemType Directory -Path $taskKept -Force;Get-ChildItem -LiteralPath $taskPath -File|Where-Object Extension -In @('.log','.json')|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $taskKept}}
 $taskFiles=@(Get-ChildItem -LiteralPath $taskPath -Recurse -Force -File);$taskBytes=($taskFiles|Measure-Object Length -Sum).Sum
 Remove-Item -LiteralPath $taskPath -Recurse -Force
 $taskDeleted.Add([ordered]@{path=$taskPath;files=$taskFiles.Count;logicalBytes=$taskBytes})
}
$taskTemp=Get-Content -LiteralPath (Join-Path $taskEvidence 'consumer/temp-cleanup-ws7-6a59392c.json') -Raw|ConvertFrom-Json
if($taskTemp.Status-cne'Deleted'){throw 'Temp cleanup incomplete'}
$taskBytes=0L;$taskFiles=0L;foreach($taskRow in $taskDeleted){$taskBytes+=[long]$taskRow.logicalBytes;$taskFiles+=[long]$taskRow.files}
[ordered]@{status='completed';workspaceFiles=$taskFiles;workspaceLogicalBytes=$taskBytes;tempLogicalBytes=[long]$taskTemp.FreedBytes;totalLogicalBytes=$taskBytes+[long]$taskTemp.FreedBytes;deleted=$taskDeleted.ToArray();kept='Final normal SDK, source-free S/G/B, shader proof products, PNG/JSON/logs, failed verification originals. Shared tool and engine caches untouched.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskEvidence 'cleanup.json') -Encoding utf8
Write-Output ('Removed '+$taskFiles+' workspace files / '+$taskBytes+' logical bytes; Temp '+$taskTemp.FreedBytes+' bytes')
