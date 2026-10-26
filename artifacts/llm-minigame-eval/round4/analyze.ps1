#Requires -Version 7.0
# Offline evidence extraction only. Never builds or executes games/evaluations.
[CmdletBinding()] param()
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$out=$PSScriptRoot
$fingerprints=[ordered]@{}
function Read-Evidence([string]$path){
 $path=[IO.Path]::GetFullPath($path)
 $bytes=[IO.File]::ReadAllBytes($path)
 $fingerprints[$path]=@{path=$path;sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes));bytes=$bytes.Length}
 return [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xfeff)
}
function Json([string]$path){return (Read-Evidence $path|ConvertFrom-Json -AsHashtable -DateKind String)}
function Write-Json([string]$name,$value){[IO.File]::WriteAllText((Join-Path $out $name),(ConvertTo-Json -InputObject $value -Depth 40).Replace("`r`n","`n")+"`n")}
$analysis=[Collections.Generic.List[object]]::new()
$commands=[Collections.Generic.List[object]]::new()
$nonzero=[Collections.Generic.List[object]]::new()
$discovery=[Collections.Generic.List[object]]::new()
$sources=[Collections.Generic.List[object]]::new()
$docs=[Collections.Generic.List[object]]::new()
$guideReads=[Collections.Generic.List[object]]::new()
$harness=[Collections.Generic.List[object]]::new()
$sdks=[Collections.Generic.List[object]]::new()
$frozen=[Collections.Generic.List[object]]::new()
$prior=Json (Join-Path $root 'artifacts/llm-minigame-eval/round3/analysis.json')
$priorNonzero=Json (Join-Path $root 'artifacts/llm-minigame-eval/round3/nonzero-commands.json')
# Manually reviewed by executed operation; reading old errors is exploration, not another runtime failure.
$categories=@{
 'r5a/m1-collect'=@{11='E';22='P';31='D';36='E'}
 'r5a/m2-bowling'=@{5='E';9='E';22='E';20='R';23='E';26='R';29='E';32='R';40='D';52='W'}
 'r5a/m3-platformer'=@{16='E';17='D';25='B';26='E';32='E';33='R';35='E'}
 'r5a/m4-wave-defense'=@{18='R';29='W';31='E';38='D'}
 'r5a/m5-bbq'=@{12='E';8='E';22='B';33='E';46='D';49='D';51='D';52='D'}
 'r5b/m1-collect'=@{4='E';17='E';31='D';34='D';39='D';42='D';49='D';51='D'}
 'r5b/m2-bowling'=@{8='E';9='E';16='B';27='R';34='R';48='P';54='E';56='E';57='W'}
 'r5b/m3-platformer'=@{5='E';24='P'}
 'r5b/m4-wave-defense'=@{14='E'}
 'r5b/m5-bbq'=@{27='P';49='D';54='D';56='E'}
}
foreach($round in @('r4a','r4b','r5a','r5b')){
 foreach($task in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')){
  $workspace=Join-Path $root "artifacts/llm-minigame-workspaces/$round/$task"
  $info=Json (Join-Path $workspace 'run.json');$run=$info.trustedRun
  $result=Json (Join-Path $run 'result.json');$state=Json (Join-Path $run 'state.json')
  $manifest=Json (Join-Path $run 'manifest.json')
  $declared=@(foreach($file in $manifest.files){
   $path=Join-Path $run "frozen/$($file.path)"
   $null=Read-Evidence $path
   if($fingerprints[$path].sha256 -cne $file.sha256){throw "Frozen manifest mismatch: $path"}
   @{path=$file.path;sha256=$file.sha256}
  })
  $harness.Add(@{round=$round;taskId=$task;version=$manifest.version;files=$declared})
  $guide=(Read-Evidence (Join-Path $info.sdk 'docs/getting-started.md')).Replace("`r",'')
  $tools=@((Read-Evidence (Join-Path $workspace 'agent-tools.jsonl')) -split '\r?\n'|Where-Object {$_}|ForEach-Object {$_|ConvertFrom-Json -AsHashtable -DateKind String})
  $toolEvidence=@(foreach($t in $tools){
   $log=Read-Evidence (Join-Path $t.output 'build.log')
   $checkerPath=Join-Path $t.output 'checker.json'
   @{action=$t.action;at=$t.at;output=$t.output;gpuRequested=$t.gpuRequested;buildFailed=($log -match '(?m)Build FAILED|ビルドに失敗|error (CS|MSB|NU)\d+');checker=$(if(Test-Path $checkerPath){Json $checkerPath}else{$null})}
   $cl=Join-Path $t.output 'checker.log';if(Test-Path $cl){$null=Read-Evidence $cl}
  })
  foreach($a in $state.attempts){foreach($f in @('build.log','checker.log','checker.json')){$p=Join-Path $a.directory $f;if(Test-Path $p){$null=Read-Evidence $p}}}
  $transcript=Read-Evidence (Join-Path $run 'transcript.jsonl')
  $invalid=0;$line=0;$usage=@();$cs=@();$indexAliases=@{}
  foreach($raw in ($transcript -split '\n')){
   $line++;if(-not $raw.Trim()){continue}
   try{$event=ConvertFrom-Json -InputObject $raw -AsHashtable}catch{$invalid++;continue}
   if($event.type -eq 'turn.completed'){$usage+=,$event.usage}
   if($event.type -ne 'item.completed' -or $event.item.type -ne 'command_execution'){continue}
   $i=$event.item;$c=$i.command;$o=[string]$i.aggregated_output
   $diag=@([regex]::Matches($o,'(?m)^.*(?:error CS\d+|[A-Z][A-Z_]{5,}|requiredHeight|canvas|tick=|substep=|actual=|limit=|Process exited|Build exit|SelfCheck exit).*$')|ForEach-Object {$_.Value.Substring(0,[Math]::Min(650,$_.Value.Length))}|Select-Object -First 12)
   $row=@{round=$round;taskId=$task;line=$line;id=$i.id;command=$c.Substring(0,[Math]::Min(1100,$c.Length));exit=$i.exit_code;outputCharacters=$o.Length;outputTruncated=($o -match 'Warning: truncated output|tokens truncated|Output truncated');diagnostics=$diag}
   $cs+=,$row;$commands.Add($row)
   if($null -ne $i.exit_code -and $i.exit_code -ne 0){
    $category=if($round -like 'r4*'){@($priorNonzero|Where-Object {$_.round -eq $round -and $_.taskId -eq $task -and $_.id -eq $i.id})[0].category}else{$categories["$round/$task"][[int]($i.id -replace 'item_','')]}
    if(-not $category){throw "Unclassified $round $task $($i.id)"}
    $nonzero.Add(@{round=$round;taskId=$task;line=$line;id=$i.id;exit=$i.exit_code;category=$category;command=$row.command;diagnostics=$diag;outputExcerpt=$o.Substring(0,[Math]::Min(800,$o.Length))})
   }
   # Track index aliases assigned in commands, then explicit uses/slices of them.
   foreach($m in [regex]::Matches($c,'\$(\w+)\s*=[^;\r\n]{0,180}?api-index\.(?:md|json)')){$indexAliases[$m.Groups[1].Value]=$true}
   $index=($c -match 'api-index\.(md|json)')
   foreach($alias in $indexAliases.Keys){if($c -match ('\$'+[regex]::Escape($alias)+'\b')){$index=$true}}
   $find=($c -match 'find-api\.ps1' -and $c -match '\s-(?:Type|Member|Regex)\b')
   $guideRead=($c -match 'getting-started')
   $observed=0;$normalized=$o.Replace("`r",'');$start=$normalized.IndexOf('# Getting started')
   if($start -ge 0){while($observed -lt $guide.Length -and $start+$observed -lt $normalized.Length -and $guide[$observed] -eq $normalized[$start+$observed]){$observed++}}
   if($start -ge 0){
    foreach($segment in ($c -split '[;\r\n]')){
     if($segment -match 'Get-Content.*getting-started\.md' -and $segment -notmatch 'Select-String|Select-Object'){
      $take=if($segment -match '-TotalCount\s+(\d+)'){[int]$Matches[1]}else{($guide -split '\n').Count}
      $part=(($guide -split '\n'|Select-Object -First $take) -join "`n")
      $guideReads.Add(@{round=$round;taskId=$task;line=$line;id=$i.id;requestedLines=$take;sourceCharacters=$part.Length;sourceUtf8Bytes=[Text.Encoding]::UTF8.GetByteCount($part);mixedOutputCharacters=$o.Length;headerObserved=$true;shortReferenceObserved=($o -match '## Short API reference');outputTruncated=$row.outputTruncated})
     }
    }
   }
   if($index -or $find -or $guideRead -or $c -match 'sdk-path|physics-preview|small-text|state-checkpoint|offscreen'){
    $discovery.Add(@{round=$round;taskId=$task;line=$line;id=$i.id;command=$row.command;exit=$i.exit_code;indexRead=$index;findApiInvocation=$find;guideRead=$guideRead;guidePrefixCharacters=$observed;outputCharacters=$o.Length;apiFindEmpty=($o -match 'API_FIND_EMPTY');bounded=($o -match 'API_FIND_TRUNCATED');outputTruncated=$row.outputTruncated;shortReferenceVisible=($o -match '## Short API reference');excerpt=$o.Substring(0,[Math]::Min(650,$o.Length))})
   }
  }
  $entry=@{round=$round;taskId=$task;workspace=$workspace;run=$run;sdk=$info.sdk;status=$result.status;agentSeconds=$result.agent.elapsedSeconds;totalSeconds=$result.elapsedSeconds;agentStartedAt=$result.agent.startedAt;reasoningEffort=$result.agent.reasoningEffort;timeLimitMinutes=$result.agent.timeLimitMinutes;model=$result.agent.model;manifestSha256=$result.manifestSha256;sdkManifestSha256=$result.sdkManifestSha256;tokens=$result.tokens;usage=$usage;firstWrapperBuildAfterSeconds=([DateTimeOffset]::Parse($tools[0].at)-[DateTimeOffset]::Parse($result.agent.startedAt)).TotalSeconds;buildOnlyCalls=@($tools|Where-Object action -eq Build).Count;selfcheckCpu=@($tools|Where-Object {$_.action -eq 'SelfCheck' -and -not $_.gpuRequested}).Count;selfcheckGpu=@($tools|Where-Object {$_.action -eq 'SelfCheck' -and $_.gpuRequested}).Count;wrapperCompileFailures=@($toolEvidence|Where-Object buildFailed).Count;formalBuilds=$result.buildAttempts;formalBuildFailures=$result.buildFailures;formalExitCodes=$result.agent.formalExitCodes;toolEvidence=$toolEvidence;checks=$result.checks;changedFiles=$result.changedFiles;linesAdded=$result.linesAdded;linesRemoved=$result.linesRemoved;commandCount=$cs.Count;invalidJsonLines=$invalid;transcriptSha256=$fingerprints[(Join-Path $run 'transcript.jsonl')].sha256;attempts=$state.attempts}
  if($round -like 'r4*'){
   $old=@($prior|Where-Object {$_.round -eq $round -and $_.taskId -eq $task})[0]
   foreach($field in @('tokens','agentSeconds','totalSeconds','firstWrapperBuildAfterSeconds','buildOnlyCalls','selfcheckCpu','selfcheckGpu','wrapperCompileFailures','formalBuilds','formalBuildFailures','changedFiles','linesAdded','linesRemoved','commandCount','transcriptSha256')){if($entry[$field] -ne $old[$field]){throw "Prior metric mismatch $round $task $field : $($entry[$field]) / $($old[$field])"}}
  }
  $analysis.Add($entry)
  foreach($f in @('task.md','check/replay.json','check/expectations.json')){
   $p=Join-Path $run "frozen/eval/minigames/$task/$f";if(Test-Path $p){$null=Read-Evidence $p;$frozen.Add(@{round=$round;taskId=$task;file=$f;sha256=$fingerprints[$p].sha256})}
  }
  $checker=Join-Path $run 'frozen/eval/minigames/shared/Program.cs';$null=Read-Evidence $checker
  foreach($p in Get-ChildItem (Join-Path $workspace 'Game') -File -Filter '*.cs'){
   $n=0;foreach($s in ((Read-Evidence $p.FullName) -split '\n')){$n++;if($s -match 'PhysicsPreview|FitWithCanvasAdvice|Measure\(|\.Fit\(|QueryExtentLimits|ValidatePrimitiveDimensions|ValidateBodyDimensions|ValidateBindingCount|RemainingBindingCapacity|CapturePpm|CreateWorld|World.Step|Throw|Step\('){$sources.Add(@{round=$round;taskId=$task;file=$p.Name;line=$n;text=$s.Trim()})}}
  }
 }
 $sdk=$analysis[-1].sdk
 $path=Join-Path $sdk 'docs/getting-started.md';$guide=Read-Evidence $path
 $docs.Add(@{round=$round;path=$path;bytes=$fingerprints[$path].bytes;characters=$guide.Length;lines=($guide -split '\n').Count;sha256=$fingerprints[$path].sha256})
 $sdkManifest=Json (Join-Path $sdk 'binary-sdk.json')
 foreach($file in @('find-api.ps1','run-game.ps1','docs/api-index.json','docs/api-index.md','examples/physics-preview/Program.cs','examples/small-text/Program.cs')){
  $path=Join-Path $sdk $file;if(Test-Path $path){$null=Read-Evidence $path}
 }
 $sdks.Add(@{round=$round;path=$sdk;sourceRevision=$sdkManifest.sourceRevision;sourceFingerprint=$sdkManifest.sourceFingerprint;fileCount=$sdkManifest.files.Count;selectedFiles=@($sdkManifest.files|Where-Object {$_.path -match '^docs/|^find-api|^run-game|^lib/scene/coreclr/Engine\.(Physics|Rendering|Rendering.Vulkan)\.dll$'})})
}
Write-Json 'analysis.json' @($analysis.ToArray());Write-Json 'transcript-index.json' @($commands.ToArray())
Write-Json 'nonzero-commands.json' @($nonzero.ToArray());Write-Json 'discovery.json' @($discovery.ToArray())
Write-Json 'source-index.json' @($sources.ToArray());Write-Json 'docs.json' @($docs.ToArray());Write-Json 'frozen-inputs.json' @($frozen.ToArray())
Write-Json 'guide-reads.json' @($guideReads.ToArray());Write-Json 'harness-inputs.json' @($harness.ToArray())
Write-Json 'sdk-inputs.json' @($sdks.ToArray())
Write-Json 'input-fingerprints.json' @($fingerprints.Values)
Write-Output "Extracted $($analysis.Count) records; $($commands.Count) readable completed commands; $($fingerprints.Count) input files."
