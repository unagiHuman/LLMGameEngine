param(
    [Parameter(Mandatory=$true)][string]$Program,
    [Parameter(Mandatory=$true)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$programPath=[IO.Path]::GetFullPath($Program,$root)
$outputPath=[IO.Path]::GetFullPath($OutputDirectory,$root)
if(!(Test-Path -LiteralPath $programPath -PathType Leaf)){throw 'Pass a built Samples.PhysicsController.dll.'}
if(Test-Path -LiteralPath $outputPath){throw 'Use a new output directory.'}
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'
Push-Location $root
try {
    New-Item -ItemType Directory -Path $outputPath | Out-Null
    & $dotnet $programPath --verify-coupled --output (Join-Path $outputPath 'cpu')
    if($LASTEXITCODE -ne 0){throw 'Coupled26 CPU checks failed.'}
    & $dotnet $programPath --resume-coupled (Join-Path $outputPath 'cpu/pending.game') --output (Join-Path $outputPath 'resume')
    if($LASTEXITCODE -ne 0){throw 'Coupled26 separate-process resume failed.'}
    $expected=Get-FileHash -LiteralPath (Join-Path $outputPath 'cpu/expected.game') -Algorithm SHA256
    $actual=Get-FileHash -LiteralPath (Join-Path $outputPath 'resume/resumed.game') -Algorithm SHA256
    if($expected.Hash -ne $actual.Hash){throw 'Coupled26 full Game bytes differ after resume.'}
    $cpu=Get-Content -LiteralPath (Join-Path $outputPath 'cpu/report.json') -Raw | ConvertFrom-Json
    $resume=Get-Content -LiteralPath (Join-Path $outputPath 'resume/report.json') -Raw | ConvertFrom-Json
    @{status='passed';checks=$cpu.checks+$resume.checks;producer=$cpu.processId;consumer=$resume.processId;resumeSha256=$actual.Hash.ToLowerInvariant();scope='Focused Windows CoreCLR Coupled26; no GPU or legacy full matrix.'} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outputPath 'report.json') -Encoding utf8NoBOM
    Write-Output 'Coupled26 CPU and separate-process resume passed.'
} finally {Pop-Location}
