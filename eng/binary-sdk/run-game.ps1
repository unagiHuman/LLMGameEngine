#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
      [switch]$Smoke,[ValidateRange(1,4096)][int]$Frames=120,[string]$Keys='',
      [string]$ProductDirectory,[string]$OutputDirectory,[string]$Dotnet,[string]$Script,
      [switch]$AsLaunched,[string[]]$ProductArguments,[string]$Launcher)
$ErrorActionPreference='Stop'
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$runReceipt=$null;$runState=$null;$runFailureExit=1
function Write-GameRunReceipt {
    if($runReceipt -and $runState){[IO.File]::WriteAllText($runReceipt,($runState | ConvertTo-Json -Depth 6),[Text.UTF8Encoding]::new($false))}
}
trap {
    $failure=$_.Exception.Message
    if($runState){
        $runState.status='failed';$runState.message=$failure
        if($failure -match '\b(GAME_[A-Z0-9_]+)'){$runState.diagnosticCode=$Matches[1]}
        if($errText -and $errText -match '\b([A-Z][A-Z0-9]*_[A-Z0-9_]+)\b'){$runState.exceptionCode=$Matches[1]}
        if($errText -and $errText -match '(?i)\btick[=:]\s*(\d+)'){$runState.exceptionTick=[long]$Matches[1]}
        if($receipt -and (Test-Path -LiteralPath ($receipt+'.progress.json'))){
            try{$runState.reachedFrames=(Get-Content -Raw -LiteralPath ($receipt+'.progress.json') | ConvertFrom-Json).frames}catch{}
        }
        Write-GameRunReceipt
        [Console]::Error.WriteLine("Run receipt: $runReceipt")
    }
    [Console]::Error.WriteLine($failure)
    exit $runFailureExit
}
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
$projectPath=[IO.Path]::GetFullPath($Project)
$game=if([IO.Directory]::Exists($projectPath)){$projectPath}else{[IO.Path]::GetDirectoryName($projectPath)}
$manifest=Get-Content -Raw -LiteralPath (Join-Path $game 'game-sdk-manifest.json') | ConvertFrom-Json
if(-not $manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $game $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'GAME_RUN_BINDING: select the SDK pinned by the game.'}
if($manifest.gameName -cnotmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$'){throw 'GAME_RUN_NAME'}
if($AsLaunched -and $Script){throw 'GAME_SCRIPT_MODE: -AsLaunched cannot be combined with -Script.'}
if($AsLaunched -and -not $Smoke){throw 'GAME_SCRIPT_MODE: -AsLaunched requires -Smoke.'}
if($PSBoundParameters.ContainsKey('ProductArguments') -and -not $AsLaunched){throw 'GAME_SCRIPT_MODE: -ProductArguments requires -AsLaunched.'}
if($PSBoundParameters.ContainsKey('Launcher') -and -not $AsLaunched){throw 'GAME_RUN_LAUNCHER: -Launcher requires -AsLaunched.'}
if($PSBoundParameters.ContainsKey('Launcher') -and [string]::IsNullOrWhiteSpace($Launcher)){throw 'GAME_RUN_LAUNCHER: launcher path is empty.'}
if($Script){
    if($Smoke -or $Keys){throw 'GAME_SCRIPT_MODE: -Script is separate from -Smoke/-Keys.'}
    if(-not $IsWindows){throw 'GAME_SCRIPT_WINDOWS_ONLY'}
    . (Join-Path $sdk 'window-script.ps1')
    $inputScript=Read-WindowInputScript ([IO.Path]::GetFullPath($Script))
}
if($Keys -and -not $Smoke){throw 'GAME_RUN_KEYS: -Keys requires -Smoke'}
# Establish a new wrapper receipt before Build/host launch; child .smoke.json remains unchanged.
if(-not $OutputDirectory){$OutputDirectory=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.runs/'+$manifest.gameName+'/'+[Guid]::NewGuid().ToString('N'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
foreach($boundary in @($sdk,$game)+$(if($ProductDirectory){@([IO.Path]::GetFullPath($ProductDirectory))}else{@()})){
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_RUN_OUTPUT: run output must not overlap SDK, game or products.'}
}
foreach($artifact in @($output,$output+'.run.json',$output+'.smoke.json',$output+'.smoke.json.progress.json',$output+'.stdout.log',$output+'.stderr.log',$output+'.build.log')){
    if(Test-Path -LiteralPath $artifact){throw 'GAME_RUN_OUTPUT: choose a new output/receipt/log prefix.'}
}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
$runReceipt=$output+'.run.json'
$rebuildCommand="& '"+(Join-Path $sdk 'build-game.ps1').Replace("'","''")+"' -Project '"+$game.Replace("'","''")+"' -Runtime "+$Runtime
$runState=[ordered]@{schemaVersion=1;status='running';stage='Preflight';project=$game;runtime=$Runtime;productDirectory=$ProductDirectory;
    requestedFrames=$(if($Smoke -or $Script){$Frames}else{$null});reachedFrames=$null;buildExitCode=$null;childExitCode=$null;
    diagnosticCode=$null;exceptionCode=$null;exceptionTick=$null;message=$null;rebuildCommand=$rebuildCommand}
Write-GameRunReceipt

if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
$Dotnet=[IO.Path]::GetFullPath($Dotnet)
Push-Location -LiteralPath $sdk
try{if((& $Dotnet --version) -cne "10.0.403" -or $LASTEXITCODE -ne 0){throw "GAME_RUN_DOTNET: use the fixed .NET 10.0.403 host via -Dotnet <dotnet.exe>; PATH dotnet is incompatible."}}finally{Pop-Location}
$profile=$manifest.binarySdk.profileId
$allowedKeys=@('space','enter','escape','left','up','right','down','shift','control','alt','tab')+@([char[]]'abcdefghijklmnopqrstuvwxyz0123456789' | ForEach-Object {[string]$_})
if($Keys){
    $seenFrames=[Collections.Generic.HashSet[int]]::new()
    foreach($entry in $Keys.Split(';',[StringSplitOptions]::RemoveEmptyEntries)){
        $parts=$entry.Split(':');$at=0
        if($parts.Length -ne 2 -or -not [int]::TryParse($parts[0],[ref]$at) -or $at -lt 0 -or $at -ge $Frames -or -not $seenFrames.Add($at)){throw 'GAME_RUN_KEYS: unique zero-based frame:key+key entries within Frames required.'}
        $controls=if($parts[1] -ceq '-'){@()}else{@($parts[1].ToLowerInvariant().Split('+'))}
        $legacy=$profile.StartsWith('gravity-')
        foreach($key in $controls){
            if($key -cnotin $allowedKeys -or $legacy -and $key -cin @('shift','control','alt','tab')){
                throw "GAME_RUN_KEYS: unsupported '$key'. Keys: a..z, 0..9, space, enter, escape, left, up, right, down; GameWindow also shift/control/alt/tab. Use the same InputActionBinding.Control (A maps to a, not key-41). key-* and f1..f24 are unsupported by smoke. See docs/getting-started.md#smoke-keys-and-failures."
            }
        }
        if(@($controls | Select-Object -Unique).Count -ne $controls.Count){throw 'GAME_RUN_KEYS: duplicate control.'}
    }
}
if($profile -eq 'scene-game-v1' -or $profile -eq 'browser-host-v1' -or $profile.StartsWith('physics-mutable-')){throw "GAME_RUN_PROFILE: $profile is a CPU/CLI template; follow its README. Window smoke requires GameWindow or GameSmokeSession."}
$pwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop).Source
if(-not $ProductDirectory){
    $ProductDirectory=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.build/'+$manifest.gameName+'/'+$Runtime+'-'+[Guid]::NewGuid().ToString('N'))
    $runState.stage='Build';$runState.productDirectory=$ProductDirectory;Write-GameRunReceipt
    & $pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $Project -Runtime $Runtime -OutputDirectory $ProductDirectory -Dotnet $Dotnet 2>&1 | Tee-Object -FilePath ($output+'.build.log')
    $runState.buildExitCode=$LASTEXITCODE
    if($LASTEXITCODE -ne 0){$runFailureExit=$LASTEXITCODE;throw "GAME_RUN_BUILD_FAILED: exit=$LASTEXITCODE; rebuild: $rebuildCommand; see $output.build.log"}
}
$runState.stage='ProductValidation'
$ProductDirectory=[IO.Path]::GetFullPath($ProductDirectory)
$runState.productDirectory=$ProductDirectory;Write-GameRunReceipt
if($Launcher){
    try{
        $launcherPath=if([IO.Path]::IsPathRooted($Launcher)){[IO.Path]::GetFullPath($Launcher)}else{[IO.Path]::GetFullPath($Launcher,$ProductDirectory)}
        $prefix=$ProductDirectory.TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
        if(-not $launcherPath.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($launcherPath) -or [IO.Path]::GetExtension($launcherPath) -notin @('.exe','.cmd')){throw 'invalid path or extension'}
        # Resolve each component, including junctions; the final target must remain inside the product.
        $root=(Get-Item -LiteralPath $ProductDirectory -Force).FullName
        $relative=[IO.Path]::GetRelativePath($ProductDirectory,$launcherPath)
        $resolved=$root
        foreach($part in $relative.Split([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)){
            $item=Get-Item -LiteralPath (Join-Path $resolved $part) -Force
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){$item=$item.ResolveLinkTarget($true);if(-not $item){throw 'unresolved link'}}
            $resolved=[IO.Path]::GetFullPath($item.FullName)
            if(-not $resolved.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw 'link exits product'}
        }
    }catch{throw "GAME_RUN_LAUNCHER: launcher must be an existing .exe or .cmd inside ProductDirectory: $Launcher"}
}
$program=Join-Path $ProductDirectory ($manifest.gameName+$(if($Runtime -eq 'CoreCLR'){'.dll'}else{'.exe'}))
if(-not [IO.File]::Exists($program)){throw "GAME_RUN_PRODUCT: missing $program"}
. (Join-Path $sdk 'game-product.ps1')
$productReceipt=Join-Path $ProductDirectory 'game-product.json'
if(-not(Test-Path -LiteralPath $productReceipt)){throw "GAME_RUN_PRODUCT_STALE: missing build receipt; rebuild: $rebuildCommand"}
$product=Get-Content -Raw -LiteralPath $productReceipt | ConvertFrom-Json
if($product.schemaVersion -ne 1 -or $product.gameName -cne $manifest.gameName -or $product.runtime -cne $Runtime -or
   $product.profile -cne $profile -or $product.sdkManifestSha256 -cne $manifest.binarySdk.manifestSha256 -or
   $product.sourceFingerprint -cne (Get-GameSourceFingerprint $game -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1'))){
    throw "GAME_RUN_PRODUCT_STALE: runtime, SDK binding or game inputs differ; rebuild: $rebuildCommand"
}
foreach($file in $product.files){
    if(($file.path -cnotmatch '\A(?:[A-Za-z0-9_.-]+|shaders/author/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+|shaders/author/(?:author-shaders|target-plan)\.json|shaders/author/targets/textures/[0-9a-f]{64}\.ftx)\z' -or $file.path -match '(^|/)\.\.?(?:/|$)') -or -not(Test-Path -LiteralPath (Join-Path $ProductDirectory $file.path)) -or
       (Get-FileHash -LiteralPath (Join-Path $ProductDirectory $file.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256){
        throw "GAME_RUN_PRODUCT_STALE: product bytes differ: $($file.path); rebuild: $rebuildCommand"
    }
}
& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $profile --manifest-sha256 $manifest.binarySdk.manifestSha256
if($LASTEXITCODE -ne 0){$runFailureExit=$LASTEXITCODE;throw "GAME_RUN_SDK_FAILED: verification exit=$LASTEXITCODE"}
if(-not $OutputDirectory){$OutputDirectory=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.runs/'+$manifest.gameName+'/'+[Guid]::NewGuid().ToString('N'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
foreach($boundary in @($sdk,$game,$ProductDirectory)){
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_RUN_OUTPUT: run output must not overlap SDK, game or products.'}
}
if(Test-Path -LiteralPath $output){throw 'GAME_RUN_OUTPUT: choose a new output directory.'}
$shaders=Join-Path $sdk 'shaders'
if($AsLaunched){$arguments=@(if($null -ne $ProductArguments){$ProductArguments})}
elseif($profile.StartsWith('gravity-') -or $profile.StartsWith('physics-')){
    if($Smoke -and $profile.StartsWith('physics-')){throw "GAME_RUN_SMOKE_PROFILE: $profile uses a legacy window without the bounded GameWindow contract."}
    $arguments=@('--shaders',$shaders,'--output',$output)
    if($profile.StartsWith('physics-')){$arguments=@('--show')+$arguments}
}else{
    $arguments=@($shaders,$output)
    if($profile -in @('browser-scene-v1','browser-surface-v1')){$arguments=@('--window')+$arguments}
}
$start=[Diagnostics.ProcessStartInfo]::new()
$start.FileName=if($Launcher -and [IO.Path]::GetExtension($launcherPath) -ieq '.cmd'){$env:ComSpec}elseif($Launcher){$launcherPath}elseif($Runtime -eq 'CoreCLR'){$Dotnet}else{$program}
$start.WorkingDirectory=$ProductDirectory
$start.Environment['ENGINE_GAME_CACHE_DIRECTORY']=Join-Path $game '.cache/pipeline'
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
if($Launcher -and [IO.Path]::GetExtension($launcherPath) -ieq '.cmd'){
    # cmd expansion and control operators cannot be passed safely as literal arguments.
    if($launcherPath.IndexOfAny([char[]]"%`r`n") -ge 0){throw 'GAME_RUN_LAUNCHER: .cmd launcher path cannot contain percent signs or newlines.'}
    $forbidden=[char[]]([string]::Concat([char]34,'%!^&|<>',[char]13,[char]10))
    for($argumentIndex=0;$argumentIndex -lt $arguments.Count;$argumentIndex++){
        $characterIndex=$arguments[$argumentIndex].IndexOfAny($forbidden)
        if($characterIndex -ge 0){
            $character=[int][char]$arguments[$argumentIndex][$characterIndex]
            throw ('GAME_RUN_LAUNCHER_ARGUMENT: ProductArguments[{0}] contains character U+{1:X4} at index {2}; use an .exe launcher.' -f $argumentIndex,$character,$characterIndex)
        }
    }
    # cmd.exe strips the outermost quote pair; retain a second pair around a path containing spaces.
    $cmdArgs=@('"'+$launcherPath+'"')+@($arguments | ForEach-Object {'"'+($_ -replace '(\\*)"','$1$1\"' -replace '(\\+)$','$1$1')+'"'})
    $start.Arguments='/d /v:off /c "'+($cmdArgs -join ' ')+'"'
}else{
    if(-not $Launcher -and $Runtime -eq 'CoreCLR'){$start.ArgumentList.Add($program)}
    foreach($argument in $arguments){$start.ArgumentList.Add($argument)}
}
foreach($name in @('LLM_GAME_SMOKE_FRAMES','LLM_GAME_SMOKE_KEYS','LLM_GAME_SMOKE_RECEIPT','LLM_GAME_SCRIPT_FRAMES','LLM_GAME_SCRIPT_GATE','LLM_GAME_SCRIPT_RECEIPT','LLM_GAME_SCRIPT_READY')){$start.Environment.Remove($name) | Out-Null}
$receipt=$output+'.smoke.json'
if($Smoke){
    foreach($artifact in @($receipt,$receipt+'.progress.json',$output+'.stdout.log',$output+'.stderr.log')){
        if(Test-Path -LiteralPath $artifact){throw 'GAME_RUN_OUTPUT: smoke receipt/progress/log prefix already exists; choose a new output directory.'}
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($receipt)) | Out-Null
}
$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
if($Smoke){
    $start.Environment['LLM_GAME_SMOKE_FRAMES']=$Frames.ToString([Globalization.CultureInfo]::InvariantCulture)
    $start.Environment['LLM_GAME_SMOKE_KEYS']=$Keys
    $start.Environment['LLM_GAME_SMOKE_RECEIPT']=$receipt
}
if($Script){
    $start.Environment['LLM_GAME_SCRIPT_FRAMES']=$Frames.ToString()
    $start.Environment['LLM_GAME_SCRIPT_GATE']=$output+'.input-complete'
    $start.Environment['LLM_GAME_SCRIPT_RECEIPT']=$output+'.inspect.json'
    $start.Environment['LLM_GAME_SCRIPT_READY']=$output+'.input-complete.ready'
    foreach($path in @($output+'.input-complete',$output+'.input-complete.ready',$output+'.inspect.json')){if(Test-Path $path){throw 'GAME_RUN_OUTPUT: script artifacts exist.'}}
}
$runState.stage='Launch';Write-GameRunReceipt
try{$process=[Diagnostics.Process]::Start($start)}catch{throw "GAME_RUN_LAUNCH_FAILED: $($_.Exception.Message)"}
$runState.stage='Frames';Write-GameRunReceipt
$timedOut=$false
try{
    $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
    if($Script){
        $runState.stage='InputScript';Write-GameRunReceipt
        $runState.inputScript=Invoke-WindowInputScript $process $inputScript ($output+'.input-complete')
        Write-GameRunReceipt
    }
    if(($Smoke -or $Script) -and -not $process.WaitForExit(120000)){
        $timedOut=$true;$process.Kill($true)
    }
    $process.WaitForExit();$code=$process.ExitCode
    $outText=$stdout.GetAwaiter().GetResult();$errText=$stderr.GetAwaiter().GetResult()
    [IO.File]::WriteAllText($output+'.stdout.log',$outText)
    [IO.File]::WriteAllText($output+'.stderr.log',$errText)
}catch{if(-not $process.HasExited){$process.Kill($true);$process.WaitForExit()};throw}finally{$process.Dispose()}
$runState.childExitCode=$code
$reached='unknown (host reported no progress)'
if(Test-Path -LiteralPath ($receipt+'.progress.json')){
    $reached=(Get-Content -Raw -LiteralPath ($receipt+'.progress.json') | ConvertFrom-Json).frames
}
if($timedOut){throw "GAME_RUN_TIMEOUT: reached=$reached requested=$Frames event-pump frames; 120 seconds; see $output.stderr.log"}
if($Smoke -and $errText -match 'ErrorSurfaceLostKhr|SURFACE_LOST|SurfaceLost|VK_ERROR_SURFACE_LOST'){
    throw "GAME_RUN_SURFACE_LOST: reached=$reached requested=$Frames; childExit=$code; see $output.stderr.log"
}
if($code -ne 0){
    $lines=@($errText -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 })
    $exceptionLine=$null
    for($i=0;$i -lt $lines.Count;$i++){if($lines[$i] -match '^Unhandled exception\.\s*(.*)$'){$exceptionLine=$Matches[1];if(-not $exceptionLine -and $i+1 -lt $lines.Count){$exceptionLine=$lines[$i+1]};break}}
    if(-not $exceptionLine -and $lines.Count){$exceptionLine=$lines[-1]}
    if($exceptionLine){$exceptionLine=$exceptionLine.Trim();if($exceptionLine.Length -gt 300){$exceptionLine=$exceptionLine.Substring(0,300)};$exceptionLine="; stderr: $exceptionLine"}
    if($Smoke){throw "GAME_RUN_CHILD_FAILED: exit=$code; reached=$reached requested=$Frames$exceptionLine; see $output.stderr.log"}
    $runFailureExit=$code;throw "GAME_RUN_CHILD_FAILED: exit=$code$exceptionLine; see $output.stderr.log"
}
if($Smoke){
    if(-not(Test-Path -LiteralPath $receipt)){throw "GAME_RUN_SMOKE_INCOMPLETE: reached=$reached requested=$Frames; no completed receipt; host must implement GameWindow / GameSmokeSession and close normally."}
    if((Get-Content -Raw -LiteralPath $receipt | ConvertFrom-Json).frames -ne $Frames){throw 'GAME_RUN_SMOKE_INCOMPLETE: frame count mismatch.'}
}
if($Script){
    $inspectPath=$output+'.inspect.json'
    if(-not(Test-Path $inspectPath)){throw 'GAME_SCRIPT_INCOMPLETE: no Inspect receipt; require InspectState and normal completion.'}
    $inspection=Get-Content $inspectPath -Raw|ConvertFrom-Json
    if($inspection.frames -ne $Frames){throw 'GAME_SCRIPT_INCOMPLETE: frame mismatch.'}
    $runState.inspection=$inspection;$runState.reachedFrames=$Frames
}
$runState.status='passed';$runState.stage='Completed'
if($Smoke){$runState.reachedFrames=$Frames}
Write-GameRunReceipt
if($outText){Write-Output $outText}
Write-Output "Game run completed: $output; receipt=$runReceipt"
exit 0
