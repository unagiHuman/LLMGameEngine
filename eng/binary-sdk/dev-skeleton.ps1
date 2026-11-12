#Requires -Version 7
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$SessionDirectory,[Parameter(Mandatory)][string]$Dotnet,[Nullable[long]]$FixedTick)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot);$game=[IO.Path]::GetFullPath($Project);$session=[IO.Path]::GetFullPath($SessionDirectory)
if($null -ne $FixedTick -and ($FixedTick -lt 0 -or $FixedTick -gt [int]::MaxValue)){throw 'GAME_DEV_FIXED_TICK'}
if(Test-Path -LiteralPath $session){throw 'GAME_DEV_SESSION_EXISTS'}
foreach($boundary in @($sdk,$game)){if($session -ieq $boundary -or $session.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($session+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_SESSION_OVERLAP'}}
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if($manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_PROFILE'}
$program=Join-Path $game 'Program.cs'
if(-not [IO.File]::Exists($program) -or -not [IO.File]::ReadAllText($program).Contains('"--dev-host"')){throw 'GAME_DEV_HOST_UNSUPPORTED: regenerate or explicitly integrate the skeleton development host.'}
. (Join-Path $sdk 'game-product.ps1')
$env:ENGINE_SKELETON_DEV_SESSION_NONCE=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
$null=New-Item -ItemType Directory -Path $session
$script:sequence=0;$script:active=$null;$normalEnd=$false
function New-DevPath([string]$prefix){$script:sequence++;Join-Path $session ('{0}-{1:D5}' -f $prefix,$script:sequence)}
function Get-Inputs {
    Assert-SkeletonFixedShaders $game
    Assert-SkeletonFixedHost $game $sdk
    Assert-SkeletonFixedBuildInputs $game
    $files=@{};foreach($file in Get-ChildItem -LiteralPath $game -File -Recurse -Force){
        $rel=[IO.Path]::GetRelativePath($game,$file.FullName).Replace('\','/')
        if($rel -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
        $files[$rel]=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    };return $files
}
function Changed($before,$after){@((@($before.Keys)+@($after.Keys))|Select-Object -Unique|Where-Object {$before[$_] -cne $after[$_]})}
function Build-Candidate {
    $product=New-DevPath 'product'
    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -OutputDirectory $product -Dotnet $Dotnet -Development | Out-Host
    if($LASTEXITCODE -ne 0){throw "GAME_DEV_COMPILE_FAILED: build exit $LASTEXITCODE; accepted process remains active."}
    return $product
}
function Start-Candidate([string]$product,[string]$state){
    $control=New-DevPath 'control';$output=New-DevPath 'run';$null=New-Item -ItemType Directory -Path $control
    $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$Dotnet;$start.UseShellExecute=$false;$start.WorkingDirectory=$product
    $tick=if($null -eq $FixedTick){'-1'}else{$FixedTick.ToString()}
    foreach($a in @((Join-Path $product ($manifest.gameName+'.dll')),'--dev-host',(Join-Path $sdk 'shaders'),$output,$control,$(if($state){$state}else{'-'}),$tick)){$null=$start.ArgumentList.Add($a)}
    $process=[Diagnostics.Process]::Start($start)
    return @{process=$process;control=$control;output=$output;product=$product}
}
function Wait-Ready($hostInfo){
    $clock=[Diagnostics.Stopwatch]::StartNew();$ready=Join-Path $hostInfo.control 'ready.txt';$failure=Join-Path $hostInfo.control 'failure.txt'
    while(-not [IO.File]::Exists($ready)){
        if([IO.File]::Exists($failure)){throw (Get-Content -LiteralPath $failure -Raw)}
        if($hostInfo.process.HasExited){throw "GAME_DEV_CANDIDATE_FAILED: process exited $($hostInfo.process.ExitCode) before Present."}
        if($clock.Elapsed.TotalSeconds -gt 90){throw 'GAME_DEV_CANDIDATE_TIMEOUT: first Present was not observed.'};Start-Sleep -Milliseconds 50
    }
}
function Send-Host($hostInfo,[string]$command){
    if($hostInfo.process.HasExited){throw 'GAME_DEV_HOST_EXITED'}
    $request=Join-Path $hostInfo.control 'request.txt';$response=Join-Path $hostInfo.control 'response.txt'
    if(Test-Path -LiteralPath $request){throw 'GAME_DEV_COMMAND_PENDING'}
    if(Test-Path -LiteralPath $response){Remove-Item -LiteralPath $response}
    [IO.File]::WriteAllText($request+'.tmp',$command);[IO.File]::Move($request+'.tmp',$request)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not [IO.File]::Exists($response)){
        if($hostInfo.process.HasExited){throw 'GAME_DEV_HOST_EXITED'}
        if($clock.Elapsed.TotalSeconds -gt 90){throw "GAME_DEV_COMMAND_TIMEOUT: $command"};Start-Sleep -Milliseconds 50
    }
    $answer=[IO.File]::ReadAllText($response);if($answer -cne 'OK'){throw "GAME_DEV_HOST_REJECTED: $answer"}
}
function Stop-Host($hostInfo){
    if(-not $hostInfo -or $hostInfo.process.HasExited){return}
    try{Send-Host $hostInfo 'stop'}catch{Write-Warning $_.Exception.Message}
    if(-not $hostInfo.process.WaitForExit(30000)){$hostInfo.process.Kill();$hostInfo.process.WaitForExit()}
}
try{
    $initial=Get-Inputs;$lock='packages.binary-coreclr.lock.json';$lockMissing=-not $initial.ContainsKey($lock)
    $product=Build-Candidate;$after=Get-Inputs
    if($lockMissing -and $after.ContainsKey($lock)){$after.Remove($lock)}
    if(@(Changed $initial $after).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    $accepted=Get-Inputs;$checkInitial=$accepted.Clone();if($lockMissing -and $checkInitial.ContainsKey($lock)){$checkInitial.Remove($lock)}
    if(@(Changed $initial $checkInitial).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    $script:active=Start-Candidate $product $null;Wait-Ready $script:active
    if(@(Changed $accepted (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    Send-Host $script:active 'resume'
    Write-Host 'GAME_DEV_READY: send JSON lines {"command":"update","capture":"absolute.ppm"}, {"command":"reset","capture":"absolute.ppm"}, or {"command":"stop"}.'
    while($null -ne ($line=[Console]::ReadLine())){
        $candidate=$null;$paused=$false
        try{
            $command=$line|ConvertFrom-Json
            if($command.command -ceq 'stop'){break}
            if($command.command -cnotin @('update','reset') -or -not $command.capture){throw 'GAME_DEV_COMMAND: expected update, reset or stop.'}
            $capture=[IO.Path]::GetFullPath([string]$command.capture);if(Test-Path -LiteralPath $capture){throw 'GAME_DEV_CAPTURE_EXISTS'}
            $next=Get-Inputs;$changed=@(Changed $accepted $next)
            if($changed.Count -eq 0 -and $command.command -ceq 'update'){
                [IO.File]::WriteAllText((Join-Path $script:active.control 'capture-path.txt'),$capture);Send-Host $script:active 'capture'
                Write-Host ('GAME_DEV_RESULT '+(@{mode='unchanged';pid=$script:active.process.Id;capture=$capture}|ConvertTo-Json -Compress));continue
            }
            if($changed.Count){Write-Host ('GAME_DEV_REBUILD_REQUIRED: changed inputs '+(($changed|Select-Object -First 8) -join ', ')+'; building a candidate.')}
            $product=Build-Candidate;$checked=Get-Inputs;if(@(Changed $next $checked).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
            $paused=$true;Send-Host $script:active 'snapshot'
            $state=if($command.command -ceq 'reset'){$null}else{Join-Path $script:active.control 'state.bin'}
            $candidate=Start-Candidate $product $state;Wait-Ready $candidate
            [IO.File]::WriteAllText((Join-Path $candidate.control 'capture-path.txt'),$capture);Send-Host $candidate 'capture'
            if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
            if($candidate.process.HasExited){throw 'GAME_DEV_CANDIDATE_FAILED: candidate exited after capture; accepted process remains active.'}
            Send-Host $candidate 'resume'
            if($candidate.process.HasExited){throw 'GAME_DEV_CANDIDATE_FAILED: candidate exited while resuming; accepted process remains active.'}
            if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
            $old=$script:active;Stop-Host $old
            if(-not $old.process.HasExited){throw 'GAME_DEV_RETIRE_FAILED: old process did not exit.'}
            $script:active=$candidate;$candidate=$null;$paused=$false;$accepted=$checked
            if($old.process.ExitCode -ne 0){Write-Warning "GAME_DEV_RETIRE_FAILED: old process exited $($old.process.ExitCode); inspect resource cleanup."}
            Write-Host ('GAME_DEV_RESULT '+(@{mode='restart';pid=$script:active.process.Id;retiredPid=$old.process.Id;retiredExitCode=$old.process.ExitCode;capture=$capture}|ConvertTo-Json -Compress))
        }catch{
            if($candidate){Stop-Host $candidate}
            if($paused -and $script:active -and -not $script:active.process.HasExited){try{Send-Host $script:active 'resume'}catch{Write-Warning $_.Exception.Message}}
            $message=$_.Exception.Message
            if($message -match 'GAME_DEV_STATE_INCOMPATIBLE'){$message+='; send {"command":"reset","capture":"absolute.ppm"} to start explicitly from initial state.'}
            Write-Host ('GAME_DEV_REJECTED: '+$message)
        }
    }
    $normalEnd=$true
}finally{
    if($script:active){
        Stop-Host $script:active
        if($normalEnd -and $script:active.process.HasExited -and $script:active.process.ExitCode -ne 0){throw "GAME_DEV_RETIRE_FAILED: final process exited $($script:active.process.ExitCode)."}
    }
}
