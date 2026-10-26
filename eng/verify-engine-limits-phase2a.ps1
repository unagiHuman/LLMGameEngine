#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$ProbeProducts,[Parameter(Mandatory)][string]$ShaderDirectory,[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskOutput){throw '新しい確認出力先を指定してください。'}
$taskProducts=[IO.Path]::GetFullPath($ProbeProducts,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if($Runtime-eq'NativeAOT') { & (Join-Path $taskProducts 'Engine.Rendering.PipelineProbe.exe') engine-limits-phase2a $taskOutput $taskShaders }
else { & (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskProducts 'Engine.Rendering.PipelineProbe.dll') engine-limits-phase2a $taskOutput $taskShaders }
if($LASTEXITCODE-ne0){throw '第2段階aの確認に失敗しました。report.jsonと失敗原本を確認してください。'}
Write-Host ('確認完了：'+$taskOutput)
