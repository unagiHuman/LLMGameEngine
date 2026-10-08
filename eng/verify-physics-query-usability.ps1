#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$ProgramPath)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
if(-not(Test-Path -LiteralPath $taskProgram -PathType Leaf)){throw 'ProgramPath must name the built Samples.PhysicsController.dll.'}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
Push-Location $taskRoot
try {
 & $taskDotnet $taskProgram --verify-query-usability --output $taskOutput
 if($LASTEXITCODE-ne0){throw 'Query usability checks failed; keep the report.'}
} finally {Pop-Location}
