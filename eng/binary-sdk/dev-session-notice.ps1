#Requires -Version 7.0
# Informational registry in the game's build cache; stale records are harmless.
function Register-GameDevelopmentSession([string]$Game,[string]$StatePath){
    try {
        $gamePath=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))
        $directory=Join-Path $gamePath '.cache/dev-sessions'
        $null=[IO.Directory]::CreateDirectory($directory)
        $marker=Join-Path $directory ([guid]::NewGuid().ToString('N')+'.json')
        $stream=[IO.File]::Open($marker,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
        try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes((@{game=$gamePath;state=$StatePath}|ConvertTo-Json -Compress));$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
    } catch {Write-Warning ('GAME_DEV_NOTICE_REGISTRY: '+$_.Exception.Message)}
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
