#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before2','after1','after2','final1','final2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$copy="$work/artifacts/rv-b1";$product="$copy/deliverables/$Run/CoastalShallows";$zip="$copy/deliverables/$Run/CoastalShallows-win-x64.zip";$check=[IO.Path]::GetFullPath((Join-Path $copy 'work/zip check'))
if(-not $check.StartsWith([IO.Path]::GetFullPath($copy)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "B_COPY_BOUNDARY $check"}
foreach($p in @($check,$zip)){for($a=[IO.Path]::GetFullPath($p);$a -and $a.StartsWith([IO.Path]::GetFullPath($copy),[StringComparison]::OrdinalIgnoreCase);$a=[IO.Path]::GetDirectoryName($a)){if((Test-Path -LiteralPath $a) -and ((Get-Item -LiteralPath $a -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "B_COPY_REDIRECT $a"}}}
if(Test-Path -LiteralPath $zip){throw 'B zip already exists'};Write-Host "B_COPY_DELETE_TARGET $check"
With-Gpu "b-$Run-package" {Measure-Process "b-$Run-package" 'pwsh' @('-NoProfile','-File',"$copy/scripts/package-zip.ps1",'-Product',$product,'-Zip',$zip)}
$report=Join-Path $copy 'deliverables/zip-check.json';if(-not [IO.File]::Exists($report)){throw 'B zip report missing'}
Copy-Item -LiteralPath $report -Destination (Join-Path $stage "b-$Run-zip-check.json")
$v=Get-Content -LiteralPath $report -Raw|ConvertFrom-Json;Write-Host "B_PACKAGE_PASS $($v.pass)"
if(-not $v.pass -or @($v.launch|Where-Object {$_.originalExit -ne 0 -or $_.fatal}).Count){throw 'B_PACKAGE_FAILED: original result JSON contains a failed check.'}
