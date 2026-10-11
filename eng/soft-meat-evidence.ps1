param(
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(Mandatory)][string]$ShadersDirectory,
    [string]$ProductDirectory,
    [string]$SampleSourceDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskRun=[IO.Path]::GetFullPath($RunDirectory)
if(-not $ProductDirectory){$ProductDirectory=Join-Path $taskRoot 'artifacts/soft-meat/build/bin/Samples.SoftMeat/release_win-x64'}
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory)
$taskReport=Get-Content -LiteralPath (Join-Path $taskRun 'report.json') -Raw | ConvertFrom-Json
$taskDll=Join-Path $taskProduct 'Samples.SoftMeat.dll'
if((Get-FileHash -LiteralPath $taskDll -Algorithm SHA256).Hash.ToLowerInvariant() -ne $taskReport.ProductSha256){throw 'Run and product hash differ.'}
if(-not $SampleSourceDirectory){$SampleSourceDirectory=Join-Path $taskRoot 'src/Samples.SoftMeat'}
$taskSources=@('src/Engine.Core','src/Engine.Rendering','src/Engine.Rendering.Vulkan') |
    ForEach-Object {Get-ChildItem -LiteralPath (Join-Path $taskRoot $_) -Recurse -File | Where-Object {$_.Extension -in '.cs','.csproj' -and $_.FullName -notmatch '[\\/](obj|bin)[\\/]'}}
$taskSources+=@('Directory.Build.props','global.json','src/Engine.Rendering.PipelineProbe/NativeDemo.cs','src/Engine.Rendering.PipelineProbe/PngCapture.cs') | ForEach-Object {Get-Item -LiteralPath (Join-Path $taskRoot $_)}
$taskSources+=Get-ChildItem -LiteralPath $SampleSourceDirectory -File | Where-Object {$_.Extension -in '.cs','.csproj'}
function Get-TaskHashes($files){@($files | Sort-Object FullName -Unique | ForEach-Object {
    [pscustomobject]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
})}
$taskManifest=[ordered]@{
    createdUtc=[DateTime]::UtcNow.ToString('o');run=$taskRun;status=$taskReport.Status
    gitBase=(& git -C $taskRoot rev-parse HEAD);branch=(& git -C $taskRoot branch --show-current)
    sampleSourceDirectory=[IO.Path]::GetFullPath($SampleSourceDirectory)
    cpu=([Microsoft.Win32.Registry]::GetValue('HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0','ProcessorNameString','unavailable')).Trim()
    logicalProcessors=[Environment]::ProcessorCount
    gpu=(& C:/Windows/System32/nvidia-smi.exe --query-gpu=name,driver_version,memory.total,temperature.gpu,power.draw --format=csv,noheader)
    gpuClockPolicy='Unaltered';runtime='Pinned .NET 10.0.401 / Windows CoreCLR'
    profiling='Primary: ENGINE_GPU_PROFILE_DIRECTORY empty. Diagnostic profiler and PNG recording use separate runs.'
    product=(Get-TaskHashes (Get-ChildItem -LiteralPath $taskProduct -File | Where-Object {$_.Extension -in '.dll','.exe','.json'}))
    shaders=(Get-TaskHashes (Get-ChildItem -LiteralPath $ShadersDirectory -File))
    sources=(Get-TaskHashes $taskSources)
    note='Capture immediately after the matching build/run, while sources are fixed. GPU temperature/power are post-run observations.'
}
$taskManifest | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $taskRun 'manifest.json')
Write-Output (Join-Path $taskRun 'manifest.json')
