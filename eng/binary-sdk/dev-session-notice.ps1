#Requires -Version 7.0
# The registry is a locator, never authority to terminate a process. Only a
# matching Windows supervisor listens on this instance-specific stop event.
function Get-DevSessionKey([string]$Game,[string]$Sdk) {
    $identity=($PSScriptRoot+"`n"+$Sdk+"`n"+$Game).ToUpperInvariant()
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($identity)))
}
function Get-DevStopEventName($Key,$Owner) {
    "Local\EngineDev-$Key-$($Owner.pid)-$($Owner.startTicks)"
}
function Stop-PreviousDevSession([string]$Marker,[string]$Key,[string]$Game) {
    if(![IO.File]::Exists($Marker)){return}
    $previous=[IO.File]::ReadAllText($Marker) | ConvertFrom-Json
    if($previous.game -ine $Game -or $previous.key -cne $Key){return}
    $process=$signal=$null
    try {
        try{$process=[Diagnostics.Process]::GetProcessById([int]$previous.pid)}
        catch [ArgumentException]{return}
        if($process.HasExited -or $process.StartTime.ToUniversalTime().Ticks -ne [long]$previous.startTicks){return}
        if(![Threading.EventWaitHandle]::TryOpenExisting((Get-DevStopEventName $Key $previous),[ref]$signal)){
            if($process.WaitForExit(1000)){return}
            throw 'GAME_DEV_SESSION_OWNER_UNAVAILABLE'
        }
        [void]$signal.Set()
        if(!$process.WaitForExit(15000)){throw 'GAME_DEV_SESSION_RETIRE_TIMEOUT'}
        [Console]::Error.WriteLine("GAME_DEV_SESSION_REPLACED: stopped previous supervisor pid=$($previous.pid) for $Game")
    } finally {
        if($signal){$signal.Dispose()}
        if($process){$process.Dispose()}
    }
}
function Write-GameDevelopmentSessionNotice([string]$Game){
    try {
        $gamePath=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))
        $directories=@((Join-Path $gamePath '.cache/dev-sessions'),(Join-Path ([IO.Path]::GetDirectoryName($gamePath)) '.dev-sessions'))
        foreach($directory in $directories){
        if(-not [IO.Directory]::Exists($directory)){continue}
        foreach($file in [IO.Directory]::EnumerateFiles($directory,'*.json')){
            try {
                $record=[IO.File]::ReadAllText($file)|ConvertFrom-Json
                if($record.game -ine $gamePath){continue}
                $state=[IO.File]::ReadAllText([string]$record.state)|ConvertFrom-Json
                if($state.state -cnotin @('starting','ready')){continue}
                $process=Get-Process -Id ([int]$state.pid) -ErrorAction Stop
                if($process.StartTime.ToUniversalTime().Ticks -ne [long]$state.startTicks){continue}
                Write-Host 'GAME_DEV_SESSION_RUNNING: save changes and use dev-game.ps1 update to apply and capture them.'
                Write-Host 'GAME_DEV_MEASUREMENT: use dev-game.ps1 pause before product stats or capture, then resume the session.'
                return
            } catch {continue}
        }
        }
    } catch {Write-Warning ('GAME_DEV_NOTICE_REGISTRY: '+$_.Exception.Message)}
}
