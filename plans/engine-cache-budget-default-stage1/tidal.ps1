#Requires -Version 7
$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$out=Join-Path $root 'artifacts/engine-cache-budget-default/stage1/tidal'
$runtime=Join-Path $root 'artifacts/tidal-cove-runtime/20261107-015646-ac8107c';$source=Join-Path $root 'artifacts/engine-frame-overlap/stage1/source/tidal-cove'
if(Test-Path $out){throw 'output exists'}
. (Join-Path $source 'presentation.ps1');$Camera='Scene';$Profile=$false;$FrameTimings=$false;$taskPresentation=Get-TidalPresentation -SourceDirectory $source
$wrapper=Get-Content (Join-Path $root 'artifacts/engine-frame-overlap/stage1/c-gpu1/realtime/realtime-view01.ps1') -Raw
$match=[regex]::Match($wrapper,'(?s)\$taskEnv=@\{.*?\r?\n\}');if(-not $match.Success){throw 'baseline environment missing'}
Invoke-Expression $match.Value;foreach($key in $taskEnv.Keys){[Environment]::SetEnvironmentVariable($key,$taskEnv[$key],'Process')}
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
& (Join-Path $work '.tools/dotnet/dotnet.exe') (Join-Path $work 'artifacts/cache-budget-live/Engine.GraphicsShowcase.Live.dll') graphics-showcase --engine-root $runtime --live-source (Join-Path $source 'live-coastsun.json') --output $out --shaders (Join-Path $runtime 'shaders') --frames 16 --animation-step 0.016666666666666666 --capture-every 0 --free-camera false --save-pipeline false
if($LASTEXITCODE){exit $LASTEXITCODE}
$live=Get-Content (Join-Path $out 'live.json') -Raw|ConvertFrom-Json;$hash=(Get-FileHash $live.capturePath).Hash.ToLowerInvariant();$expected='d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053'
@{hash=$hash;expected=$expected;match=$hash-ceq$expected;frames=$live.frames;status=$live.status;cleanupFailure=$live.cleanupFailure}|ConvertTo-Json|Set-Content -Encoding utf8 (Join-Path $out 'comparison.json')
if($hash -cne $expected){throw 'tidal image mismatch'}
