#Requires -Version 7.0
# Development session of a JS game (templates js-three, js-ecs, js-ecs-fast); dev-game.ps1 forwards here.
#   start    build the CoreCLR product once, open its window, reload the page when src/ changes
#   iterate  [-Capture file.png]  the picture of the page as it is now (after any pending reload) and the page state
#   status   the session's state (generation, last reload error, save-to-frame time)
#   update   C# changed: stop, rebuild, start
#   stop     close the window
# start and update -Part enemies: that part of a js-three-parts game alone; -Query "?level=3": location.search. update without them keeps what the session has.
# Each copy of a game (clone, git worktree) has its own product, session and saves, so several agents can each have a window open.
# A failed reload (syntax error, exception while loading) keeps drawing the previous page; iterate and status show it.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('start','iterate','status','update','stop')][string]$Command,
      [Parameter(Mandatory)][string]$Game,[string]$Capture,[string]$Dotnet,[string]$Part,[string]$Query)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot
$manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
$control=Join-Path $Game '.cache/js-dev'
# build-game refuses products inside the game folder: the dev product sits beside the game's other products.
# Named after the folder, not the game: copies of a game side by side (MyGame-a, MyGame-b) have the same game name.
$Game=[IO.Path]::TrimEndingDirectorySeparator($Game)
$product=Join-Path ([IO.Path]::GetDirectoryName($Game)) ('.build/'+[IO.Path]::GetFileName($Game)+'/js-dev')
$sessionFile=Join-Path $Game '.cache/js-dev-session.json'
if($Part -or $Query){
    if($Command -cnotin 'start','update'){throw 'JS_DEV_QUERY: -Part and -Query go with start and update.'}
    if($Part -and $Query){throw 'JS_DEV_QUERY: give -Part or -Query, not both (-Query "?part=enemies&level=3").'}
    if($Part){
        $table=Join-Path $Game 'src/parts.json'
        $names=if(Test-Path -LiteralPath $table){@((Get-Content -LiteralPath $table -Raw | ConvertFrom-Json).parts.PSObject.Properties.Name)}else{@()}
        if($names -cnotcontains $Part){throw "JS_DEV_PART: there is no part '$Part' in src/parts.json. There are: $($names -join ', ')"}
        $Query='?part='+$Part
    }
    if($Query -cnotmatch '\A[?#]?[^\s"]+\z'){throw "JS_DEV_QUERY: write spaces and quotation marks in -Query as %20 and %22 (got $Query)."}
    if($Query -cnotmatch '\A[?#]'){$Query='?'+$Query}
}
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}

function Get-Session {
    if(-not (Test-Path -LiteralPath $sessionFile)){return $null}
    $s=Get-Content -LiteralPath $sessionFile -Raw | ConvertFrom-Json
    $p=Get-Process -Id $s.processId -ErrorAction SilentlyContinue
    if(-not $p -or $p.StartTime.ToUniversalTime().Ticks -ne [long]$s.startedTicks){Remove-Item -LiteralPath $sessionFile -Force;return $null}
    return $s
}
function Get-Status {
    $path=Join-Path $control 'status.json'
    if(-not (Test-Path -LiteralPath $path)){return $null}
    for($i=0;$i -lt 20;$i++){try{return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json}catch{Start-Sleep -Milliseconds 25}}
    throw 'JS_DEV_STATUS_UNREADABLE'
}
function Write-Status($st){
    if(-not $st){Write-Output 'JS_DEV_STATUS no status yet';return}
    $state=if($st.ok){'ok'}else{'RELOAD FAILED (the previous page keeps running)'}
    Write-Output ("JS_DEV_STATUS generation={0} page={1} reloads={2} failedReloads={3} lastLoadMs={4:F0} saveToFrameMs={5:F0} frame={6}" -f $st.generation,$state,$st.reloads,$st.failedReloads,$st.loadMs,$st.saveToFrameMs,$st.frame)
    if(-not $st.ok -and $st.error){Write-Output $st.error}
    foreach($n in @($st.notices)){if($n){Write-Output $n}}
}
function Stop-Session {
    $s=Get-Session
    if(-not $s){Write-Output 'JS_DEV_STOPPED (no session)';return}
    $null=[IO.Directory]::CreateDirectory($control)
    [IO.File]::WriteAllText((Join-Path $control 'stop.request'),'1')
    $p=Get-Process -Id $s.processId -ErrorAction SilentlyContinue
    if($p -and -not $p.WaitForExit(15000)){$p.Kill();Write-Output 'JS_DEV_STOP_KILLED: the window did not close within 15 s'}
    Remove-Item -LiteralPath $sessionFile -Force -ErrorAction SilentlyContinue
    Write-Output 'JS_DEV_STOPPED'
}
function Start-Session {
    if(Get-Session){throw 'JS_DEV_RUNNING: a session already runs for this game; use iterate, status, update or stop.'}
    $clock=[Diagnostics.Stopwatch]::StartNew()
    if(Test-Path -LiteralPath $product){Remove-Item -LiteralPath $product -Recurse -Force}
    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $Game -Runtime CoreCLR -OutputDirectory $product -Dotnet $Dotnet
    if($LASTEXITCODE -ne 0){throw 'JS_DEV_BUILD_FAILED: see the build output above.'}
    $logOut=Join-Path $Game '.cache/js-dev-output.log';$logErr=Join-Path $Game '.cache/js-dev-errors.log'
    # The window outlives this script. Start-Process with redirection lets the new process inherit every inheritable
    # handle, the caller's output pipes too, so a caller that reads this script's output would wait until the window
    # closes. Make this process's standard handles non-inheritable first.
    if(-not ('JsDevHost.Handles' -as [type])){Add-Type -Namespace JsDevHost -Name Handles -MemberDefinition '[DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int n); [DllImport("kernel32.dll")] public static extern bool SetHandleInformation(System.IntPtr h, int mask, int flags);'}
    foreach($n in -10,-11,-12){$h=[JsDevHost.Handles]::GetStdHandle($n);if($h -ne [IntPtr]::Zero -and $h -ne [IntPtr]::new(-1)){$null=[JsDevHost.Handles]::SetHandleInformation($h,1,0)}}
    $devArgs = (@((Join-Path $product ($manifest.gameName+'.dll')),'--dev',$Game,'--compute-tools',(Join-Path $sdk 'tools/compute'),'--packages-tools',(Join-Path $sdk 'tools/packages'),'--typescript-tools',(Join-Path $sdk 'tools/typescript'),'--storage',(Join-Path $Game '.cache/js-dev-storage'))+@(if($Query){'--query',$Query}))
    # Start-Process joins ArgumentList with spaces. Quote each Windows argument,
    # doubling backslashes before a quote or the closing delimiter.
    $quoted = foreach($arg in $devArgs){'"' + ($arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'}
    $p=Start-Process -FilePath $Dotnet -ArgumentList $quoted -PassThru `
        -RedirectStandardOutput $logOut -RedirectStandardError $logErr -WindowStyle Hidden
    $s=[ordered]@{processId=$p.Id;startedTicks=$p.StartTime.ToUniversalTime().Ticks;product=$product;query=$Query;output=$logOut;errors=$logErr}
    [IO.File]::WriteAllText($sessionFile,($s|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while($true){
        $st=Get-Status
        if($st -and $st.processId -eq $p.Id){break}
        if($p.HasExited){Get-Content -LiteralPath $logErr -ErrorAction SilentlyContinue | Select-Object -First 30 | Write-Output;Remove-Item -LiteralPath $sessionFile -Force;throw "JS_DEV_START_FAILED: the game exited ($($p.ExitCode)) before its page loaded; errors above."}
        if($watch.Elapsed.TotalSeconds -gt 120){throw 'JS_DEV_START_TIMEOUT: no page after 120 s; see '+$logErr}
        Start-Sleep -Milliseconds 100
    }
    Write-Output ('JS_DEV_STARTED pid={0} in {1:F1} s{2}. Save src/*.js, *.compute.ts or *.html to reload the page; C# changes: dev-game.ps1 update.' -f $p.Id,$clock.Elapsed.TotalSeconds,$(if($Query){' with '+$Query}))
    Write-Output ('Output: '+$logOut+'  Errors: '+$logErr)
}
function Invoke-Capture {
    $s=Get-Session
    if(-not $s){throw 'JS_DEV_NOT_RUNNING: start the session first (dev-game.ps1 start).'}
    # The game answers after any saved change has been reloaded (or has failed to reload).
    $png=if($Capture){[IO.Path]::GetFullPath($Capture)}else{Join-Path $Game ('.cache/js-dev-captures/'+[DateTime]::Now.ToString('HHmmss-fff')+'.png')}
    $id=[Guid]::NewGuid().ToString('N').Substring(0,12)
    [IO.File]::WriteAllText((Join-Path $control "capture-$id.request"),$png)
    $done=Join-Path $control "capture-$id.done"
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while(-not (Test-Path -LiteralPath $done)){
        if($watch.Elapsed.TotalSeconds -gt 30){throw 'JS_DEV_CAPTURE_TIMEOUT: the session did not answer within 30 s'}
        Start-Sleep -Milliseconds 30
    }
    $r=Get-Content -LiteralPath $done -Raw | ConvertFrom-Json; Remove-Item -LiteralPath $done
    if(-not $r.ok){throw 'JS_DEV_CAPTURE_FAILED: '+$r.error}
    Write-Output ('JS_DEV_CAPTURE '+$png)
    Write-Status (Get-Status)
}
switch($Command){
    'start'{Start-Session;if($Capture){Invoke-Capture}}
    'iterate'{Invoke-Capture}
    'status'{if(Get-Session){Write-Status (Get-Status)}else{Write-Output 'JS_DEV_NOT_RUNNING'}}
    'update'{if(-not $Query){$Query=[string](Get-Session)?.query};Stop-Session;Start-Session;if($Capture){Invoke-Capture}}
    'stop'{Stop-Session}
}
