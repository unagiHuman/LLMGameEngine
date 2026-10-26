param([Parameter(Mandatory)][string]$Sdk,[Parameter(Mandatory)][string]$OutputDirectory,
      [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[switch]$PhysicsOnly)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($Sdk);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path $out){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($out)
. (Join-Path $sdk 'dotnet-host.ps1');$dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$results=@()
foreach($physics in $(if($PhysicsOnly){@($true)}else{@($false,$true)})){
    $name=if($physics){'RigidSkeleton'}else{'EmptySkeleton'};$game=Join-Path $out $name
    $options=@{Name=$name;OutputDirectory=$game};if($physics){$options.Physics=$true}
    & pwsh -NoProfile -File (Join-Path $sdk 'new-game.ps1') @options *> (Join-Path $out ($name+'-generate.log'));if($LASTEXITCODE){throw 'Generate failed'}
    $product=Join-Path $out ($name+'-product')
    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime $Runtime -OutputDirectory $product *> (Join-Path $out ($name+'-build.log'));if($LASTEXITCODE){throw ('Build failed: '+$name)}
    & { if($Runtime -ceq 'CoreCLR'){& $dotnet (Join-Path $product ($name+'.dll')) --self-test}else{& (Join-Path $product ($name+'.exe')) --self-test} } *> (Join-Path $out ($name+'-test.log'));if($LASTEXITCODE){throw 'Self test failed'}
    & pwsh -NoProfile -File (Join-Path $sdk 'run-game.ps1') -Project $game -ProductDirectory $product -Runtime $Runtime -Smoke -Frames 12 -OutputDirectory (Join-Path $out ($name+'-smoke')) *> (Join-Path $out ($name+'-smoke.log'));if($LASTEXITCODE){throw 'Smoke failed'}
    $env:MINIGAME_SHADERS=Join-Path $sdk 'shaders'
    & { if($Runtime -ceq 'CoreCLR'){& $dotnet (Join-Path $product ($name+'.dll')) --capture (Join-Path $out ($name+'.ppm'))}else{& (Join-Path $product ($name+'.exe')) --capture (Join-Path $out ($name+'.ppm'))} } *> (Join-Path $out ($name+'-capture.log'));if($LASTEXITCODE){throw 'Offscreen capture failed'}
    $results+=@{game=$name;generated=$true;built=$true;saveRestore=$true;rejection=$true;smoke=12}
    [IO.File]::WriteAllText((Join-Path $out 'results.json'),($results|ConvertTo-Json -Depth 10))
}
Write-Output 'Skeleton default + physics generation/build/checkpoint/smoke PASS'
