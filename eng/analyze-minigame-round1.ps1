#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts/llm-minigame-eval/round1'
$null=[IO.Directory]::CreateDirectory($out)
$summary=@()
foreach($id in @('m1-collect','m2-bowling','m3-platformer','m4-wave-defense','m5-bbq')){
    $workspace=Join-Path $root ('artifacts/llm-minigame-workspaces/r2/'+$id)
    $run=Get-Content (Join-Path $workspace 'run.json') -Raw|ConvertFrom-Json
    $result=Get-Content (Join-Path $run.trustedRun 'result.json') -Raw|ConvertFrom-Json
    $events=@();$index=@();$lineNumber=0;$invalidLines=@()
    foreach($line in Get-Content (Join-Path $run.trustedRun 'transcript.jsonl')){
        $lineNumber++
        try{$event=ConvertFrom-Json $line -ErrorAction Stop}catch{$invalidLines+=$lineNumber;continue}
        $events+=,$event
        if($event.type -ne 'item.completed'){continue}
        $item=$event.item
        if($item.type -eq 'command_execution'){
            $diagnostics=@($item.aggregated_output -split "`n"|Where-Object {$_ -match 'error |Exception|[A-Z][A-Z_]{4,}|exit=|passed|failed|Warning\(s\)|Error\(s\)'}|Select-Object -First 10)
            $index+=@{line=$lineNumber;id=$item.id;exit=$item.exit_code;command=$item.command;diagnostics=$diagnostics}
        }elseif($item.type -eq 'agent_message'){$index+=@{line=$lineNumber;id=$item.id;text=$item.text}}
    }
    [IO.File]::WriteAllText((Join-Path $out ($id+'-transcript-index.json')),($index|ConvertTo-Json -Depth 12)+"`n")
    $calls=@(Get-Content (Join-Path $workspace 'agent-tools.jsonl')|ForEach-Object {ConvertFrom-Json $_})
    $toolEvidence=@(foreach($call in $calls){
        $log=Get-Content (Join-Path $call.output 'build.log') -Raw
        $checkerPath=Join-Path $call.output 'checker.json'
        @{action=$call.action;at=$call.at;output=$call.output;buildFailed=($log -match 'error CS\d+|error MSB\d+|error NU\d+|ビルドに失敗|Build FAILED');checker=if(Test-Path $checkerPath){Get-Content $checkerPath -Raw|ConvertFrom-Json}else{$null}}
    })
    $changes=@(foreach($file in Get-ChildItem (Join-Path $workspace 'Game') -File|Where-Object Name -notmatch '^packages\.binary-.*\.lock\.json$'){
        $hash=(Get-FileHash $file.FullName).Hash.ToLowerInvariant()
        $baseline=Join-Path $run.trustedRun ('baseline/'+$file.Name)
        if(-not(Test-Path $baseline) -or (Get-FileHash $baseline).Hash.ToLowerInvariant() -cne $hash){@{path=$file.Name;sha256=$hash;kind=if(Test-Path $baseline){'modified'}else{'added'}}}
    })
    $summary+=@{taskId=$id;run=$run.trustedRun;status=$result.status;agentSeconds=$result.agent.elapsedSeconds;totalSeconds=$result.elapsedSeconds;agentStartedAt=$result.agent.startedAt
        tokens=$result.tokens;usage=@($events|Where-Object type -eq 'turn.completed'|ForEach-Object usage)
        formalBuilds=$result.buildAttempts;formalBuildFailures=$result.buildFailures;checks=$result.checks
        buildOnlyCalls=@($calls|Where-Object action -eq 'Build').Count;selfcheckCalls=@($calls|Where-Object action -eq 'SelfCheck').Count
        wrapperBuildFailures=@($toolEvidence|Where-Object buildFailed).Count;toolEvidence=$toolEvidence
        changedFiles=$result.changedFiles;linesAdded=$result.linesAdded;linesRemoved=$result.linesRemoved
        sourceChanges=$changes;invalidJsonLines=$invalidLines;firstBuildAfterSeconds=(([DateTimeOffset]$calls[0].at)-([DateTimeOffset]$result.agent.startedAt)).TotalSeconds
        transcriptLines=$lineNumber;commandCount=@($index|Where-Object {$_.ContainsKey('command')}).Count;transcriptSha256=(Get-FileHash (Join-Path $run.trustedRun 'transcript.jsonl')).Hash.ToLowerInvariant()}
}
[IO.File]::WriteAllText((Join-Path $out 'r2-analysis.json'),($summary|ConvertTo-Json -Depth 30)+"`n")
$summary|Select-Object taskId,agentSeconds,totalSeconds,buildOnlyCalls,selfcheckCalls,wrapperBuildFailures,tokens,commandCount|Format-Table
