#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Sdk,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime = 'CoreCLR'
)
$ErrorActionPreference = 'Stop'
$sdkRoot = [IO.Path]::GetFullPath($Sdk)
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Choose a new verification output directory.' }
[void][IO.Directory]::CreateDirectory($output)

. (Join-Path $sdkRoot 'dotnet-host.ps1')
$dotnet = Resolve-BinarySdkDotnet -SdkRoot $sdkRoot
$example = Join-Path $sdkRoot 'examples/gltf-pbr-maps'
$fixtures = Join-Path $output 'fixtures'
& node (Join-Path $example 'generate.mjs') $fixtures
if ($LASTEXITCODE -ne 0) { throw 'glTF fixture generation failed.' }

$game = Join-Path $output 'game'
$products = Join-Path $output 'product'
& pwsh -NoProfile -File (Join-Path $sdkRoot 'new-game.ps1') -Template game-skeleton -Name GltfCheck -OutputDirectory $game -Dotnet $dotnet *> (Join-Path $output 'generate.log')
if ($LASTEXITCODE -ne 0) { throw 'glTF example generation failed. See generate.log.' }
Copy-Item -LiteralPath (Join-Path $example 'Program.cs') -Destination $game
Copy-Item -LiteralPath (Join-Path $sdkRoot 'examples/scene-environment/StudioHdr.cs') -Destination $game
& pwsh -NoProfile -File (Join-Path $sdkRoot 'build-game.ps1') -Project $game -Runtime $Runtime -OutputDirectory $products -Dotnet $dotnet *> (Join-Path $output 'build.log')
if ($LASTEXITCODE -ne 0) { throw 'glTF example build failed. See build.log.' }

$capture = Join-Path $output 'capture'
$log = Join-Path $output 'capture.log'
if ($Runtime -eq 'NativeAOT') {
    & (Join-Path $products 'GltfCheck.exe') $sdkRoot $fixtures $capture *> $log
} else {
    & $dotnet (Join-Path $products 'GltfCheck.dll') $sdkRoot $fixtures $capture *> $log
}
if ($LASTEXITCODE -ne 0) { throw 'glTF orientation verification failed. See capture.log.' }
$image = Join-Path $capture 'orientation.ppm'
if (-not (Test-Path -LiteralPath $image -PathType Leaf)) { throw 'The orientation capture is missing.' }
[ordered]@{ status = 'passed'; runtime = $Runtime; imageSha256 = (Get-FileHash -LiteralPath $image).Hash } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'report.json') -Encoding utf8
Write-Output $output
