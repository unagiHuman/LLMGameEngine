[CmdletBinding()]param([ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='Wasm',[int]$Port=8794,[switch]$SelfTest)
$taskArguments=@{Runtime=$Runtime;Port=$Port;ConsumerReport='artifacts/instant-game-alpha-linear-20261021/consumer/report.json';SelfTest=$SelfTest}
& (Join-Path $PSScriptRoot 'play-transparency.ps1') @taskArguments
exit $LASTEXITCODE
