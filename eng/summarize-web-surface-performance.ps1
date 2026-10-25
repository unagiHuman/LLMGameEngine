[CmdletBinding()]param([Parameter(Mandatory)][string]$WindowsDirectory,[Parameter(Mandatory)][string]$BrowserReport,[Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference='Stop'
function Measure-SurfaceValues($Values){
    $taskSorted=@($Values|Where-Object {$null-ne$_}|Sort-Object)
    if(-not$taskSorted.Count){return $null}
    [ordered]@{count=$taskSorted.Count;median=$taskSorted[[int][Math]::Floor(($taskSorted.Count-1)/2)];p95=$taskSorted[[Math]::Min($taskSorted.Count-1,[int][Math]::Ceiling($taskSorted.Count*.95)-1)];maximum=$taskSorted[-1]}
}
$taskWindows=@(foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskProfiles=@(Get-ChildItem -LiteralPath (Join-Path $WindowsDirectory ($taskRuntime+'/gpu')) -Filter 'producer-*.ndjson' -File|ForEach-Object{Get-Content -LiteralPath $_.FullName|ForEach-Object{$_|ConvertFrom-Json}})
    $taskWarm=@($taskProfiles|Select-Object -Skip 10)
    [ordered]@{runtime=$taskRuntime;frames=$taskProfiles.Count;warmup=10;width=$taskProfiles[-1].width;height=$taskProfiles[-1].height;gpuStageMilliseconds=(Measure-SurfaceValues $taskWarm.GpuStageMilliseconds);gpuFrameSpanMilliseconds=(Measure-SurfaceValues $taskWarm.GpuFrameSpanMilliseconds);maximumObservedNativeAllocationBytes=($taskProfiles.AllocationBytes|Measure-Object -Maximum).Maximum;scope='Existing opt-in producer GPU timestamps; source/lighting/shadow/Post span. Present/compositor, wall time and total driver VRAM are separate.'}
})
$taskBrowser=(Get-Content -LiteralPath $BrowserReport -Raw|ConvertFrom-Json).report
[ordered]@{status='recorded';windows=$taskWindows;browserTiming=$taskBrowser.gpuTiming;browserLogicalBytes=$taskBrowser.scene.logicalGpuBytes;browserGuardReadbackBytes=$taskBrowser.scene.guardReadbackBytes;stable60FpsCertified=$false}|ConvertTo-Json -Depth 35|Set-Content -LiteralPath $OutputPath -Encoding utf8
