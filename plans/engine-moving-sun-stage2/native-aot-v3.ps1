#Requires -Version 7
$ErrorActionPreference='Stop'
$env:PATH='C:/Program Files (x86)/Microsoft Visual Studio/Installer;'+$env:PATH
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$env:DOTNET_CLI_HOME=Join-Path $work '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages'
$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$project=Join-Path $work 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
$product=Join-Path $work 'artifacts/moving-sun-stage2-native-aot-v3'
$output='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-moving-sun/stage2/native-aot-v3'
$shaders=Join-Path $work 'artifacts/api-discovery-stage2-sdk/shaders'
& $dotnet restore $project -r win-x64 -p:PublishAot=true --locked-mode -p:NuGetAudit=false
if($LASTEXITCODE){exit $LASTEXITCODE}
& $dotnet publish $project -c Release -r win-x64 --no-restore -p:PublishAot=true -p:NuGetAudit=false -m:1 -o $product
if($LASTEXITCODE){exit $LASTEXITCODE}
& (Join-Path $product 'Engine.Rendering.PipelineProbe.exe') directional-sun-deferred --output $output --engine-root $work --shaders $shaders
exit $LASTEXITCODE
