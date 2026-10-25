#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts/llm-minigame-eval/round3'
$null = [IO.Directory]::CreateDirectory($out)
# Offline inputs only: never invoke an evaluation, build, game, or workspace wrapper.
$summaries = @()
$evidence = @()
foreach ($round in @('r2','r3','r4a','r4b')) {
    foreach ($id in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')) {
        $workspace = Join-Path $root "artifacts/llm-minigame-workspaces/$round/$id"
        $run = Get-Content (Join-Path $workspace 'run.json') -Raw | ConvertFrom-Json
        $result = Get-Content (Join-Path $run.trustedRun 'result.json') -Raw | ConvertFrom-Json
        $commands = @(); $usage = @(); $invalid = @(); $lineNumber = 0
        foreach ($line in Get-Content (Join-Path $run.trustedRun 'transcript.jsonl')) {
            $lineNumber++
            try { $event = ConvertFrom-Json $line -ErrorAction Stop } catch { $invalid += $lineNumber; continue }
            if ($event.type -eq 'turn.completed') { $usage += $event.usage }
            if ($event.type -ne 'item.completed' -or $event.item.type -ne 'command_execution') { continue }
            $item = $event.item
            $commands += @{line=$lineNumber; id=$item.id; exit=$item.exit_code}
            $diagnostics = @($item.aggregated_output -split "`n" | Where-Object { $_ -match 'error CS\d|Exception|[A-Z]+_[A-Z_]{3,}:|exit=|passed|failed|Error\(s\)|SMOKE|smoke|not found|No such|cannot find' } | Select-Object -First 8 | ForEach-Object { $_.Substring(0,[Math]::Min(650,$_.Length)) })
            $evidence += @{round=$round; taskId=$id; line=$lineNumber; id=$item.id; exit=$item.exit_code; command=$item.command.Substring(0,[Math]::Min(1100,$item.command.Length)); commandTruncated=($item.command.Length -gt 1100); diagnostics=$diagnostics}
        }
        $calls = @(Get-Content (Join-Path $workspace 'agent-tools.jsonl') | ForEach-Object { ConvertFrom-Json $_ })
        $tools = @(foreach ($call in $calls) {
            $logPath = Join-Path $call.output 'build.log'
            $log = Get-Content $logPath -Raw
            $checkerPath = Join-Path $call.output 'checker.json'
            @{action=$call.action; at=$call.at; output=$call.output; gpuRequested=($call.gpuRequested -eq $true); buildFailed=($log -match 'error CS\d+|error MSB\d+|error NU\d+|ビルドに失敗|Build FAILED'); buildLogSha256=(Get-FileHash $logPath).Hash.ToLowerInvariant(); checker=if(Test-Path $checkerPath){Get-Content $checkerPath -Raw | ConvertFrom-Json}else{$null}}
        })
        $summaries += [ordered]@{round=$round; taskId=$id; run=$run.trustedRun; sdk=$run.sdk; status=$result.status; agentSeconds=$result.agent.elapsedSeconds; totalSeconds=$result.elapsedSeconds; agentStartedAt=$result.agent.startedAt; reasoningEffort=$result.agent.reasoningEffort; timeLimitMinutes=$result.agent.timeLimitMinutes; model=$result.agent.model; manifestSha256=$result.manifestSha256; sdkManifestSha256=$result.sdkManifestSha256; tokens=$result.tokens; usage=$usage; firstWrapperBuildAfterSeconds=(([DateTimeOffset]$calls[0].at)-([DateTimeOffset]$result.agent.startedAt)).TotalSeconds; buildOnlyCalls=@($calls | Where-Object action -eq 'Build').Count; selfcheckCpu=@($tools | Where-Object {$_.action -eq 'SelfCheck' -and -not $_.gpuRequested}).Count; selfcheckGpu=@($tools | Where-Object {$_.action -eq 'SelfCheck' -and $_.gpuRequested}).Count; wrapperCompileFailures=@($tools | Where-Object buildFailed).Count; formalBuilds=$result.buildAttempts; formalBuildFailures=$result.buildFailures; formalExitCodes=$result.agent.formalExitCodes; toolEvidence=$tools; checks=$result.checks; changedFiles=$result.changedFiles; linesAdded=$result.linesAdded; linesRemoved=$result.linesRemoved; commandCount=$commands.Count; nonzeroCommands=@($commands | Where-Object {$null -ne $_.exit -and $_.exit -ne 0}); invalidJsonLines=$invalid; transcriptLines=$lineNumber; transcriptSha256=(Get-FileHash (Join-Path $run.trustedRun 'transcript.jsonl')).Hash.ToLowerInvariant()}
    }
}
[IO.File]::WriteAllText((Join-Path $out 'analysis.json'), (ConvertTo-Json -InputObject $summaries -Depth 35).Replace("`r`n","`n")+"`n")
[IO.File]::WriteAllText((Join-Path $out 'transcript-index.json'), (ConvertTo-Json -InputObject $evidence -Depth 15).Replace("`r`n","`n")+"`n")
$stats=@()
foreach($field in @('agentSeconds','firstWrapperBuildAfterSeconds','totalSeconds','buildOnlyCalls','selfcheckCpu','selfcheckGpu','wrapperCompileFailures','tokens','changedFiles','linesAdded','linesRemoved','commandCount','input_tokens','cached_input_tokens','output_tokens')){
    foreach($id in ($summaries.taskId|Select-Object -Unique)){
        $values=@($summaries|Where-Object {$_.round -like 'r4*' -and $_.taskId -eq $id}|ForEach-Object {
            if($field -like '*_tokens'){($_.usage|Measure-Object $field -Sum).Sum}else{$_.$field}
        })
        $m=$values|Measure-Object -Average -Minimum -Maximum
        $stats+=@{taskId=$id;metric=$field;values=$values;mean=$m.Average;minimum=$m.Minimum;maximum=$m.Maximum;range=($m.Maximum-$m.Minimum)}
    }
}
[IO.File]::WriteAllText((Join-Path $out 'r4-statistics.json'), (ConvertTo-Json -InputObject $stats -Depth 7).Replace("`r`n","`n")+"`n")
$summaries | ForEach-Object { [pscustomobject]$_ } | Select-Object round,taskId,agentSeconds,firstWrapperBuildAfterSeconds,buildOnlyCalls,selfcheckCpu,selfcheckGpu,wrapperCompileFailures,tokens,commandCount | Format-Table
