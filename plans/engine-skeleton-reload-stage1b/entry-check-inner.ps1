#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$missing=Join-Path $stage 'entry-control-missing';if(Test-Path -LiteralPath $missing){throw 'ENTRY_FIXTURE_EXISTS'}
foreach($case in @(@{name='Debug';product='debug-product';expected='GAME_DEV_CONTROL_MISSING'},@{name='Release';product='product-v5';expected='shaders new-output'})){
 $dll=Join-Path $stage ("cpu/"+$case.product+'/SkeletonNext.dll')
 $result=& $dotnet $dll --dev-host (Join-Path $sdk 'shaders') (Join-Path $stage 'entry-output') $missing '-' '-1' 2>&1
 if($LASTEXITCODE -eq 0 -or ($result -join "`n") -notmatch [regex]::Escape($case.expected)){throw ("ENTRY_GATE_FAILED "+$case.name+': '+($result -join "`n"))}
 Write-Host ("ENTRY_GATE_PASS "+$case.name)
}
