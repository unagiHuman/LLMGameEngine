#Requires -Version 7
$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$fixture="$work/artifacts/rv-lock-fixture";$stage="$root/artifacts/engine-release-verify-speed/stage1"
if(Test-Path -LiteralPath $fixture){throw 'fixture exists'};New-Item -ItemType Directory -Path "$fixture/sources" -Force|Out-Null;[IO.File]::WriteAllText("$fixture/payload.bin",'original');[IO.File]::WriteAllText("$fixture/sources/reference.txt",'ignored')
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile("$work/eng/binary-sdk/invoke-verified-sdk.ps1",[ref]$tokens,[ref]$errors);if($errors.Count){throw ($errors|Out-String)}
$f=$ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)|Where-Object Name -CEQ 'Open-SdkReadLocks';Invoke-Expression $f.Extent.Text
$handles=Open-SdkReadLocks $fixture
try{
 $writeDenied=$false;try{[IO.File]::WriteAllText("$fixture/payload.bin",'modified')}catch [IO.IOException]{$writeDenied=$true}
 $deleteDenied=$false;try{[IO.File]::Delete("$fixture/payload.bin")}catch [IO.IOException]{$deleteDenied=$true}
 if(-not $writeDenied -or -not $deleteDenied -or [IO.File]::ReadAllText("$fixture/payload.bin") -cne 'original' -or $handles.Count -ne 1){throw 'SDK_FLOW_LOCK_FIXTURE'}
}finally{foreach($h in $handles){$h.Dispose()}}
$writer=[IO.File]::Open("$fixture/payload.bin",[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite)
try{$fallback=$false;try{$unexpected=Open-SdkReadLocks $fixture;foreach($h in $unexpected){$h.Dispose()}}catch [IO.IOException]{$fallback=$true};if(-not $fallback){throw 'SDK_FLOW_LOCK_CONTENTION'}}finally{$writer.Dispose()}
@{writeDenied=$writeDenied;deleteDenied=$deleteDenied;writerCausesFallback=$fallback;sourceReferenceExcluded=$true}|ConvertTo-Json|Set-Content -LiteralPath "$stage/lock-fixture-result.json" -Encoding utf8
