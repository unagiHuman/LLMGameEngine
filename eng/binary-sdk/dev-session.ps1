#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('start','update','status','stop','serve')][string]$Action,
      [Parameter(Mandatory)][string]$SessionDirectory,[string]$Project='.',[string]$Capture,
      [string]$AuthoringDirectory,[string]$Dotnet,[Nullable[long]]$FixedTick,
      [string]$SdkRoot,[string]$DevToolsDirectory,[string]$DevTemplateDirectory)
$ErrorActionPreference='Stop'
$session=[IO.Path]::GetFullPath($SessionDirectory)
$control=$session+'.commands'
function Write-Atomic([string]$path,[string]$value) {
    $tmp=$path+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    [IO.File]::WriteAllText($tmp,$value,[Text.UTF8Encoding]::new($false))
    [IO.File]::Move($tmp,$path,$true)
}
function Read-State {
    $path=Join-Path $control 'state.json'
    if(-not [IO.File]::Exists($path)){throw 'GAME_DEV_SESSION_NOT_FOUND'}
    Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
}
function Is-Alive($state) {
    try {$p=Get-Process -Id ([int]$state.pid) -ErrorAction Stop; return $p.StartTime.ToUniversalTime().Ticks -eq [long]$state.startTicks} catch {return $false}
}
if($Action -ceq 'start') {
    if([IO.Directory]::Exists($control) -or [IO.File]::Exists($control) -or [IO.Directory]::Exists($session) -or [IO.File]::Exists($session)){throw 'GAME_DEV_SESSION_EXISTS'}
    $null=[IO.Directory]::CreateDirectory($control)
    $args=@('-NoProfile','-File',$PSCommandPath,'-Action','serve','-SessionDirectory',$session,'-Project',[IO.Path]::GetFullPath($Project))
    foreach($name in @('AuthoringDirectory','Dotnet','SdkRoot','DevToolsDirectory','DevTemplateDirectory')){if($PSBoundParameters.ContainsKey($name) -and (Get-Variable -Name $name -ValueOnly)){$args+=@('-'+$name,(Get-Variable -Name $name -ValueOnly))}}
    if($null -ne $FixedTick){$args+=@('-FixedTick',$FixedTick.ToString())}
    $process=Start-Process -FilePath (Get-Command pwsh -CommandType Application).Source -ArgumentList @($args | ForEach-Object { '"'+($_ -replace '"','\"')+'"' }) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $control 'server.log') -RedirectStandardError (Join-Path $control 'server-error.log')
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not [IO.File]::Exists((Join-Path $control 'state.json'))) {if($process.HasExited){throw 'GAME_DEV_START_FAILED: inspect server-error.log'};if($clock.Elapsed.TotalSeconds -gt 15){throw 'GAME_DEV_START_TIMEOUT'};Start-Sleep -Milliseconds 50}
    . (Join-Path $PSScriptRoot 'dev-session-notice.ps1')
    Register-GameDevelopmentSession ([IO.Path]::GetFullPath($Project)) (Join-Path $control 'state.json')
    Get-Content -LiteralPath (Join-Path $control 'state.json') -Raw
    exit 0
}
if($Action -ceq 'serve') {
    $self=Get-Process -Id $PID
    $state=[ordered]@{pid=$PID;startTicks=$self.StartTime.ToUniversalTime().Ticks;state='starting';project=[IO.Path]::GetFullPath($Project);session=$session}
    $statePath=Join-Path $control 'state.json';Write-Atomic $statePath ($state|ConvertTo-Json -Compress)
    $child=$null;$pending=$null
    try {
        $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=(Get-Command pwsh -CommandType Application).Source;$start.UseShellExecute=$false;$start.CreateNoWindow=$true
        $start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
        foreach($arg in @('-NoProfile','-File',(Join-Path $PSScriptRoot 'dev-game.ps1'),'-Project',$state.project,'-SessionDirectory',$session)){$null=$start.ArgumentList.Add($arg)}
        foreach($name in @('AuthoringDirectory','Dotnet','SdkRoot','DevToolsDirectory','DevTemplateDirectory')){if($PSBoundParameters.ContainsKey($name) -and (Get-Variable -Name $name -ValueOnly)){$null=$start.ArgumentList.Add('-'+$name);$null=$start.ArgumentList.Add((Get-Variable -Name $name -ValueOnly))}}
        if($null -ne $FixedTick){$null=$start.ArgumentList.Add('-FixedTick');$null=$start.ArgumentList.Add($FixedTick.ToString())}
        $child=[Diagnostics.Process]::Start($start);$stdout=$child.StandardOutput.ReadLineAsync();$stderr=$child.StandardError.ReadLineAsync()
        $requestPath=Join-Path $control 'request.json';$log=Join-Path $control 'session.log'
        while(-not $child.HasExited -or $stdout.IsCompleted -or $stderr.IsCompleted){
            if($stdout.IsCompleted){$line=$stdout.GetAwaiter().GetResult();if($null -ne $line){[IO.File]::AppendAllText($log,$line+[Environment]::NewLine);if($line.StartsWith('GAME_DEV_READY:')){$state.state='ready';Write-Atomic $statePath ($state|ConvertTo-Json -Compress)};if($pending -and ($line.StartsWith('GAME_DEV_RESULT ') -or $line.StartsWith('GAME_DEV_REJECTED:'))){$result=if($line.StartsWith('GAME_DEV_RESULT ')){$line.Substring(16)}else{@{mode='rejected';applied=$false;reason=$line}|ConvertTo-Json -Compress};Write-Atomic (Join-Path $control ('response-'+$pending+'.json')) $result;$pending=$null};$stdout=$child.StandardOutput.ReadLineAsync()}else{$stdout=[Threading.Tasks.Task]::Delay([int]::MaxValue)}}
            if($stderr.IsCompleted){$line=$stderr.GetAwaiter().GetResult();if($null -ne $line){[IO.File]::AppendAllText($log,'ERROR: '+$line+[Environment]::NewLine);$stderr=$child.StandardError.ReadLineAsync()}else{$stderr=[Threading.Tasks.Task]::Delay([int]::MaxValue)}}
            if(-not $pending -and $state.state -ceq 'ready' -and [IO.File]::Exists($requestPath)){
                $request=Get-Content -LiteralPath $requestPath -Raw | ConvertFrom-Json
                [IO.File]::Delete($requestPath);$pending=[string]$request.id
                $child.StandardInput.WriteLine(($request.command|ConvertTo-Json -Depth 20 -Compress));$child.StandardInput.Flush()
                if($request.command.command -ceq 'stop'){$state.state='stopping';Write-Atomic $statePath ($state|ConvertTo-Json -Compress)}
            }
            Start-Sleep -Milliseconds 25
        }
        if($pending -and $state.state -ceq 'stopping' -and $child.ExitCode -eq 0){Write-Atomic (Join-Path $control ('response-'+$pending+'.json')) (@{mode='stopped'}|ConvertTo-Json -Compress);$pending=$null}
        $state.state=if($child.ExitCode -eq 0){'stopped'}else{'failed'};$state.exitCode=$child.ExitCode
    } catch {$state.state='failed';$state.error=$_.Exception.Message;Write-Warning $_.Exception.Message}
    finally {if($child -and -not $child.HasExited){$child.Kill($true);$child.WaitForExit()};Write-Atomic $statePath ($state|ConvertTo-Json -Compress)}
    exit
}
$state=Read-State
if($Action -ceq 'status') {if((Is-Alive $state) -and $state.state -in @('starting','ready','stopping')){$state|ConvertTo-Json -Compress}else{$state.state='stopped';$state|ConvertTo-Json -Compress};exit}
if(-not (Is-Alive $state)){throw 'GAME_DEV_SESSION_STOPPED'}
if($Action -ceq 'update' -and -not $Capture){throw 'GAME_DEV_CAPTURE_REQUIRED'}
$clientLock=[IO.File]::Open((Join-Path $control 'client.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
try {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($state.state -ceq 'starting'){if(-not (Is-Alive $state)){throw 'GAME_DEV_START_FAILED: inspect session.log'};if($clock.Elapsed.TotalSeconds -gt 300){throw 'GAME_DEV_START_TIMEOUT'};Start-Sleep -Milliseconds 100;$state=Read-State}
    if($state.state -cne 'ready'){throw ('GAME_DEV_SESSION_NOT_READY: '+$state.state)}
    $id=[guid]::NewGuid().ToString('N');$command=@{command=$Action}
    if($Action -ceq 'update'){$command.capture=[IO.Path]::GetFullPath($Capture)}
    Write-Atomic (Join-Path $control 'request.json') (@{id=$id;command=$command}|ConvertTo-Json -Compress)
    $response=Join-Path $control ('response-'+$id+'.json');$clock.Restart()
    while(-not [IO.File]::Exists($response)){if(-not (Is-Alive $state)){throw 'GAME_DEV_SESSION_EXITED: inspect session.log'};if($clock.Elapsed.TotalSeconds -gt 300){throw 'GAME_DEV_COMMAND_TIMEOUT'};Start-Sleep -Milliseconds 50}
    Get-Content -LiteralPath $response -Raw
} finally {$clientLock.Dispose()}
