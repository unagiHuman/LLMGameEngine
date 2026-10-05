#Requires -Version 7.0
# Detached logging owner for Engine.Cli project open. The visible Console can
# outlive the CLI without retaining its stdout/stderr pipe handles.
[CmdletBinding()]
param(
    [ValidateSet('CoreCLR', 'NativeAOT')][string]$Runtime = 'CoreCLR',
    [ValidateSet('Sample', 'SdkV2')][string]$Game = 'SdkV2',
    [string]$SdkProject,
    [string]$Pipeline,
    [switch]$GpuGameView,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$LaunchReceipt
)
$ErrorActionPreference = 'Stop'
$taskArguments = @{ Runtime = $Runtime; Game = $Game; OutputDirectory = $OutputDirectory; LaunchReceipt = $LaunchReceipt }
if ($SdkProject) { $taskArguments.SdkProject = $SdkProject }
if ($Pipeline) { $taskArguments.Pipeline = $Pipeline }
if ($GpuGameView) { $taskArguments.GpuGameView = $true }
try { & (Join-Path $PSScriptRoot 'open-development.ps1') @taskArguments *> ($OutputDirectory + '.launcher.log') }
catch { $_ | Out-String | Add-Content -LiteralPath ($OutputDirectory + '.launcher.log'); exit 1 }
