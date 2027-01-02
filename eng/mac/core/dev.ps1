function Test-Window($Session) {
    if (!$Session -or [IO.File]::Exists("$($Session.run)/exit")) { return $false }
    $proc = Get-Process -Id $Session.processId -ErrorAction SilentlyContinue
    return $proc -and $proc.StartTime.ToUniversalTime().Ticks -eq [long]$Session.ticks
}
function Wait-Window($Path,$Seconds,$Session) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        if ([IO.File]::Exists($Path)) { return }
        if ($Session -and !(Test-Window $Session)) { throw "JS_DEV_EXIT: see $($Session.run)/errors.log" }
        Start-Sleep -Milliseconds 75
    }
    throw "JS_DEV_TIMEOUT: $Path"
}
function Stop-Window($Session) {
    if (!(Test-Window $Session)) { return }
    [IO.File]::WriteAllText("$control/stop.request",'stop')
    $receipt = "$($Session.run)/exit"
    Wait-Window $receipt 25
    if ([int][IO.File]::ReadAllText($receipt) -ne 0) { throw "JS_DEV_EXIT: see $($Session.run)/errors.log" }
}
function Start-Window($Run) {
    $info = [Diagnostics.ProcessStartInfo]::new('/bin/sh')
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $game
    foreach ($arg in "$sdk/window.sh",$Run,$dotnet,"$Run/$($manifest.gameName).dll",'--dev',$game,'--typescript-tools',"$sdk/tools/typescript",'--storage',"$game/.cache/js-dev-storage") {
        $info.ArgumentList.Add($arg)
    }
    $wrapper = [Diagnostics.Process]::Start($info)
    try {
        Wait-Window "$Run/pid" 10
        $proc = Get-Process -Id ([int][IO.File]::ReadAllText("$Run/pid"))
        $session = @{processId=$proc.Id;ticks=$proc.StartTime.ToUniversalTime().Ticks;run=$Run;game=$game;id=$id}
        Save-Json "$game/.cache/js-dev-session.json" $session
        [void][IO.Directory]::CreateDirectory("$store/sessions")
        Save-Json "$store/sessions/$($proc.Id).json" $session
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do {
            Wait-Window "$control/status.json" 90 $session
            $status = Read-Record "$control/status.json"
            if ($status.processId -eq $session.processId -and $status.ok) { return $session }
            Start-Sleep -Milliseconds 100
        } while ($clock.Elapsed.TotalSeconds -lt 90 -and (Test-Window $session))
        throw "JS_DEV_START: see $Run/errors.log"
    } finally { $wrapper.Dispose() }
}
function Invoke-Window($Action,$Capture) {
    $control = "$game/.cache/js-dev"
    $path = "$game/.cache/js-dev-session.json"
    $session = if ([IO.File]::Exists($path)) { Read-Record $path }
    $running = Test-Window $session
    if ($Action -eq 'stop') { Stop-Window $session; return 'JS_DEV_STOPPED' }
    if ($Action -in 'start','update') {
        if ($running -and $Action -eq 'start') { throw 'JS_DEV_RUNNING: engine dev status' }
        $run = "$game/.cache/runs/$([guid]::NewGuid().ToString('N'))"
        Build-CoreGame $game $sdk $manifest $dotnet $run
        if ($running) {
            $state = Read-Record "$control/status.json"
            # A changed selection deliberately blocks hot reload. The locked
            # build above is the way to pick it up in a new process.
            if ((!$state.ok -and $state.error -notmatch 'SDK_MODULE_LOCK:') -or $state.processId -ne $session.processId) { throw 'JS_GAME_RELOAD_FAILED: fix the page and save again before updating.' }
            Stop-Window $session
        }
        $session = Start-Window $run
    } elseif (!$running) { throw 'JS_DEV_NOT_RUNNING: engine dev' }
    if ($Action -eq 'iterate' -or $Capture) {
        $token = [guid]::NewGuid().ToString('N')
        $png = if ($Capture) { [IO.Path]::GetFullPath($Capture,$game) } else { "$game/.cache/$token.png" }
        if (!$png.EndsWith('.png') -or [IO.File]::Exists($png)) { throw "SDK_CAPTURE: choose a new .png path ($png)" }
        $request = "$control/capture-$token"
        [IO.File]::WriteAllText("$request.tmp",$png)
        [IO.File]::Move("$request.tmp","$request.request")
        Wait-Window "$request.done" 40 $session
        $answer = Read-Record "$request.done"
        if (!$answer.ok -or ![IO.File]::Exists($png)) { throw "JS_DEV_CAPTURE: $($answer.error)" }
        $answer | ConvertTo-Json -Compress
    } else {
        $page = Read-Record "$control/status.json"
        if ($page.processId -ne $session.processId) { throw 'JS_DEV_STALE' }
        $page | ConvertTo-Json -Compress
    }
}
