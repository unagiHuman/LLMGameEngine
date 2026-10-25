#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
      [switch]$Smoke,[ValidateRange(1,4096)][int]$Frames=120,[string]$Keys='',
      [string]$ProductDirectory,[string]$OutputDirectory,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
$projectPath=[IO.Path]::GetFullPath($Project)
$game=if([IO.Directory]::Exists($projectPath)){$projectPath}else{[IO.Path]::GetDirectoryName($projectPath)}
$manifest=Get-Content -Raw -LiteralPath (Join-Path $game 'game-sdk-manifest.json') | ConvertFrom-Json
if(-not $manifest.binarySdk -or [IO.Path]::GetFullPath((Join-Path $game $manifest.binarySdk.sdkRoot)) -ine $sdk){throw 'GAME_RUN_BINDING: select the SDK pinned by the game.'}
if($manifest.gameName -cnotmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$'){throw 'GAME_RUN_NAME'}
if($Keys -and -not $Smoke){throw 'GAME_RUN_KEYS: -Keys requires -Smoke'}
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
$Dotnet=[IO.Path]::GetFullPath($Dotnet)
Push-Location -LiteralPath $sdk
try{if((& $Dotnet --version) -cne "10.0.401" -or $LASTEXITCODE -ne 0){throw "GAME_RUN_DOTNET: use the fixed .NET 10.0.401 host via -Dotnet <dotnet.exe>; PATH dotnet is incompatible."}}finally{Pop-Location}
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
    & $pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $Project -Runtime $Runtime -OutputDirectory $ProductDirectory -Dotnet $Dotnet
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
}
$ProductDirectory=[IO.Path]::GetFullPath($ProductDirectory)
$program=Join-Path $ProductDirectory ($manifest.gameName+$(if($Runtime -eq 'CoreCLR'){'.dll'}else{'.exe'}))
if(-not [IO.File]::Exists($program)){throw "GAME_RUN_PRODUCT: missing $program"}
. (Join-Path $sdk 'game-product.ps1')
$productReceipt=Join-Path $ProductDirectory 'game-product.json'
if(-not(Test-Path -LiteralPath $productReceipt)){throw 'GAME_RUN_PRODUCT_STALE: missing build receipt; rebuild with this SDK build-game.ps1.'}
$product=Get-Content -Raw -LiteralPath $productReceipt | ConvertFrom-Json
if($product.schemaVersion -ne 1 -or $product.gameName -cne $manifest.gameName -or $product.runtime -cne $Runtime -or
   $product.profile -cne $profile -or $product.sdkManifestSha256 -cne $manifest.binarySdk.manifestSha256 -or
   $product.sourceFingerprint -cne (Get-GameSourceFingerprint $game)){
    throw 'GAME_RUN_PRODUCT_STALE: runtime, SDK binding or game inputs differ; rebuild before launch.'
}
foreach($file in $product.files){
    if([IO.Path]::GetFileName($file.path) -cne $file.path -or -not(Test-Path -LiteralPath (Join-Path $ProductDirectory $file.path)) -or
       (Get-FileHash -LiteralPath (Join-Path $ProductDirectory $file.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256){
        throw "GAME_RUN_PRODUCT_STALE: product bytes differ: $($file.path); rebuild."
    }
}
& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $profile --manifest-sha256 $manifest.binarySdk.manifestSha256
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
if(-not $OutputDirectory){$OutputDirectory=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.runs/'+$manifest.gameName+'/'+[Guid]::NewGuid().ToString('N'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
foreach($boundary in @($sdk,$game,$ProductDirectory)){
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_RUN_OUTPUT: run output must not overlap SDK, game or products.'}
}
if(Test-Path -LiteralPath $output){throw 'GAME_RUN_OUTPUT: choose a new output directory.'}
$shaders=Join-Path $sdk 'shaders'
if($profile.StartsWith('gravity-') -or $profile.StartsWith('physics-')){
    if($Smoke -and $profile.StartsWith('physics-')){throw "GAME_RUN_SMOKE_PROFILE: $profile uses a legacy window without the bounded GameWindow contract."}
    $arguments=@('--shaders',$shaders,'--output',$output)
    if($profile.StartsWith('physics-')){$arguments=@('--show')+$arguments}
}else{
    $arguments=@($shaders,$output)
    if($profile -in @('browser-scene-v1','browser-surface-v1')){$arguments=@('--window')+$arguments}
}
$start=[Diagnostics.ProcessStartInfo]::new()
$start.FileName=if($Runtime -eq 'CoreCLR'){$Dotnet}else{$program}
$start.WorkingDirectory=$ProductDirectory
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
if($Runtime -eq 'CoreCLR'){$start.ArgumentList.Add($program)}
foreach($argument in $arguments){$start.ArgumentList.Add($argument)}
foreach($name in @('LLM_GAME_SMOKE_FRAMES','LLM_GAME_SMOKE_KEYS','LLM_GAME_SMOKE_RECEIPT')){$start.Environment.Remove($name) | Out-Null}
$receipt=$output+'.smoke.json'
if($Smoke){
    foreach($artifact in @($receipt,$receipt+'.progress.json',$output+'.stdout.log',$output+'.stderr.log')){
        if(Test-Path -LiteralPath $artifact){throw 'GAME_RUN_OUTPUT: smoke receipt/progress/log prefix already exists; choose a new output directory.'}
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($receipt)) | Out-Null
    $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
}
if($Smoke){
    $start.Environment['LLM_GAME_SMOKE_FRAMES']=$Frames.ToString([Globalization.CultureInfo]::InvariantCulture)
    $start.Environment['LLM_GAME_SMOKE_KEYS']=$Keys
    $start.Environment['LLM_GAME_SMOKE_RECEIPT']=$receipt
}
$process=[Diagnostics.Process]::Start($start)
$timedOut=$false
try{
    if($Smoke){$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()}
    if($Smoke -and -not $process.WaitForExit(120000)){
        $timedOut=$true;$process.Kill($true)
    }
    $process.WaitForExit();$code=$process.ExitCode
    if($Smoke){
        $outText=$stdout.GetAwaiter().GetResult();$errText=$stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText($output+'.stdout.log',$outText)
        [IO.File]::WriteAllText($output+'.stderr.log',$errText)
    }
}finally{$process.Dispose()}
$reached='unknown (host reported no progress)'
if(Test-Path -LiteralPath ($receipt+'.progress.json')){
    $reached=(Get-Content -Raw -LiteralPath ($receipt+'.progress.json') | ConvertFrom-Json).frames
}
if($timedOut){throw "GAME_RUN_TIMEOUT: reached=$reached requested=$Frames event-pump frames; 120 seconds; see $output.stderr.log"}
if($Smoke -and $errText -match 'ErrorSurfaceLostKhr|SURFACE_LOST|SurfaceLost|VK_ERROR_SURFACE_LOST'){
    throw "GAME_RUN_SURFACE_LOST: reached=$reached requested=$Frames; childExit=$code; see $output.stderr.log"
}
if($code -ne 0){
    if($Smoke){throw "GAME_RUN_CHILD_FAILED: exit=$code; reached=$reached requested=$Frames; see $output.stderr.log"}
    exit $code
}
if($Smoke){
    if(-not(Test-Path -LiteralPath $receipt)){throw "GAME_RUN_SMOKE_INCOMPLETE: reached=$reached requested=$Frames; no completed receipt; host must implement GameWindow / GameSmokeSession and close normally."}
    if((Get-Content -Raw -LiteralPath $receipt | ConvertFrom-Json).frames -ne $Frames){throw 'GAME_RUN_SMOKE_INCOMPLETE: frame count mismatch.'}
}
Write-Output "Game run completed: $output"
exit 0
