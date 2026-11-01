[CmdletBinding()]param([Parameter(Mandatory)][string]$OutputDirectory,[string]$ReferenceDirectory='')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskBaseline=Read-SdkConsumerReport (Join-Path $taskRoot 'artifacts/instant-game-ssgi-mesh-probe-20261023/consumer-v2/report.json')
$taskSdk=$taskBaseline.sdk;$taskCore=$taskBaseline.runs|Where-Object runtime -CEQ CoreCLR
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path $OutputDirectory){throw 'New output required'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskRefs=@(Get-ChildItem -LiteralPath (Join-Path $taskSdk 'lib/browser-surface/coreclr') -Filter '*.dll' -File|Where-Object BaseName -CNE 'Engine.Rendering')
$taskRefs+=Get-Item -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering/bin/Release/net10.0/Engine.Rendering.dll'),(Join-Path $taskCore.product 'SurfaceGame.dll')
$taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><UseAppHost>false</UseAppHost></PropertyGroup><ItemGroup>'
foreach($taskFile in $taskRefs){$taskXml+='<Reference Include="'+$taskFile.BaseName+'"><HintPath>'+[Security.SecurityElement]::Escape($taskFile.FullName)+'</HintPath></Reference>'}
$taskXml+='</ItemGroup></Project>';[IO.File]::WriteAllText((Join-Path $OutputDirectory 'Quality.csproj'),$taskXml)
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-ssgi-mesh-importance.cs') -Destination (Join-Path $OutputDirectory 'Program.cs')
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'QualityRecipe.cs'),[IO.File]::ReadAllText((Join-Path $taskRoot 'assets/showcase/ssgi-mesh-importance/SurfaceRecipe.cs')).Replace('namespace Samples.BrowserSurface;','namespace Quality;'))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
& $taskDotnet build (Join-Path $OutputDirectory 'Quality.csproj') -c Release --configfile (Join-Path $taskSdk 'NuGet.Config') -v quiet *> (Join-Path $OutputDirectory 'build.log');if($LASTEXITCODE-ne0){throw 'Quality fixture compile failed'}
& $taskDotnet (Join-Path $OutputDirectory 'bin/Release/net10.0/Quality.dll') export $OutputDirectory *> (Join-Path $OutputDirectory 'export.log');if($LASTEXITCODE-ne0){throw 'Quality authoring failed'}
foreach($taskVariant in @('reference','candidate','reference-proof','candidate-proof','overlap-proof')){
 if($ReferenceDirectory-and$taskVariant.StartsWith('reference')){
  $taskOld=Join-Path $ReferenceDirectory $taskVariant
  if((Get-FileHash (Join-Path $taskOld 'plan.json')).Hash-cne(Get-FileHash (Join-Path $OutputDirectory ($taskVariant+'/plan.json'))).Hash){throw 'Reference authoring changed'}
  Copy-Item -LiteralPath (Join-Path $taskOld 'cooked') -Destination (Join-Path $OutputDirectory ($taskVariant+'/cooked')) -Recurse
  continue
 }
 & $taskDotnet (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll') surface-game (Join-Path $taskSdk 'tools/surface-cook/root') (Join-Path $taskSdk 'shaders') (Join-Path $OutputDirectory ($taskVariant+'/cooked')) (Join-Path $taskSdk 'tools/surface-cook/root/.tools/slang-2026.19/bin/slangc.exe') (Join-Path $OutputDirectory ($taskVariant+'/plan.json')) (Join-Path $OutputDirectory ($taskVariant+'/scene.json')) *> (Join-Path $OutputDirectory ($taskVariant+'/cook.log'))
 if($LASTEXITCODE-ne0){throw ('Quality cook failed: '+$taskVariant)}
}
& $taskDotnet (Join-Path $OutputDirectory 'bin/Release/net10.0/Quality.dll') native $OutputDirectory *> (Join-Path $OutputDirectory 'native.log');if($LASTEXITCODE-ne0){throw 'Quality native GPU fixture failed'}
Write-Output $OutputDirectory
