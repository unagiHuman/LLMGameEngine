#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ProgramPath,[Parameter(Mandatory)][string]$OutputDirectory,[string]$ShaderDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskProgram=[IO.Path]::GetFullPath($ProgramPath,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
if(-not(Test-Path -LiteralPath $taskProgram -PathType Leaf)){throw 'Use the built Samples.PhysicsController.dll.'}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskPrimary=Join-Path $taskOutput 'primary';$taskResume=Join-Path $taskOutput 'resume'
& $taskDotnet $taskProgram --verify-ragdoll --output $taskPrimary
if($LASTEXITCODE-ne0){throw 'Ragdoll verification failed; retain its report.'}
& $taskDotnet $taskProgram --resume-ragdoll (Join-Path $taskPrimary 'ragdoll-landing-midpoint.state') --expected (Join-Path $taskPrimary 'ragdoll-landing-final.state') --output $taskResume
if($LASTEXITCODE-ne0){throw 'Ragdoll separate-process resume failed.'}
$taskFirst=Get-Content -LiteralPath (Join-Path $taskPrimary 'report.json') -Raw|ConvertFrom-Json
$taskSecond=Get-Content -LiteralPath (Join-Path $taskResume 'report.json') -Raw|ConvertFrom-Json
if($taskFirst.processId-eq$taskSecond.processId){throw 'Expected separate processes.'}
if($ShaderDirectory){
    $taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
    & $taskDotnet $taskProgram --verify-ragdoll-skin --shaders $taskShaders --state (Join-Path $taskPrimary 'ragdoll-landing-final.state') --output (Join-Path $taskOutput 'gpu')
    if($LASTEXITCODE-ne0){throw 'Ragdoll GPU skin verification failed.'}
}
[PSCustomObject]@{status='passed';primaryChecks=$taskFirst.checks;resumeChecks=$taskSecond.checks;programSha256=(Get-FileHash -LiteralPath $taskProgram -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'summary.json') -Encoding utf8
