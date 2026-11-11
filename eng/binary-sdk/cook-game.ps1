#Requires -Version 7.0
[CmdletBinding()]param([string]$Project='.',[Parameter(Mandatory)][string]$OutputDirectory,[string]$AuthoringDirectory,[string]$PreviousCookedDirectory,[string]$Dotnet,[switch]$NoShaderCache,[Nullable[int]]$ShaderCacheFileBytes)
$ErrorActionPreference='Stop'
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskSdk=[IO.Path]::GetFullPath($PSScriptRoot);$taskGame=[IO.Path]::GetFullPath($Project);$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
$taskManifest=Get-Content -LiteralPath (Join-Path $taskGame 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if($taskManifest.binarySdk.profileId-cne'browser-surface-v1'-or[IO.Path]::GetFullPath((Join-Path $taskGame $taskManifest.binarySdk.sdkRoot))-ine$taskSdk){throw 'Game Cook requires a browser-surface game bound to this SDK'}
foreach($taskBoundary in @($taskSdk,$taskGame)){
    if($taskOutput-ieq$taskBoundary-or$taskOutput.StartsWith($taskBoundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$taskBoundary.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cook output must not overlap SDK or game sources'}
}
if((Test-Path -LiteralPath $taskOutput)-or(Test-Path -LiteralPath ($taskOutput+'.cook-reuse.json'))){throw 'GAME_COOK_OUTPUT_EXISTS: choose a new output generation; the accepted generation remains unchanged.'}
for($taskAncestor=$taskOutput;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){
    if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Redirected Cook output'}
}
if(-not$Dotnet){. (Join-Path $taskSdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $taskSdk}
& $Dotnet (Join-Path $taskSdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $taskSdk --profile browser-surface-v1 --manifest-sha256 $taskManifest.binarySdk.manifestSha256
if($LASTEXITCODE-ne0){throw 'SDK verification failed'}
if(-not$AuthoringDirectory){
    $taskExport=Join-Path ($taskOutput+'.work') 'exporter';$null=[IO.Directory]::CreateDirectory($taskExport)
    $taskName=$taskManifest.gameName
    if($taskName-cnotmatch'\A[A-Za-z][A-Za-z0-9_]{0,63}\z'){throw 'Invalid game name'}
    $taskXml=[xml]'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><MSBuildEnableWorkloadResolver>false</MSBuildEnableWorkloadResolver></PropertyGroup><ItemGroup /></Project>'
    $taskItems=$taskXml.SelectSingleNode('/Project/ItemGroup')
    foreach($taskFile in @((Join-Path $taskGame 'SurfaceRecipe.cs'),(Join-Path $taskGame 'SceneDemo.cs'),(Join-Path $taskExport 'Export.cs'))){$taskNode=$taskXml.CreateElement('Compile');$taskNode.SetAttribute('Include',$taskFile);$null=$taskItems.AppendChild($taskNode)}
    foreach($taskDll in Get-ChildItem -LiteralPath (Join-Path $taskSdk 'lib/browser-surface/coreclr') -Filter '*.dll' -File){$taskNode=$taskXml.CreateElement('Reference');$taskNode.SetAttribute('Include',$taskDll.BaseName);$taskHint=$taskXml.CreateElement('HintPath');$taskHint.InnerText=$taskDll.FullName;$null=$taskNode.AppendChild($taskHint);$null=$taskItems.AppendChild($taskNode)}
    $taskProject=Join-Path $taskExport 'Export.csproj';$taskXml.Save($taskProject)
    $taskCode=@"
using System.Numerics;
using Engine.Rendering;
var demo=new Generated.$taskName.SceneDemo();
Directory.CreateDirectory(args[0]);
File.WriteAllText(Path.Combine(args[0],"plan.json"),demo.Plan.CanonicalJson);
var plan=Generated.$taskName.SurfaceRecipe.Plan();var shadows=plan.InspectShadows();
File.WriteAllText(Path.Combine(args[0],"scene.json"),RenderSceneDocument.FromScene(demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0)).Scene,shadowEnabled:shadows.Length!=0,shadowSceneId:shadows.Length==0?null:Generated.$taskName.SurfaceRecipe.SceneId).CanonicalJson);
"@
    [IO.File]::WriteAllText((Join-Path $taskExport 'Export.cs'),$taskCode)
    & $Dotnet build $taskProject -c Release --configfile (Join-Path $taskSdk 'NuGet.Config') -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false -o (Join-Path $taskExport 'bin')
    if($LASTEXITCODE-ne0){throw 'Game authoring exporter build failed; previous products unchanged'}
    $AuthoringDirectory=Join-Path ($taskOutput+'.work') 'authoring'
    & $Dotnet (Join-Path $taskExport 'bin/Export.dll') $AuthoringDirectory
    if($LASTEXITCODE-ne0){throw 'Game authoring export failed; previous products unchanged'}
}
$taskCookRoot=Join-Path $taskSdk 'tools/surface-cook/root'
$taskArgs=@('surface-game',$taskCookRoot,(Join-Path $taskSdk 'shaders'),$taskOutput,(Join-Path $taskCookRoot '.tools/slang-2026.19/bin/slangc.exe'),(Join-Path $AuthoringDirectory 'plan.json'),(Join-Path $AuthoringDirectory 'scene.json'))
if($PreviousCookedDirectory){$taskArgs += [IO.Path]::GetFullPath($PreviousCookedDirectory)}elseif(-not $NoShaderCache -or $null -ne $ShaderCacheFileBytes){$taskArgs += '-'}
if(-not $NoShaderCache){$taskArgs += [IO.Path]::GetFullPath((Join-Path $taskGame '.cache/shader'))}elseif($null -ne $ShaderCacheFileBytes){$taskArgs += '-'}
if($null -ne $ShaderCacheFileBytes){$taskArgs += $ShaderCacheFileBytes.ToString([Globalization.CultureInfo]::InvariantCulture)}
& $Dotnet (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll') @taskArgs
if($LASTEXITCODE-ne0){throw 'Game Cook failed; previous generation unchanged'}
Write-Output ('Game render generation: '+$taskOutput)
