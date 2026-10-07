#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$ProgramPath)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
if(-not(Test-Path -LiteralPath $taskProgram -PathType Leaf)){throw 'ProgramPath must name the built Samples.PhysicsController.dll.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
Push-Location $taskRoot
try {
 & $taskDotnet $taskProgram --verify-joint-types --output (Join-Path $taskOutput 'cpu')
 if($LASTEXITCODE-ne0){throw 'Joint28 CPU checks failed; keep the report.'}
 & $taskDotnet $taskProgram --resume-joint-types (Join-Path $taskOutput 'cpu/pending.game') --output (Join-Path $taskOutput 'resume')
 if($LASTEXITCODE-ne0){throw 'Joint28 resume checks failed; keep the report.'}
 $taskExpected=([IO.File]::ReadAllText((Join-Path $taskOutput 'cpu/expected.sha256'))).Trim()
 $taskActual=(Get-FileHash -LiteralPath (Join-Path $taskOutput 'resume/resumed.game') -Algorithm SHA256).Hash.ToLowerInvariant()
 if($taskActual-cne$taskExpected){throw 'Separate-process Joint28 fullsave mismatch.'}
 [ordered]@{status='passed';scope='Targeted Windows CoreCLR CPU and separate-process resume';sha256=$taskActual}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'summary.json') -Encoding utf8
} finally {Pop-Location}
