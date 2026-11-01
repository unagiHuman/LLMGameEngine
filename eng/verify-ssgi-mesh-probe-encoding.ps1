[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory,[switch]$PrepareOnly)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if($taskReport.status-cne'passed'-or(Test-Path $taskOutput)){throw 'Verified consumer and new output required'}
$null=[IO.Directory]::CreateDirectory($taskOutput);$taskSdk=$taskReport.sdk;$taskCore=$taskReport.runs|Where-Object runtime -CEQ CoreCLR
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskRefs=@(Get-ChildItem -LiteralPath (Join-Path $taskSdk 'lib/browser-surface/coreclr') -Filter '*.dll' -File)+@(Get-Item -LiteralPath (Join-Path $taskCore.product 'SurfaceGame.dll'))
$taskRefs+=@(Get-Item -LiteralPath (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll'),(Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Cook.dll'))
$taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><UseAppHost>false</UseAppHost></PropertyGroup><ItemGroup>'
foreach($f in $taskRefs){$taskXml+='<Reference Include="'+[Security.SecurityElement]::Escape($f.BaseName)+'"><HintPath>'+[Security.SecurityElement]::Escape($f.FullName)+'</HintPath></Reference>'}
$taskXml+='</ItemGroup></Project>'
[IO.File]::WriteAllText((Join-Path $taskOutput 'Probe.csproj'),$taskXml)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-ssgi-mesh-probe-encoding.cs') -Destination (Join-Path $taskOutput 'Program.cs')
$taskLegacy=[IO.File]::ReadAllText((Join-Path $taskRoot 'assets/showcase/ssgi-importance/SurfaceRecipe.cs')).Replace('namespace Samples.BrowserSurface;','namespace Legacy;')
[IO.File]::WriteAllText((Join-Path $taskOutput 'LegacyRecipe.cs'),$taskLegacy)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
& $taskDotnet build (Join-Path $taskOutput 'Probe.csproj') -c Release --configfile (Join-Path $taskSdk 'NuGet.Config') -v quiet *> (Join-Path $taskOutput 'build.log')
if($LASTEXITCODE-ne0){throw 'Encoding fixture compile failed'}
$taskFixture=Join-Path $taskOutput 'bin/Release/net10.0/Probe.dll'
& $taskDotnet $taskFixture export $taskOutput *> (Join-Path $taskOutput 'export.log');if($LASTEXITCODE-ne0){throw 'Encoding fixture export failed'}
$taskOld=Read-SdkConsumerReport (Join-Path $taskRoot 'artifacts/instant-game-ssgi-importance-20261023/consumer-v3/report.json');$taskOldCore=$taskOld.runs|Where-Object runtime -CEQ CoreCLR
& $taskDotnet $taskFixture legacy (Join-Path $taskOldCore.product 'render/plan.json') (Join-Path (Split-Path $taskOutput -Parent) 'legacy-plan-final.json');if($LASTEXITCODE-ne0){throw 'Legacy sphere graph changed'}
& $taskDotnet $taskFixture cube-contract (Join-Path (Split-Path $taskOutput -Parent) 'cube-target-contract.json');if($LASTEXITCODE-ne0){throw 'Common Cube target contract failed'}
$taskCookRoot=Join-Path $taskSdk 'tools/surface-cook/root'
& $taskDotnet $taskFixture capacity (Join-Path (Split-Path $taskOutput -Parent) 'capacity.json') $taskCookRoot (Join-Path $taskOutput 'capacity-work') (Join-Path (Split-Path $taskOutput -Parent) 'capacity-cook.json') *> (Join-Path $taskOutput 'capacity.log');if($LASTEXITCODE-ne0){throw 'Maximum capacity Shader Cook failed'}
if($PrepareOnly){Write-Output 'CPU authoring / legacy / maximum Shader Cook prepared; GPU not invoked';return}
foreach($name in @('Radiance','DiffuseIrradianceOverPi')){
 $taskVariant=Join-Path $taskOutput $name
 & $taskDotnet (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll') surface-game $taskCookRoot (Join-Path $taskSdk 'shaders') (Join-Path $taskVariant 'cooked') (Join-Path $taskCookRoot '.tools/slang-2026.19/bin/slangc.exe') (Join-Path $taskVariant 'plan.json') (Join-Path $taskVariant 'scene.json') *> (Join-Path $taskVariant 'cook.log')
 if($LASTEXITCODE-ne0){throw ('Encoding fixture Cook failed: '+$name)}
}
& $taskDotnet $taskFixture native $taskOutput *> (Join-Path $taskOutput 'native.log');if($LASTEXITCODE-ne0){throw 'Encoding GPU fixture failed'}
& $taskDotnet $taskFixture device (Join-Path $taskCore.product 'render/native/surface.dpv') (Join-Path (Split-Path $taskOutput -Parent) 'native-device.json');if($LASTEXITCODE-ne0){throw 'Accepted game adapter query failed'}
Write-Output $taskOutput
