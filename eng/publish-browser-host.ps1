[CmdletBinding()]param([Parameter(Mandatory)][string]$Product,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $taskOutput){throw 'Output exists'}
$taskProduct=[IO.Path]::GetFullPath($Product)
foreach($taskName in @('BrowserHostStarter.js','BrowserHostStarter.wasm')){if(-not(Test-Path -LiteralPath (Join-Path $taskProduct $taskName))){throw 'Missing actual WASM product'}}
$null=New-Item -ItemType Directory -Path $taskOutput
Copy-Item -LiteralPath (Join-Path $taskProduct 'BrowserHostStarter.js'),(Join-Path $taskProduct 'BrowserHostStarter.wasm') -Destination $taskOutput
Get-ChildItem -LiteralPath (Join-Path $taskRoot 'examples/BrowserHostStarter/web') -File|Copy-Item -Destination $taskOutput
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'webgpu-sdk/game-host.mjs') -Destination $taskOutput
[ordered]@{schemaVersion=1;profile='common-game-host-web-lab-v1';runtime='NativeAOT-LLVM';files=@(Get-ChildItem -LiteralPath $taskOutput -File|ForEach-Object{[ordered]@{name=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskOutput 'publication.json') -Encoding utf8
Write-Output $taskOutput
