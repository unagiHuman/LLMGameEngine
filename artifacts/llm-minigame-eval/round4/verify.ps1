#Requires -Version 7.0
# Verify existing analysis/evidence only; no evaluations, builds, or games.
$ErrorActionPreference='Stop'
$out=$PSScriptRoot;$root=[IO.Path]::GetFullPath((Join-Path $out '../../..'))
function Json([string]$p){Get-Content -LiteralPath $p -Raw|ConvertFrom-Json -DateKind String}
$a=@(Json (Join-Path $out analysis.json));$old=@(Json (Join-Path $root 'artifacts/llm-minigame-eval/round3/analysis.json'))
if($a.Count -ne 20){throw 'Expected 20 records'}
foreach($s in $a){
 if($s.tokens -ne (($s.usage.input_tokens|Measure-Object -Sum).Sum+($s.usage.output_tokens|Measure-Object -Sum).Sum)){throw 'Token sum mismatch'}
 if($s.round -like 'r4*'){
  $p=$old|Where-Object {$_.round -eq $s.round -and $_.taskId -eq $s.taskId}
  foreach($key in @('status','agentSeconds','totalSeconds','tokens','firstWrapperBuildAfterSeconds','buildOnlyCalls','selfcheckCpu','selfcheckGpu','wrapperCompileFailures','formalBuilds','formalBuildFailures','changedFiles','linesAdded','linesRemoved','commandCount','transcriptSha256')){if($s.$key -ne $p.$key){throw "Prior mismatch: $key"}}
 }
 if($s.formalBuilds -ne 3 -or $s.formalBuildFailures -ne 0){throw 'Formal build mismatch'}
 if($s.round -like 'r5*'){
  if($s.round -eq 'r5b' -and $s.taskId -eq 'm2-bowling'){
   if($s.status -ne 'failed' -or -not $s.checks.replay.timedOut -or $s.checks.replay.exitCode -ne 124 -or $s.formalExitCodes.Check -ne 1 -or $s.formalExitCodes.Finish -ne 1){throw 'Timeout mismatch'}
  }elseif($s.status -ne 'passed' -or @($s.checks.headless.cases).Count -ne 2 -or @($s.checks.headless.cases|Where-Object passed -ne $true).Count){throw 'Formal case mismatch'}
 }
}
$f=@(Json (Join-Path $out frozen-inputs.json));$groups=@($f|Group-Object taskId,file)
if($groups.Count -ne 10){throw 'Expected ten frozen-input groups'}
foreach($g in $groups){if($g.Count -ne 4 -or @($g.Group.sha256|Sort-Object -Unique).Count -ne 1){throw 'Frozen input mismatch'}}
$h=@(Json (Join-Path $out harness-inputs.json));$reference=($h[0].files|Sort-Object path|ConvertTo-Json -Depth 5 -Compress)
foreach($r in $h){if($r.version -ne 5 -or ($r.files|Sort-Object path|ConvertTo-Json -Depth 5 -Compress) -cne $reference){throw 'Harness file mismatch'}}
if(@($a.manifestSha256|Sort-Object -Unique).Count -ne 1){throw 'Manifest differs'}
$inputs=@(Json (Join-Path $out input-fingerprints.json))
foreach($p in $inputs){if((Get-FileHash -LiteralPath $p.path).Hash.ToLowerInvariant() -cne $p.sha256){throw "Input changed: $($p.path)"}}
$commands=@(Json (Join-Path $out transcript-index.json));$n=@(Json (Join-Path $out nonzero-commands.json))
$failed=@($commands|Where-Object {$null -ne $_.exit -and $_.exit -ne 0})
if($n.Count -ne $failed.Count){throw 'Nonzero count mismatch'}
foreach($c in $failed){$row=@($n|Where-Object {$_.round -eq $c.round -and $_.taskId -eq $c.taskId -and $_.line -eq $c.line -and $_.id -eq $c.id -and $_.exit -eq $c.exit});if($row.Count -ne 1 -or $row[0].category -notin @('E','B','R','W','P','D')){throw 'Classification mismatch'}}
Add-Type -AssemblyName System.Drawing
function Compare-Pixels([string]$ppmPath,[string]$pngPath){
 $bytes=[IO.File]::ReadAllBytes($ppmPath)
 $header=[regex]::Match([Text.Encoding]::ASCII.GetString($bytes,0,64),'\AP6\n(\d+) (\d+)\n255\n')
 if(-not $header.Success){throw 'PPM header'}
 $w=[int]$header.Groups[1].Value;$h=[int]$header.Groups[2].Value
 $png=[Drawing.Bitmap]::new($pngPath)
 try{
  if($png.Width -ne $w -or $png.Height -ne $h -or $bytes.Length -ne $header.Length+$w*$h*3){throw 'Image dimensions'}
  for($y=0;$y -lt $h;$y++){for($x=0;$x -lt $w;$x++){
   $color=$png.GetPixel($x,$y);$p=$header.Length+($y*$w+$x)*3
   if($color.R -ne $bytes[$p] -or $color.G -ne $bytes[$p+1] -or $color.B -ne $bytes[$p+2]){throw 'RGB mismatch'}
  }}
  return $w*$h
 }finally{$png.Dispose()}
}
$captures=@(Json (Join-Path $out captures.json));$pixels=@(foreach($c in $captures){
 if((Split-Path $c.ppm -Parent|Split-Path -Leaf) -ne 'attempt-3'){throw 'Expected Finish capture'}
 foreach($kind in @('ppm','png')){if((Get-FileHash $c.$kind).Hash.ToLowerInvariant() -cne $c.($kind+'Sha256')){throw 'Capture hash mismatch'}}
 @{round=$c.round;taskId=$c.taskId;pixelsCompared=(Compare-Pixels $c.ppm $c.png);equal=$true}
})
if($pixels.Count -ne 10){throw 'Expected ten captures'}
$probe=@(Json (Join-Path $out find-api-probe.json))
if($probe.Count -ne 3 -or $probe[0].plainSignatureLines -ne 14 -or $probe[1].plainSignatureLines -ne 0 -or $probe[2].plainSignatureLines -ne 0 -or @($probe|Where-Object jsonNonemptySignatures -ne 14).Count){throw 'Search probe mismatch'}
$report=[IO.File]::ReadAllText((Join-Path $out report.md));if($report -match '<!-- (metrics|builds|tokens|averages|nonzero|guides|discovery) -->'){throw 'Report table missing'}
foreach($s in $a){$row='|{0}|{1}|{2}|{3:F2}|{4:F2}|{5:F2}|' -f $s.taskId,$s.round,$s.status,$s.agentSeconds,$s.firstWrapperBuildAfterSeconds,$s.totalSeconds;if(-not $report.Contains($row)){throw 'Report metric row mismatch'}}
$receipt=@{scope='Existing evidence and read-only SDK metadata only; no evaluation/build/game execution';priorMetricMatches=10;frozenFourWayGroups=$groups.Count;harnessRunFileSets=$h.Count;inputFilesUnchanged=$inputs.Count;readableCommands=$commands.Count;classifiedNonzeroCommands=$n.Count;r5FormalPassed=9;r5FormalFailed=1;captures=$pixels;passed=$true}
[IO.File]::WriteAllText((Join-Path $out verification.json),($receipt|ConvertTo-Json -Depth 7).Replace("`r`n","`n")+"`n")
Write-Output "Passed: 20 metrics; 10 prior matches; $($inputs.Count) unchanged inputs; $($n.Count) classified nonzero commands; 10 captures independently RGB-verified."
