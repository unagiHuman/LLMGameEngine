#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[switch]$Gpu,[switch]$Smoke,[string]$Script,
      [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[string]$SelfCheckScript,[string]$Dotnet,
      [switch]$AsLaunched,[string[]]$ProductArguments,[string]$Launcher,
      [ValidateRange(1,4096)][int]$Frames=120,[string]$Keys='')
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($SelfCheckScript){$SelfCheckScript=Resolve-SdkPath $SelfCheckScript}
if($Script){$Script=Resolve-SdkPath $Script}
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$sdk=$PSScriptRoot
$projectPath=Resolve-SdkPath $Project
$game=if([IO.Directory]::Exists($projectPath)){$projectPath}else{Split-Path $projectPath}
. (Join-Path $sdk 'dev-session-notice.ps1');Write-GameDevelopmentSessionNotice $game
$manifest=Get-Content (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if(-not $manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $game $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'GAME_CHECK_BINDING'}
if($Smoke -and $Script){throw 'GAME_SCRIPT_MODE: choose -Smoke or -Script'}
if($AsLaunched -and ($Script -or -not $Smoke)){throw 'GAME_SCRIPT_MODE: -AsLaunched requires -Smoke and cannot be combined with -Script.'}
if($PSBoundParameters.ContainsKey('ProductArguments') -and -not $AsLaunched){throw 'GAME_SCRIPT_MODE: -ProductArguments requires -AsLaunched.'}
if($PSBoundParameters.ContainsKey('Launcher') -and -not $AsLaunched){throw 'GAME_RUN_LAUNCHER: -Launcher requires -AsLaunched.'}
if($PSBoundParameters.ContainsKey('Launcher') -and [string]::IsNullOrWhiteSpace($Launcher)){throw 'GAME_RUN_LAUNCHER: launcher path is empty.'}
$hasProductArguments=$PSBoundParameters.ContainsKey('ProductArguments');$hasFrames=$PSBoundParameters.ContainsKey('Frames')
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
$root=Join-Path (Split-Path $game) ('.checks/'+$manifest.gameName+'/'+[guid]::NewGuid().ToString('N').Substring(0,12))
if(Test-Path -LiteralPath $root){throw 'GAME_CHECK_OUTPUT_EXISTS'}
$null=[IO.Directory]::CreateDirectory($root)
$product=Join-Path $root 'product';$stages=[Collections.Generic.List[object]]::new();$failed=$false
function Stage([string]$Name,[scriptblock]$Body){
    $log=Join-Path $root ($Name+'.log');$watch=[Diagnostics.Stopwatch]::StartNew();$global:LASTEXITCODE=0
    try{& $Body *> $log;$code=$LASTEXITCODE}catch{$_|Out-String|Add-Content -LiteralPath $log;$code=1}
    $stage=[ordered]@{name=$Name;passed=($code -eq 0);exitCode=$code;seconds=[math]::Round($watch.Elapsed.TotalSeconds,3);log=$log}
    $stages.Add($stage)
    Write-Output ('{0} {1} ({2:F2}s)' -f $Name,$(if($stage.passed){'PASS'}else{'FAIL'}),$stage.seconds)
    if($code -ne 0){
        $script:failed=$true
        $lines=Get-Content -LiteralPath $log
        $diagnostic=if($Name -ceq 'Run'){$lines|Where-Object {$_ -match '\bGAME_RUN_CHILD_FAILED\b'}|Select-Object -First 1}
        # SDK_BINARY_FULL_VERIFICATION / SDK_BINARY_RECEIPT_MATCH are the SDK check's success lines at the top of every build log, not causes.
        if(-not $diagnostic){$diagnostic=$lines|Where-Object {$_ -match '(\berror\b|\b[A-Z][A-Z0-9]+_[A-Z0-9_]+\b|EXPECT_)' -and $_ -notmatch '^\s*SDK_BINARY_(FULL_VERIFICATION|RECEIPT_MATCH)\s*$'}|Select-Object -First 1}
        if($code -eq 124 -and -not $diagnostic){$diagnostic='GAME_CHECK_TIMEOUT: exit=124'}
        if(-not $diagnostic){$diagnostic=$lines|Where-Object {$_}|Select-Object -First 1}
        Write-Output ('Diagnostic: '+([string]$diagnostic).Trim())
        Write-Output ('Next: pwsh -NoProfile -File "'+(Join-Path $sdk 'check-game.ps1')+'" -Project "'+$game+'" -Runtime '+$Runtime+$(if($SelfCheckScript){' -SelfCheckScript "'+$SelfCheckScript+'"'}else{''})+$(if($Gpu){' -Gpu'}else{''})+$(if($Smoke){' -Smoke'}else{''})+$(if($Script){' -Script "'+$Script+'"'}else{''}))
    }
}
Stage 'Build' { & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime $Runtime -OutputDirectory $product -Dotnet $Dotnet }
if(-not $failed){
    if(-not $SelfCheckScript -and (Test-Path (Join-Path $game 'self-test.ps1'))){$SelfCheckScript=Join-Path $game 'self-test.ps1'}
    if($SelfCheckScript){Stage 'SelfCheck' { & pwsh -NoProfile -File $SelfCheckScript -ProductDirectory $product -Gpu:$Gpu }}
    elseif($manifest.templateId -ceq 'game-skeleton-v1'){
        Stage 'SelfCheck' { if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) --self-test}else{& (Join-Path $product ($manifest.gameName+'.exe')) --self-test} }
    }
    elseif($manifest.templateId -like 'js-*'){
        if(Get-ChildItem -LiteralPath (Join-Path $game 'src') -File -Recurse -Include '*.ts','*.mts' | Where-Object Name -NotMatch '\.(d|compute)\.ts$' | Select-Object -First 1){
            $types=@('--typescript',$game,'--typescript-check','--typescript-tools',(Join-Path $sdk 'tools/typescript'))
            Stage 'Types' { if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) @types}else{& (Join-Path $product ($manifest.gameName+'.exe')) @types} }
        }
        # A JS page only runs on the GPU: the self-test loads the page and draws 120 frames in a hidden window.
        Stage 'SelfCheck' { if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) --self-test}else{& (Join-Path $product ($manifest.gameName+'.exe')) --self-test} }
    }
}
# The product's first presented frame (HUD, default client size) through the renderer's checks before distribution.
# Without -Gpu only the CPU checks run; the GPU renderer part is reported as skipped, never as passed.
if(-not $failed -and $manifest.templateId -ceq 'game-skeleton-v1'){
    Stage 'FirstFrame' { $env:MINIGAME_SHADERS=Join-Path $sdk 'shaders'; $frameArgs=@('--first-frame');if($Gpu){$frameArgs+='--gpu'}; if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) @frameArgs}else{& (Join-Path $product ($manifest.gameName+'.exe')) @frameArgs} }
    if($Gpu -and -not $failed -and (Select-String -LiteralPath (Join-Path $root 'FirstFrame.log') -SimpleMatch 'UI overlay checked on the CPU only' -Quiet)){
        $stages.Add([ordered]@{name='FirstFrameGpuUi';passed=$null;skipped=$true;reason='Offscreen author pipelines allow at most 512 pixels per axis; the GPU part drew the scene at 512x288 without the UI overlay. The UI was checked on the CPU at 1280x720.'})
        Write-Output 'FirstFrameGpuUi SKIPPED (author pipeline: UI overlay checked on the CPU only)'
    }
    if(-not $Gpu){
        $stages.Add([ordered]@{name='FirstFrameGpu';passed=$null;skipped=$true;reason='GPU renderer checks of the first frame (material texture budget, device budget, GPU resources) did not run; add -Gpu.'})
        Write-Output 'FirstFrameGpu SKIPPED (GPU renderer checks did not run; add -Gpu)'
    }
}
if(-not $failed -and $Gpu -and -not $SelfCheckScript){
    if($manifest.templateId -ceq 'game-skeleton-v1'){
        Stage 'Gpu' { $env:MINIGAME_SHADERS=Join-Path $sdk 'shaders'; if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) --capture (Join-Path $root 'capture.ppm')}else{& (Join-Path $product ($manifest.gameName+'.exe')) --capture (Join-Path $root 'capture.ppm')} }
    }elseif($manifest.templateId -like 'js-*'){
        Stage 'Gpu' { if($Runtime -eq 'CoreCLR'){& $Dotnet (Join-Path $product ($manifest.gameName+'.dll')) --capture (Join-Path $root 'capture.png')}else{& (Join-Path $product ($manifest.gameName+'.exe')) --capture (Join-Path $root 'capture.png')} }
    }else{Stage 'Gpu' { throw 'GAME_CHECK_GPU_UNSUPPORTED: provide self-test.ps1 -ProductDirectory -Gpu for this template.' }}
}
if(-not $failed -and ($Smoke -or $Script)){
    Stage 'Run' {
        if(-not $AsLaunched -and -not $hasFrames -and -not $Keys){
            $opts=@{Project=$game;ProductDirectory=$product;Runtime=$Runtime;Dotnet=$Dotnet};if($Smoke){$opts.Smoke=$true};if($Script){$opts.Script=$Script}
            & pwsh -NoProfile -File (Join-Path $sdk 'run-game.ps1') @opts
            return
        }
        # -File cannot bind a string array across a PowerShell process boundary.
        function Literal([string]$s){ "'"+$s.Replace("'","''")+"'" }
        $command='& '+(Literal (Join-Path $sdk 'run-game.ps1'))+' -Project '+(Literal $game)+' -ProductDirectory '+(Literal $product)+' -Runtime '+(Literal $Runtime)+' -Dotnet '+(Literal $Dotnet)
        if($Smoke){$command+=' -Smoke'};if($Script){$command+=' -Script '+(Literal $Script)}
        if($AsLaunched){$command+=' -AsLaunched'};if($Launcher){$command+=' -Launcher '+(Literal $Launcher)}
        if($hasProductArguments){$command+=' -ProductArguments @('+(@($ProductArguments|ForEach-Object {Literal $_}) -join ',')+')'}
        if($hasFrames){$command+=' -Frames '+$Frames};if($Keys){$command+=' -Keys '+(Literal $Keys)}
        & pwsh -NoProfile -Command $command
    }
}
[IO.File]::WriteAllText((Join-Path $root 'summary.json'),(@{status=$(if($failed){'failed'}else{'passed'});receiptKind='development-check';distributionValidated=$false;stages=$stages.ToArray();product=$product}|ConvertTo-Json -Depth 10),[Text.UTF8Encoding]::new($false))
Write-Output ('Logs: '+$root)
if($failed){exit 1}
Write-Output 'ALL PASS'
exit 0
