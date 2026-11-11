#Requires -Version 7
param([Parameter(Mandatory)][string]$ProductDirectory,[Parameter(Mandatory)][string]$OutputZip)
$ErrorActionPreference='Stop';$copy=$env:RV_B_COPY;$evidence=$env:RV_EVIDENCE
if(-not $copy -or -not $evidence){throw 'RV_B_ADAPTER_INPUT'}
$check=[IO.Path]::GetFullPath((Join-Path $copy 'work/zip check'));$root=[IO.Path]::GetFullPath($copy)
if(-not $check.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'RV_B_ADAPTER_BOUNDARY'}
for($a=$check;$a -and $a.StartsWith($root,[StringComparison]::OrdinalIgnoreCase);$a=[IO.Path]::GetDirectoryName($a)){if((Test-Path -LiteralPath $a) -and ((Get-Item -LiteralPath $a -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'RV_B_ADAPTER_REDIRECT'}}
Write-Host 'RV_PACKAGE_START b-game-owned'
& pwsh -NoProfile -File (Join-Path $copy 'scripts/package-zip.ps1') -Product $ProductDirectory -Zip $OutputZip
if($LASTEXITCODE -ne 0){throw 'RV_B_PACKAGE_PROCESS'}
$report=Join-Path $copy 'deliverables/zip-check.json';$v=Get-Content -LiteralPath $report -Raw|ConvertFrom-Json
if(-not $v.pass -or @($v.launch|Where-Object {$_.originalExit -ne 0 -or $_.fatal}).Count){throw 'RV_B_PACKAGE_RESULT'}
$target=Join-Path $evidence ('b-zip-check-'+[guid]::NewGuid().ToString('N')+'.json');[IO.Directory]::CreateDirectory($evidence)|Out-Null;Copy-Item -LiteralPath $report -Destination $target
Write-Host 'RV_PACKAGE_END b-game-owned'
