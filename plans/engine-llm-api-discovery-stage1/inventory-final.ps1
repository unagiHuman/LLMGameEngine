#Requires -Version 7
$ErrorActionPreference='Stop';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/api-discovery-sdk';$out='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-llm-api-discovery/stage1'
& node eng/api-discovery-inventory.cjs verify;if($LASTEXITCODE){exit $LASTEXITCODE}
& node eng/api-discovery-inventory.cjs sdk-check $sdk;if($LASTEXITCODE){exit $LASTEXITCODE}
$allow=@(Get-Content eng/api-discovery-existing-unindexed.json -Raw|ConvertFrom-Json);$code='RELOAD_ORIGIN';if($code -cnotin $allow){throw 'Expected existing JS diagnostic is missing from the allowance'}
$negative=Join-Path $out 'negative-js-allowlist.json';[IO.File]::WriteAllText($negative,(ConvertTo-Json -InputObject @($allow|Where-Object {$_ -cne $code})))
$log=Join-Path $out 'coverage-negative-js.log';& node eng/api-discovery-inventory.cjs verify $negative *> $log
if($LASTEXITCODE -eq 0 -or (Get-Content $log -Raw) -notmatch [regex]::Escape($code)){throw 'Unindexed JS diagnostic negative did not fail'}
Write-Output "PASS JS coverage negative: $code"
