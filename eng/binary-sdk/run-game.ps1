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
    $start.Environment['LLM_GAME_SMOKE_FRAMES']=$Frames.ToString([Globalization.CultureInfo]::InvariantCulture)
    $start.Environment['LLM_GAME_SMOKE_KEYS']=$Keys
    $start.Environment['LLM_GAME_SMOKE_RECEIPT']=$receipt
}
$process=[Diagnostics.Process]::Start($start)
try{
    if($Smoke -and -not $process.WaitForExit(120000)){
        $process.Kill($true);$process.WaitForExit();throw 'GAME_RUN_TIMEOUT: smoke did not terminate normally within 120 seconds.'
    }
    $process.WaitForExit();$code=$process.ExitCode
}finally{$process.Dispose()}
if($code -ne 0){exit $code}
if($Smoke){
    if(-not(Test-Path -LiteralPath $receipt)){throw 'GAME_RUN_SMOKE_INCOMPLETE: no frame receipt; host must implement GameWindow / GameSmokeSession.'}
    if((Get-Content -Raw -LiteralPath $receipt | ConvertFrom-Json).frames -ne $Frames){throw 'GAME_RUN_SMOKE_INCOMPLETE: frame count mismatch.'}
}
Write-Output "Game run completed: $output"
exit 0
