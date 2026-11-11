#Requires -Version 7
param([Parameter(Mandatory)][string]$Report)
$ErrorActionPreference='Stop';$v=Get-Content -LiteralPath $Report -Raw|ConvertFrom-Json
if(-not $v.integrity.pass -or -not $v.cli.pass -or -not $v.cli.framesSemantics.identical -or -not $v.cli.argumentValidation.pass -or -not $v.audit.pass -or $v.ui.passed -ne $v.ui.total -or $v.ui.total -ne 9 -or $v.logs.unexpectedFatal -ne 0 -or $v.logs.classified.vulkanErrors -ne 0 -or $v.logs.classified.deviceLost -ne 0 -or $v.logs.classified.shaderErrors -ne 0){throw 'B_VERIFY_FAILED: original result JSON contains a failed check.'}
Write-Output 'B_VERIFY_PASS'
