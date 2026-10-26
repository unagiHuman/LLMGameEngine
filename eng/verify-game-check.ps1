param([Parameter(Mandatory)][string]$Sdk,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($Sdk);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path $out){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($out)
$game=Join-Path $out 'CheckProbe';$results=@()
& pwsh -NoProfile -File (Join-Path $sdk 'new-game.ps1') -Name CheckProbe -OutputDirectory $game *> (Join-Path $out 'generate.log')
if($LASTEXITCODE){throw 'Check probe generation failed'}
function Check([string]$Name,[string[]]$Options,[bool]$Pass,[string]$Diagnostic=''){
    $log=Join-Path $out ($Name+'.log')
    & pwsh -NoProfile -File (Join-Path $game 'check.ps1') @Options *> $log
    $code=$LASTEXITCODE;$lines=@(Get-Content $log);$text=$lines -join "`n"
    if($lines.Count -gt 30 -or ($code -eq 0) -ne $Pass -or $text.Contains('ALL PASS') -ne $Pass){throw ('Invalid short result: '+$Name+'; '+$text)}
    if($Diagnostic -and -not $text.Contains($Diagnostic)){throw ('Missing first diagnostic: '+$Name)}
    $entry=$lines|Where-Object {$_ -like 'Logs: *'}|Select-Object -Last 1
    if(-not $entry){throw 'Missing log location'}
    $summary=Get-Content (Join-Path $entry.Substring(6) 'summary.json') -Raw|ConvertFrom-Json
    if(@($summary.stages|Where-Object name -CEQ 'Build').Count -ne 1){throw 'Expected one Build'}
    if(@($summary.stages|Where-Object {-not(Test-Path $_.log)}).Count){throw 'Missing complete stage log'}
    $script:results+=@{name=$Name;passed=$true;expectedSuccess=$Pass;exitCode=$code;lines=$lines.Count;summary=$summary}
    [IO.File]::WriteAllText((Join-Path $out 'results.json'),($script:results|ConvertTo-Json -Depth 20))
}
Check 'gpu-smoke' @('-Gpu','-Smoke') $true
$inputPath=Join-Path $out 'input.json'
[IO.File]::WriteAllText($inputPath,'{"schemaVersion":1,"events":[{"atMs":0,"kind":"key","key":"space","down":true},{"atMs":80,"kind":"key","key":"space","down":false}]}')
Check 'script' @('-Script',$inputPath) $true
[IO.File]::WriteAllText((Join-Path $game 'self-test.ps1'),"param([string]`$ProductDirectory,[switch]`$Gpu)`nWrite-Output 'CHECK_PROBE_REJECT: value=7'`nexit 7`n")
Check 'selfcheck-failure' @('-Gpu','-Smoke') $false 'CHECK_PROBE_REJECT'
if($results[-1].summary.stages.Count-ne2 -or $results[-1].summary.stages[-1].exitCode-ne7){throw 'Failed selfcheck did not stop later stages'}
[IO.File]::Copy((Join-Path $game 'GameRules.cs'),(Join-Path $out 'GameRules.original.txt'),$false)
[IO.File]::AppendAllText((Join-Path $game 'GameRules.cs'),"`ninvalid compile probe`n")
Check 'build-failure' @('-Gpu','-Smoke') $false 'error CS'
if($results[-1].summary.stages.Count-ne1){throw 'Failed Build did not stop later stages'}
Write-Output 'check: GPU+smoke, Script, selfcheck rejection and compiler diagnostic PASS'
