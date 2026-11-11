#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before2','after1','after2','final1','final2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$copy="$work/artifacts/rv-b1";$product="$copy/deliverables/$Run/CoastalShallows";$out="$copy/deliverables/$Run/verification";$audit=[IO.Path]::GetFullPath((Join-Path $out 'audit'))
if(-not $audit.StartsWith([IO.Path]::GetFullPath($copy)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "B_COPY_BOUNDARY $audit"}
for($a=$audit;$a -and $a.StartsWith([IO.Path]::GetFullPath($copy),[StringComparison]::OrdinalIgnoreCase);$a=[IO.Path]::GetDirectoryName($a)){if((Test-Path -LiteralPath $a) -and ((Get-Item -LiteralPath $a -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "B_COPY_REDIRECT $a"}}
if(Test-Path -LiteralPath $out){throw 'B verification output already exists'};Write-Host "B_COPY_DELETE_TARGET $audit"
With-Gpu "b-$Run-verify" {Measure-Process "b-$Run-verify" 'pwsh' @('-NoProfile','-File',"$copy/scripts/verify.ps1",'-Product',$product,'-Out',$out)}
$report=Join-Path $out 'verification.json';if(-not [IO.File]::Exists($report)){throw 'B verification report missing'}
Copy-Item -LiteralPath $report -Destination (Join-Path $stage "b-$Run-verification.json")
$v=Get-Content -LiteralPath $report -Raw|ConvertFrom-Json
Write-Host ('B_VERIFY_SUMMARY '+($v.summary|ConvertTo-Json -Compress))
if(-not $v.integrity.pass -or -not $v.cli.pass -or -not $v.cli.framesSemantics.identical -or -not $v.cli.argumentValidation.pass -or -not $v.audit.pass -or $v.ui.passed -ne $v.ui.total -or $v.ui.total -ne 9 -or $v.logs.unexpectedFatal -ne 0 -or $v.logs.classified.vulkanErrors -ne 0 -or $v.logs.classified.deviceLost -ne 0 -or $v.logs.classified.shaderErrors -ne 0){throw 'B_VERIFY_FAILED: original result JSON contains a failed check.'}
