[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop';. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport))
if($taskReport.status-cne'passed'){throw 'Completed consumer required'}
$taskRows=@(foreach($taskRun in $taskReport.runs){
 $taskFiles=@(Get-ChildItem -LiteralPath ($taskRun.product+'.render.work') -Filter '*.spv' -File -Recurse | Sort-Object FullName)
 if(-not$taskFiles.Count){throw 'Cook work absent; record footprint before cleanup'}
 $taskLargest=[long](($taskFiles|Measure-Object Length -Maximum).Maximum);if($taskLargest-gt1048576){throw 'Existing shader byte limit exceeded'}
 [ordered]@{runtime=$taskRun.runtime;count=$taskFiles.Count;largestBytes=$taskLargest;files=@($taskFiles|ForEach-Object{[ordered]@{path=$_.FullName;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})}
})
$taskMaximum=[long](($taskRows|ForEach-Object {[long]$_.largestBytes}|Measure-Object -Maximum).Maximum)
if($taskMaximum-le0){throw 'Empty shader size aggregate'}
[ordered]@{status='passed';largestPostShaderBytes=$taskMaximum;limitBytes=1048576;runs=$taskRows}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath ([IO.Path]::GetFullPath($OutputFile)) -Encoding utf8
