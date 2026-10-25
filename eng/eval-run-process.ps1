# Shared administrator-only process supervision. No shell-built arguments.
function Get-FormalEvaluationArguments([string]$Harness,[string]$Task,[string]$Workspace,[string]$Action,[bool]$Gpu){
    $formalArguments=@('-NoProfile','-File',$Harness,'-Task',$Task,'-Workspace',$Workspace,'-Action',$Action,'-HumanIntervention','No','-TokenReason','Agent usage telemetry unavailable.')
    if($Gpu){$formalArguments+='-Gpu'}
    return $formalArguments
}
function Write-ManagedJson($Path,$Value){
    [IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 50)+"`n",[Text.UTF8Encoding]::new($false))
}
function Invoke-ManagedProcess([string]$Exe,[string[]]$Arguments,[string]$Directory,[string]$Log,[int]$Timeout){
    $info=[Diagnostics.ProcessStartInfo]::new($Exe)
    $info.WorkingDirectory=$Directory;$info.UseShellExecute=$false;$info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
    foreach($a in $Arguments){$info.ArgumentList.Add($a)}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $p=[Diagnostics.Process]::Start($info)
    try{
        $stdout=$p.StandardOutput.ReadToEndAsync();$stderr=$p.StandardError.ReadToEndAsync()
        $expired=-not $p.WaitForExit($Timeout*1000)
        if($expired){$p.Kill($true);$p.WaitForExit()}
        [IO.File]::WriteAllText($Log,$stdout.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($Log+'.stderr',$stderr.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        return @{exitCode=if($expired){124}else{$p.ExitCode};timedOut=$expired;elapsedSeconds=$watch.Elapsed.TotalSeconds;log=$Log}
    }finally{$p.Dispose()}
}

# Keep the Runner's partial checker.json untouched. Enrich the returned timeout evidence only.
function Read-EvaluationEvidence([string]$Path,[bool]$TimedOut){
    $observed=Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
    if($TimedOut){
        $now=[DateTimeOffset]::UtcNow
        foreach($case in $observed.cases){
            $stage=$case.activeStage
            if($stage -and $stage -cne 'Completed' -and $case.stageStartedAt -and $case.stageSeconds.Contains($stage)){
                $case.stageSeconds[$stage]+=[Math]::Max(0,($now-[DateTimeOffset]$case.stageStartedAt).TotalSeconds)
                $case.timingIncomplete=$true
                $case.interruptionObservedAtUtc=$now.ToString('O')
            }
        }
    }
    return $observed
}
