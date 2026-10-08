#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProgramPath,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(2,256)][int]$Count=64,
    [switch]$DisableTiering
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
if(-not(Test-Path -LiteralPath $taskProgram -PathType Leaf)){throw 'ProgramPath must name the built Samples.PhysicsController.dll.'}
$priorTiering=[Environment]::GetEnvironmentVariable('DOTNET_TieredCompilation','Process')
Push-Location $taskRoot
try {
    if($DisableTiering){$env:DOTNET_TieredCompilation='0'}
    & (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $taskProgram --benchmark-physics-scale --count $Count --output $taskOutput
    if($LASTEXITCODE-ne0){throw 'Scale benchmark failed; keep the report.'}
    [PSCustomObject]@{count=$Count;tieredCompilation=[Environment]::GetEnvironmentVariable('DOTNET_TieredCompilation','Process');program=$taskProgram;programSha256=(Get-FileHash -LiteralPath $taskProgram -Algorithm SHA256).Hash.ToLowerInvariant()} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'invocation.json') -Encoding utf8
} finally {
    [Environment]::SetEnvironmentVariable('DOTNET_TieredCompilation',$priorTiering,'Process')
    Pop-Location
}
