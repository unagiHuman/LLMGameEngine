[CmdletBinding()]param([Parameter(Mandatory)][string]$WindowsDirectory,[Parameter(Mandatory)][string]$BrowserReport,[Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference='Stop'
function Measure-ReloadValues($Values){
    $taskValues=@($Values|Where-Object {$null-ne$_-and[double]::IsFinite([double]$_)}|Sort-Object)
    if(-not$taskValues.Count){return $null}
    [ordered]@{count=$taskValues.Count;median=$taskValues[[int][Math]::Floor(($taskValues.Count-1)/2)];p95=$taskValues[[Math]::Min($taskValues.Count-1,[int][Math]::Ceiling($taskValues.Count*.95)-1)];maximum=$taskValues[-1]}
}
$taskWindows=@(foreach($taskRuntime in @('CoreCLR','NativeAOT')){foreach($taskPhase in @('reload','resume')){
    $taskProfiles=@(Get-ChildItem -LiteralPath (Join-Path $WindowsDirectory ($taskRuntime+'/'+$taskPhase+'/gpu')) -Filter 'producer-*.ndjson' -File|ForEach-Object{Get-Content -LiteralPath $_.FullName|ForEach-Object{$_|ConvertFrom-Json}})
    $taskWarm=@($taskProfiles|Select-Object -Skip 10)
    [ordered]@{runtime=$taskRuntime;phase=$taskPhase;samples=$taskProfiles.Count;warmup=10;width=$taskProfiles[-1].width;height=$taskProfiles[-1].height;gpuSpanMilliseconds=(Measure-ReloadValues $taskWarm.GpuFrameSpanMilliseconds);maximumPerRendererNativeAllocationBytes=($taskProfiles.AllocationBytes|Measure-Object -Maximum).Maximum;scope='Existing opt-in producer GPU span, excluding Present/compositor and CPU wall time. Allocation is per renderer; overlapping owners and total driver VRAM are separate.'}
}})
$taskBrowser=(Get-Content -LiteralPath $BrowserReport -Raw|ConvertFrom-Json).report
[ordered]@{status='recorded';windows=$taskWindows;browserTiming=$taskBrowser.gpuTiming;browserScene=$taskBrowser.scene;stable60FpsCertified=$false}|ConvertTo-Json -Depth 40|Set-Content -LiteralPath $OutputPath -Encoding utf8
