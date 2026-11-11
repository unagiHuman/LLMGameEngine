#Requires -Version 7
param([Parameter(Mandatory)][string]$ProductDirectory)
$ErrorActionPreference='Stop';$copy=$env:RV_B_COPY;$evidence=$env:RV_EVIDENCE
if(-not $copy -or -not $evidence){throw 'RV_B_ADAPTER_INPUT'}
$out=Join-Path $evidence ('b-verification-'+[guid]::NewGuid().ToString('N'))
$root=[IO.Path]::GetFullPath($evidence);$audit=[IO.Path]::GetFullPath((Join-Path $out 'audit'))
if(-not $audit.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'RV_B_ADAPTER_BOUNDARY'}
for($a=$audit;$a -and $a.StartsWith($root,[StringComparison]::OrdinalIgnoreCase);$a=[IO.Path]::GetDirectoryName($a)){if((Test-Path -LiteralPath $a) -and ((Get-Item -LiteralPath $a -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'RV_B_ADAPTER_REDIRECT'}}
Write-Host 'RV_VALIDATION_START b-game-owned'
& pwsh -NoProfile -File (Join-Path $copy 'scripts/verify.ps1') -Product $ProductDirectory -Out $out
if($LASTEXITCODE -ne 0){throw 'RV_B_VERIFY_PROCESS'}
& pwsh -NoProfile -File (Join-Path $PSScriptRoot 'b-result-gate.ps1') -Report (Join-Path $out 'verification.json')
if($LASTEXITCODE -ne 0){throw 'RV_B_VERIFY_RESULT'}
Write-Host 'RV_VALIDATION_END b-game-owned'
