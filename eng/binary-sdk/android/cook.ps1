# GPU phase only. Run separately from compilation and signing for machines that share a GPU.
param([string]$GameRoot,[string]$Product,[string]$Name,[string]$Work,[string]$Package)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/shaders.ps1"
$result=Invoke-AndroidShaderCook -GameRoot $GameRoot -Product $Product -Name $Name -Work $Work -Package $Package
$result | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$Work/shaders.json" -Encoding utf8
