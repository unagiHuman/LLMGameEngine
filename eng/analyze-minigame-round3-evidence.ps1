#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts/llm-minigame-eval/round3'
$analysis=@(Get-Content (Join-Path $out 'analysis.json') -Raw|ConvertFrom-Json)
function WriteJson($name,$value){[IO.File]::WriteAllText((Join-Path $out $name),(ConvertTo-Json -InputObject $value -Depth 16).Replace("`r`n","`n")+"`n")}
function Hash($path){(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()}
$fingerprints=[ordered]@{}
$discovery=@();$sources=@();$frozen=@();$nonzero=@()
# Mutually exclusive manual review of completed nonzero commands. Keys are transcript lines.
# E=exploration/path/search; B=build; R=game/selfcheck; W=window/smoke;
# P=preview conversion; D=auxiliary diagnostics/custom checks.
$classes=@{
 'r2/m1-collect'=@{E=@(14,16,20,48);B=@(33);R=@(45,75);W=@(64,78,91,99)}
 'r2/m2-bowling'=@{E=@(15,46);R=@(48,83,93,101,110,118,126);W=@(138);D=@(136)}
 'r2/m3-platformer'=@{E=@(12,14,27);D=@(57)}
 'r2/m4-wave-defense'=@{E=@(14);B=@(29);R=@(55);D=@(57,71)}
 'r2/m5-bbq'=@{E=@(14);R=@(52,53,64);D=@(58)}
 'r3/m1-collect'=@{E=@(65);B=@(31);R=@(69,86);W=@(116);P=@(49)}
 'r3/m2-bowling'=@{E=@(14,37);R=@(38,50,53,57,103,109,118);W=@(80,133);P=@(79)}
 'r3/m3-platformer'=@{B=@(50);R=@(61,85);W=@(60,88,118,119);D=@(54,87)}
 'r3/m4-wave-defense'=@{R=@(44)}
 'r3/m5-bbq'=@{E=@(12);R=@(34);W=@(71);P=@(49,51);D=@(81)}
 'r4a/m1-collect'=@{E=@(24,37);P=@(47)}
 'r4a/m2-bowling'=@{E=@(14,22);B=@(43);R=@(59,65);W=@(92);P=@(84);D=@(97)}
 'r4a/m3-platformer'=@{R=@(37)}
 'r4a/m4-wave-defense'=@{E=@(40,51);P=@(60)}
 'r4a/m5-bbq'=@{E=@(24);B=@(33)}
 'r4b/m1-collect'=@{E=@(20,57);W=@(62);P=@(42)}
 'r4b/m2-bowling'=@{E=@(16,18,35);B=@(53);R=@(68,86,94,111,112,113,114,117,118,124,133,137,145,155);P=@(172);D=@(104,116)}
 'r4b/m3-platformer'=@{E=@(18,45);P=@(56)}
 'r4b/m4-wave-defense'=@{E=@(20,23,37);D=@(45,66)}
 'r4b/m5-bbq'=@{E=@(16);B=@(40);R=@(52)}
}
foreach($s in $analysis){
 $workspace=Join-Path $root "artifacts/llm-minigame-workspaces/$($s.round)/$($s.taskId)"
 $paths=@((Join-Path $workspace 'run.json'),(Join-Path $workspace 'agent-tools.jsonl'),(Join-Path $s.run 'result.json'),(Join-Path $s.run 'transcript.jsonl'),(Join-Path $s.run 'manifest.json'))
 $paths+=$s.checks.build.log;$paths+=$s.checks.replay.output
 $manifest=Get-Content (Join-Path $s.run 'manifest.json') -Raw|ConvertFrom-Json
 foreach($entry in $manifest.files|Where-Object path -like 'eval/minigames/*'){
  $p=Join-Path $s.run "frozen/$($entry.path)"
  if((Hash $p) -cne $entry.sha256){throw "Frozen manifest bytes mismatch: $p"}
  $paths+=$p
 }
 foreach($tool in $s.toolEvidence){$paths+=Join-Path $tool.output 'build.log';foreach($name in @('checker.json','checker.log','checker.log.stderr')){$p=Join-Path $tool.output $name;if(Test-Path -LiteralPath $p){$paths+=$p}}}
 foreach($p in $paths){$fingerprints[$p]=Hash $p}
 $n=0
 foreach($line in Get-Content (Join-Path $s.run 'transcript.jsonl')){
  $n++;try{$event=$line|ConvertFrom-Json -ErrorAction Stop}catch{continue}
  if($event.type -ne 'item.completed' -or $event.item.type -ne 'command_execution'){continue}
  $item=$event.item;$cmd=$item.command;$output=$item.aggregated_output
  if($item.exit_code -ne 0 -and $null -ne $item.exit_code){
   $key="$($s.round)/$($s.taskId)";$matches=@($classes[$key].Keys|Where-Object {$n -in $classes[$key][$_]})
   if($matches.Count -ne 1){throw "Missing/duplicate nonzero classification: $key L$n"}
   $nonzero+=@{round=$s.round;taskId=$s.taskId;line=$n;id=$item.id;exit=$item.exit_code;category=$matches[0]}
  }
  # Read-only lookup commands only: exclude source-writing and embedded code payloads.
  if($cmd -match 'Set-Content|WriteAllText|@''|@"'){continue}
  if($cmd -match 'find-api\.ps1|api-index\.(md|json)|examples/(state-checkpoint|offscreen-capture)'){
   $discovery+=@{round=$s.round;taskId=$s.taskId;line=$n;id=$item.id;exit=$item.exit_code;command=$cmd;outputCharacters=$output.Length;
    findApiInvocation=($cmd -match '(?:&|\-File)\s+[^;\r\n]*find-api\.ps1[^;\r\n]*-Type');
    indexRead=($cmd -match 'api-index\.(md|json)');
    apiFindEmpty=($output -match 'API_FIND_EMPTY');outputTruncated=($output -match 'truncated');
    stateExampleRead=($cmd -match 'Get-Content[^;\r\n]*examples/state-checkpoint');
    offscreenExampleRead=($cmd -match 'Get-Content[^;\r\n]*examples/offscreen-capture')}
  }
 }
 if($s.round -like 'r4*'){
  foreach($file in Get-ChildItem (Join-Path $workspace 'Game') -File -Filter '*.cs'){
   $fingerprints[$file.FullName]=Hash $file.FullName;$n=0
   foreach($line in Get-Content $file.FullName){$n++;if($line -match 'CapturePpm|QueryExtentLimits|ValidatePrimitiveDimensions|ValidateBodyDimensions|ValidateBindingCount|RemainingBindingCapacity|MaximumBindings|\.Validate\(|WindowsTextRasterizer\.(Measure|Fit)|GameWindow|CreateDefault|gpuPresentation|InputActionMap'){
    $sources+=@{round=$s.round;taskId=$s.taskId;file=$file.Name;line=$n;text=$line.Trim()}
   }}
  }
 }
}
foreach($id in ($analysis.taskId|Select-Object -Unique)){
 $sets=@($analysis|Where-Object taskId -eq $id)
 foreach($relative in @("eval/minigames/$id/task.md","eval/minigames/$id/check/replay.json")){
  $hashes=[ordered]@{};foreach($s in $sets){$p=Join-Path $s.run "frozen/$relative";$hashes[$s.round]=Hash $p;$fingerprints[$p]=$hashes[$s.round]}
  $frozen+=@{taskId=$id;path=$relative;hashes=$hashes;equal=(@($hashes.Values|Select-Object -Unique).Count -eq 1)}
 }
 # Per-task expectations are unchanged. Shared Program.cs has the documented v4/v5 capture-reporting change.
 $lists=@(foreach($s in $sets){$m=Get-Content (Join-Path $s.run 'manifest.json') -Raw|ConvertFrom-Json;(@($m.files|Where-Object path -like "eval/minigames/$id/*"|Sort-Object path)|ConvertTo-Json -Compress)})
 if(@($lists|Select-Object -Unique).Count -ne 1){throw "Task/checker manifest differs: $id"}
}
WriteJson 'input-fingerprints.json' @($fingerprints.GetEnumerator()|ForEach-Object {@{path=$_.Key;sha256=$_.Value}})
WriteJson 'frozen-inputs.json' $frozen
WriteJson 'discovery.json' $discovery
WriteJson 'source-index.json' $sources
WriteJson 'nonzero-commands.json' $nonzero
$stats=@(Get-Content (Join-Path $out 'r4-statistics.json') -Raw|ConvertFrom-Json)
# Derived counts supplement the primary metrics written by the main analyzer.
$derived=@('selfcheckBuilds','formalBuilds','formalBuildFailures','nonzeroCommands','categoryE','categoryB','categoryR','categoryW','categoryP','categoryD')
$stats=@($stats|Where-Object metric -notin $derived)
foreach($field in $derived){foreach($id in ($analysis.taskId|Select-Object -Unique)){
 $values=@(foreach($s in $analysis|Where-Object {$_.round -like 'r4*' -and $_.taskId -eq $id}){
  if($field -eq 'selfcheckBuilds'){$s.selfcheckCpu+$s.selfcheckGpu}
  elseif($field -eq 'nonzeroCommands'){@($s.nonzeroCommands).Count}
  elseif($field -like 'category*'){@($nonzero|Where-Object {$_.round -eq $s.round -and $_.taskId -eq $id -and $_.category -eq $field.Substring(8)}).Count}
  else{$s.$field}
 })
 $m=$values|Measure-Object -Average -Minimum -Maximum
 $stats+=@{taskId=$id;metric=$field;values=$values;mean=$m.Average;minimum=$m.Minimum;maximum=$m.Maximum;range=($m.Maximum-$m.Minimum)}
}}
WriteJson 'r4-statistics.json' $stats
Write-Output "Offline evidence: $($fingerprints.Count) input fingerprints, $($frozen.Count) four-way frozen input comparisons, $($nonzero.Count) classified commands."
