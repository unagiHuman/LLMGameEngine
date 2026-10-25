#Requires -Version 7.0
# Read-only metadata for timeout analysis and SDK/manifest comparisons.
$ErrorActionPreference='Stop'
$out=$PSScriptRoot
$a=Get-Content (Join-Path $out analysis.json) -Raw|ConvertFrom-Json -DateKind String
$inputs=@(Get-Content (Join-Path $out input-fingerprints.json) -Raw|ConvertFrom-Json)
function Record([string]$p){
 $f=Get-Item -LiteralPath $p
 $script:inputs+=@{path=$f.FullName;sha256=(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant();bytes=$f.Length}
 return @{path=$f.FullName;bytes=$f.Length;sha256=(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant();lastWriteTimeUtc=$f.LastWriteTimeUtc.ToString('o')}
}
$s=$a|Where-Object {$_.round -eq 'r5b' -and $_.taskId -eq 'm2-bowling'}
$selfchecks=@(foreach($t in $s.toolEvidence|Where-Object action -eq SelfCheck){
 $b=Record (Join-Path $t.output build.log);$c=Record (Join-Path $t.output checker.json)
 @{at=$t.at;output=$t.output;status=$t.checker.status;buildLog=$b;checkerJson=$c;buildPlusCheckFileSeconds=([DateTimeOffset]::Parse($c.lastWriteTimeUtc)-[DateTimeOffset]::Parse($t.at)).TotalSeconds;checkerFileGapSeconds=([DateTimeOffset]::Parse($c.lastWriteTimeUtc)-[DateTimeOffset]::Parse($b.lastWriteTimeUtc)).TotalSeconds}
})
$formal=@(foreach($attempt in $s.attempts|Where-Object action -ne Build){
 $dir=$attempt.directory
 @{action=$attempt.action;startedAt=$attempt.startedAt;checkerExit=$attempt.checkerExit;buildLog=(Record (Join-Path $dir build.log));checkerLog=(Record (Join-Path $dir checker.log));ppm=(Record (Join-Path $dir two-throws-save.ppm));checkerJsonExists=(Test-Path (Join-Path $dir checker.json));dll=(Record (Join-Path $dir game/MiniGame.dll))}
})
$selfDll=Record (Join-Path $s.toolEvidence[-2].output game/MiniGame.dll)
$timeout=@{run=$s.run;formal=$formal;selfchecks=$selfchecks;lastSelfcheckDll=$selfDll;timestampCaveat='Filesystem metadata, not stopwatch or stage trace. Selfcheck has no explicit checker timeout; formal checker has 30 seconds. DLL identity is not assumed.'}
foreach($f in @('formal-Check.log','formal-Finish.log','frozen/eng/eval-minigame.ps1','frozen/eng/eval-agent-tools.ps1','frozen/eval/minigames/shared/Program.cs')){$null=Record (Join-Path $s.run $f)}
$sdks=Get-Content (Join-Path $out sdk-inputs.json) -Raw|ConvertFrom-Json
$old=Get-Content (Join-Path ($sdks|Where-Object round -eq r5a).path binary-sdk.json) -Raw|ConvertFrom-Json
$new=Get-Content (Join-Path ($sdks|Where-Object round -eq r5b).path binary-sdk.json) -Raw|ConvertFrom-Json
$map=@{};foreach($f in $old.files){$map[$f.path]=$f.sha256}
$diff=@($new.files|Where-Object {$map[$_.path] -ne $_.sha256}|Select-Object path,sha256)
$comparison=@{r5aRevision=$old.sourceRevision;r5bRevision=$new.sourceRevision;changedManifestEntries=$diff.Count;newManifestEntries=$new.files.Count;changedPaths=@($diff.path);note='Manifest declarations; not an assertion that changed Physics DLL hash means changed physics algorithms.'}
foreach($name in @('m2-timeout.json','sdk-comparison.json','input-fingerprints.json')){
 $value=switch($name){'m2-timeout.json'{$timeout};'sdk-comparison.json'{$comparison};default{@($inputs|Group-Object path|ForEach-Object {$_.Group[-1]})}}
 [IO.File]::WriteAllText((Join-Path $out $name),(ConvertTo-Json -InputObject $value -Depth 15).Replace("`r`n","`n")+"`n")
}
Write-Output 'Saved timeout metadata and SDK comparison; no game execution.'
