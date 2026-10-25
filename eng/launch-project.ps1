#Requires -Version 7.0
# Detached logging owner for Engine.Cli project open. The visible Console can
# outlive the CLI without retaining its stdout/stderr pipe handles.
[CmdletBinding()]
param(
    [ValidateSet('CoreCLR', 'NativeAOT')][string]$Runtime = 'CoreCLR',
    [ValidateSet('Sample', 'SdkV2')][string]$Game = 'SdkV2',
    [string]$SdkProject,
    [string]$Pipeline,
    [long]$PipelineInputBytes = 0,
    [string]$WaterConfiguration,
    [string]$PipelineReload,
    [string]$ProbeFile,
    [string]$VisibilityFile,
    [string]$ProbeAuthoring,
    [switch]$GpuGameView,
    [ValidateSet(0,2,3)][int]$GpuPresentContexts = 0,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$LaunchReceipt
)
$ErrorActionPreference = 'Stop'
$taskArguments = @{ Runtime = $Runtime; Game = $Game; OutputDirectory = $OutputDirectory; LaunchReceipt = $LaunchReceipt }
if ($SdkProject) { $taskArguments.SdkProject = $SdkProject }
if ($Pipeline) { $taskArguments.Pipeline = $Pipeline }
if ($PipelineInputBytes) { $taskArguments.PipelineInputBytes = $PipelineInputBytes }
if ($WaterConfiguration) { $taskArguments.WaterConfiguration = $WaterConfiguration }
if ($PipelineReload) { $taskArguments.PipelineReload = $PipelineReload }
if ($ProbeFile) { $taskArguments.ProbeFile = $ProbeFile }
if ($VisibilityFile) { $taskArguments.VisibilityFile = $VisibilityFile }
if ($ProbeAuthoring) { $taskArguments.ProbeAuthoring = $ProbeAuthoring }
if ($GpuGameView) { $taskArguments.GpuGameView = $true }
if ($GpuPresentContexts) { if (-not $GpuGameView) { throw 'GpuPresentContexts requires GpuGameView.' }; $taskArguments.GpuPresentContexts = $GpuPresentContexts }
try { & (Join-Path $PSScriptRoot 'open-development.ps1') @taskArguments *> ($OutputDirectory + '.launcher.log') }
catch { $_ | Out-String | Add-Content -LiteralPath ($OutputDirectory + '.launcher.log'); exit 1 }
