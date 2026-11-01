[CmdletBinding()]param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-ssgi-mesh-importance-20261024';$taskConsumer=Join-Path $taskBaseline 'consumer/consumer-runtime-ws7-c672a0a2';$taskSdk=Join-Path $taskConsumer 'S'
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path $OutputDirectory){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskRefs=@(Get-ChildItem -LiteralPath (Join-Path $taskSdk 'lib/browser-surface/coreclr') -Filter '*.dll' -File|Where-Object BaseName -CNE 'Engine.Rendering')
$taskRefs+=Get-Item -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering/bin/Release/net10.0/Engine.Rendering.dll'),(Join-Path $taskConsumer 'B/CoreCLR/SurfaceGame.dll')
$taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><UseAppHost>false</UseAppHost></PropertyGroup><ItemGroup>'
foreach($taskFile in $taskRefs){$taskXml+='<Reference Include="'+$taskFile.BaseName+'"><HintPath>'+[Security.SecurityElement]::Escape($taskFile.FullName)+'</HintPath></Reference>'}
$taskXml+='</ItemGroup></Project>';[IO.File]::WriteAllText((Join-Path $OutputDirectory 'Quality.csproj'),$taskXml)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-ssgi-surface-filter.cs') -Destination (Join-Path $OutputDirectory 'Program.cs')
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'QualityRecipe.cs'),[IO.File]::ReadAllText((Join-Path $taskRoot 'assets/showcase/ssgi-surface-filter/SurfaceRecipe.cs')).Replace('namespace Samples.BrowserSurface;','namespace Quality;'))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
& $taskDotnet build (Join-Path $OutputDirectory 'Quality.csproj') -c Release --configfile (Join-Path $taskSdk 'NuGet.Config') -v quiet *> (Join-Path $OutputDirectory 'build.log');if($LASTEXITCODE-ne0){throw 'Quality compile failed'}
& $taskDotnet (Join-Path $OutputDirectory 'bin/Release/net10.0/Quality.dll') $OutputDirectory *> (Join-Path $OutputDirectory 'export.log');if($LASTEXITCODE-ne0){throw 'Quality authoring failed'}
$taskOld=Join-Path $taskBaseline 'preflight-v3/candidate'
if((Get-FileHash (Join-Path $taskOld 'plan.json')).Hash-cne(Get-FileHash (Join-Path $OutputDirectory 'reference/plan.json')).Hash){throw 'Legacy plan changed'}
Copy-Item -LiteralPath (Join-Path $taskOld 'cooked') -Destination (Join-Path $OutputDirectory 'reference/cooked') -Recurse
& $taskDotnet (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll') surface-game (Join-Path $taskSdk 'tools/surface-cook/root') (Join-Path $taskSdk 'shaders') (Join-Path $OutputDirectory 'candidate/cooked') (Join-Path $taskSdk 'tools/surface-cook/root/.tools/slang-2026.19/bin/slangc.exe') (Join-Path $OutputDirectory 'candidate/plan.json') (Join-Path $OutputDirectory 'candidate/scene.json') *> (Join-Path $OutputDirectory 'candidate/cook.log')
if($LASTEXITCODE-ne0){throw 'Candidate cook failed'}
Write-Output $OutputDirectory
