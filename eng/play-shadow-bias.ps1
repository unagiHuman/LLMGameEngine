[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='Wasm',[int]$Port=8805,[switch]$SelfTest)
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'play-shadow-follow.ps1') -Runtime $Runtime -Port $Port -ConsumerReport 'artifacts/instant-game-shadow-bias-20261022/consumer-v3/report.json' -SelfTest:$SelfTest
exit $LASTEXITCODE
