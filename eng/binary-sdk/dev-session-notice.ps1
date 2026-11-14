#Requires -Version 7.0
# Informational registry outside the game source tree; stale records are harmless.
function Register-GameDevelopmentSession([string]$Game,[string]$StatePath){
    try {
        $gamePath=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))
        $directory=Join-Path ([IO.Path]::GetDirectoryName($gamePath)) '.dev-sessions'
        $null=[IO.Directory]::CreateDirectory($directory)
        $marker=Join-Path $directory ([guid]::NewGuid().ToString('N')+'.json')
        $stream=[IO.File]::Open($marker,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
        try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes((@{game=$gamePath;state=$StatePath}|ConvertTo-Json -Compress));$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
    } catch {Write-Warning ('GAME_DEV_NOTICE_REGISTRY: '+$_.Exception.Message)}
}
function Write-GameDevelopmentSessionNotice([string]$Game){
    try {
        $gamePath=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))
        $directory=Join-Path ([IO.Path]::GetDirectoryName($gamePath)) '.dev-sessions'
        if(-not [IO.Directory]::Exists($directory)){return}
        foreach($file in [IO.Directory]::EnumerateFiles($directory,'*.json')){
            try {
                $record=[IO.File]::ReadAllText($file)|ConvertFrom-Json
                if($record.game -ine $gamePath){continue}
                $state=[IO.File]::ReadAllText([string]$record.state)|ConvertFrom-Json
                if($state.state -cnotin @('starting','ready')){continue}
                $process=Get-Process -Id ([int]$state.pid) -ErrorAction Stop
                if($process.StartTime.ToUniversalTime().Ticks -ne [long]$state.startTicks){continue}
                Write-Host 'GAME_DEV_SESSION_RUNNING: save changes and use dev-game.ps1 update to apply and capture them.'
                return
            } catch {continue}
        }
    } catch {Write-Warning ('GAME_DEV_NOTICE_REGISTRY: '+$_.Exception.Message)}
}
