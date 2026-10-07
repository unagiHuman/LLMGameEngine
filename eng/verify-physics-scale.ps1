#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProgramPath,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
if(-not(Test-Path -LiteralPath $taskProgram -PathType Leaf)){throw 'ProgramPath must name the built Samples.PhysicsController.dll.'}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
New-Item -ItemType Directory -Path $taskOutput | Out-Null
Push-Location $taskRoot
try {
    $primary=Join-Path $taskOutput 'primary'
    $resume=Join-Path $taskOutput 'resume'
    $hull=Join-Path $taskOutput 'hull-controller'
    & $taskDotnet $taskProgram --verify-physics-scale --output $primary
    if($LASTEXITCODE-ne0){throw 'Scale verification failed; keep the report.'}
    & $taskDotnet $taskProgram --resume-physics-scale (Join-Path $primary 'scale-warm.state') --output $resume
    if($LASTEXITCODE-ne0){throw 'Scale resume failed; keep the report.'}
    $expected=[IO.File]::ReadAllBytes((Join-Path $primary 'scale-final.state'))
    $actual=[IO.File]::ReadAllBytes((Join-Path $resume 'resumed.state'))
    if(-not [System.Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($expected,$actual)){throw 'Separate-process resumed bytes differ.'}
    $primaryReport=Get-Content -LiteralPath (Join-Path $primary 'report.json') -Raw | ConvertFrom-Json
    $resumeReport=Get-Content -LiteralPath (Join-Path $resume 'report.json') -Raw | ConvertFrom-Json
    if($primaryReport.processId-eq$resumeReport.processId){throw 'Expected separate processes.'}
    & $taskDotnet $taskProgram --verify-hull-controller --output $hull
    if($LASTEXITCODE-ne0){throw 'Affected Hull Controller verification failed; keep the report.'}
    $hullReport=Get-Content -LiteralPath (Join-Path $hull 'report.json') -Raw | ConvertFrom-Json
    [PSCustomObject]@{
        status='passed';primaryChecks=$primaryReport.checks;resumeChecks=$resumeReport.checks
        hullControllerChecks=$hullReport.checks;processIds=@($primaryReport.processId,$resumeReport.processId,$hullReport.processId)
        resumedBytes=$actual.Length;resumedSha256=(Get-FileHash -LiteralPath (Join-Path $resume 'resumed.state') -Algorithm SHA256).Hash.ToLowerInvariant()
        programSha256=(Get-FileHash -LiteralPath $taskProgram -Algorithm SHA256).Hash.ToLowerInvariant()
        scope='Focused Test256, preparation/Island, separate-process full resume and affected Hull Controller CPU; no GPU/full old matrix.'
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
} finally { Pop-Location }
