#Requires -Version 7.0
[CmdletBinding()]param([string]$Project='.',[Parameter(Mandatory)][string]$OutputDirectory,[string]$AuthoringDirectory,[string]$PreviousCookedDirectory,[string]$Dotnet,[switch]$NoShaderCache,[Nullable[int]]$ShaderCacheFileBytes,[switch]$ShaderIteration)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($AuthoringDirectory){$AuthoringDirectory=Resolve-SdkPath $AuthoringDirectory}
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
$cookClock=[Diagnostics.Stopwatch]::StartNew();$cookMark=0.0
function Write-CookTiming([string]$name){if($env:ENGINE_BUILD_TIMING -eq '1'){$now=$cookClock.Elapsed.TotalMilliseconds;Write-Host ('GAME_COOK_TIMING {0} {1:F3}ms' -f $name,($now-$script:cookMark));$script:cookMark=$now}}
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskSdk=[IO.Path]::GetFullPath($PSScriptRoot);$taskGame=Resolve-SdkPath $Project;$taskOutput=Resolve-SdkPath $OutputDirectory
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
& $Dotnet (Join-Path $taskSdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $taskSdk --profile browser-surface-v1 --manifest-sha256 $taskManifest.binarySdk.manifestSha256 --use-receipt 1
if($LASTEXITCODE-ne0){throw 'SDK verification failed'}
. (Join-Path $taskSdk 'sdk-components.ps1')
$web=Get-VerifiedSdkComponent $taskSdk web $taskManifest.binarySdk.manifestSha256
$taskLib=@((Join-Path $taskSdk 'lib/scene-window/coreclr'),(Join-Path $web 'lib'))
Write-CookTiming 'prepare-and-sdk-verify'
if(-not$AuthoringDirectory){
    # Reuse only the compiler's obj/bin. Authoring is still executed for every generation.
    $taskExport=Join-Path $taskGame '.cache/render.work/exporter'
    foreach($part in @('.cache','.cache/render.work','.cache/render.work/exporter')){
        $path=Join-Path $taskGame $part
        if((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'GAME_EXPORTER_CACHE_PATH: redirected exporter cache is not supported.'}
    }
    $null=[IO.Directory]::CreateDirectory($taskExport)
    $taskExportLock=[IO.File]::Open((Join-Path $taskExport 'exporter.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try{
    $taskName=$taskManifest.gameName
    if($taskName-cnotmatch'\A[A-Za-z][A-Za-z0-9_]{0,63}\z'){throw 'Invalid game name'}
    $taskXml=[xml]'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><MSBuildEnableWorkloadResolver>false</MSBuildEnableWorkloadResolver></PropertyGroup><ItemGroup /></Project>'
    $taskItems=$taskXml.SelectSingleNode('/Project/ItemGroup')
    foreach($taskFile in @((Join-Path $taskGame 'SurfaceRecipe.cs'),(Join-Path $taskGame 'SceneDemo.cs'),(Join-Path $taskExport 'Export.cs'))){$taskNode=$taskXml.CreateElement('Compile');$taskNode.SetAttribute('Include',$taskFile);$null=$taskItems.AppendChild($taskNode)}
    foreach($taskDll in Get-ChildItem -LiteralPath $taskLib -Filter '*.dll' -File){$taskNode=$taskXml.CreateElement('Reference');$taskNode.SetAttribute('Include',$taskDll.BaseName);$taskHint=$taskXml.CreateElement('HintPath');$taskHint.InnerText=$taskDll.FullName;$null=$taskNode.AppendChild($taskHint);$null=$taskItems.AppendChild($taskNode)}
    $taskProject=Join-Path $taskExport 'Export.csproj'
    $taskProjectText=$taskXml.OuterXml
    if(-not [IO.File]::Exists($taskProject) -or [IO.File]::ReadAllText($taskProject) -cne $taskProjectText){[IO.File]::WriteAllText($taskProject,$taskProjectText)}
    $taskCode=@"
using System.Numerics;
using Engine.Rendering;
var demo=new Generated.$taskName.SceneDemo();
Directory.CreateDirectory(args[0]);
File.WriteAllText(Path.Combine(args[0],"plan.json"),demo.Plan.CanonicalJson);
var plan=Generated.$taskName.SurfaceRecipe.Plan();var shadows=plan.InspectShadows();
File.WriteAllText(Path.Combine(args[0],"scene.json"),RenderSceneDocument.FromScene(demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0)).Scene,shadowEnabled:shadows.Length!=0,shadowSceneId:shadows.Length==0?null:Generated.$taskName.SurfaceRecipe.SceneId).CanonicalJson);
"@
    $taskCodePath=Join-Path $taskExport 'Export.cs'
    if(-not [IO.File]::Exists($taskCodePath) -or [IO.File]::ReadAllText($taskCodePath) -cne $taskCode){[IO.File]::WriteAllText($taskCodePath,$taskCode)}
    function Get-ExporterInputs {
        $files=@((Join-Path $taskGame 'SurfaceRecipe.cs'),(Join-Path $taskGame 'SceneDemo.cs'),$taskProject,$taskCodePath,(Join-Path $taskSdk 'NuGet.Config'))
        $files+=@(Get-ChildItem -LiteralPath $taskLib -Filter '*.dll' -File | ForEach-Object FullName)
        $lines=@($Dotnet)+@($files | Sort-Object | ForEach-Object { $_+' '+(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash })
        return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))))
    }
    $taskInputHash=Get-ExporterInputs;$taskInputFile=Join-Path $taskExport 'inputs.sha256'
    $taskRebuild= -not [IO.File]::Exists($taskInputFile) -or [IO.File]::ReadAllText($taskInputFile) -cne $taskInputHash
    $taskBuildArgs=@('build',$taskProject,'-c','Release','--configfile',(Join-Path $taskSdk 'NuGet.Config'),'-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false','-o',(Join-Path $taskExport 'bin'))
    if($taskRebuild){$taskBuildArgs+='-t:Rebuild'}
    & $Dotnet @taskBuildArgs
    if($LASTEXITCODE-ne0){
        Write-Warning 'GAME_EXPORTER_DEPENDENCY_HINT: The standard exporter compiles SurfaceRecipe.cs and SceneDemo.cs, not other game-owned source files. Candidate: export compatible plan.json and scene.json with the game-owned authoring code, pass their directory to cook-game.ps1 -AuthoringDirectory, then pass the cooked generation to build-game.ps1 -CookedDirectory. A custom host must also consume that generation; otherwise retain its game-owned Cook. See docs/fast-edit-and-delivery.md.'
        throw 'Game authoring exporter build failed; previous products unchanged'
    }
    if((Get-ExporterInputs) -cne $taskInputHash){throw 'GAME_EXPORTER_INPUT_CHANGED: retry with stable authoring inputs.'}
    [IO.File]::WriteAllText($taskInputFile,$taskInputHash)
    Write-CookTiming 'exporter-prepare-and-build'
    $AuthoringDirectory=Join-Path ($taskOutput+'.work') 'authoring'
    & $Dotnet (Join-Path $taskExport 'bin/Export.dll') $AuthoringDirectory
    if($LASTEXITCODE-ne0){throw 'Game authoring export failed; previous products unchanged'}
    Write-CookTiming 'authoring-export'
    }finally{$taskExportLock.Dispose()}
}
$taskCookRoot=Join-Path $taskSdk 'tools/surface-cook/root'
$taskArgs=@('surface-game',$taskCookRoot,(Join-Path $taskSdk 'shaders'),$taskOutput,(Join-Path $taskCookRoot '.tools/slang-2026.19/bin/slangc.exe'),(Join-Path $AuthoringDirectory 'plan.json'),(Join-Path $AuthoringDirectory 'scene.json'))
if($PreviousCookedDirectory){$taskArgs += (Resolve-SdkPath $PreviousCookedDirectory)}elseif(-not $NoShaderCache -or $null -ne $ShaderCacheFileBytes -or $ShaderIteration){$taskArgs += '-'}
if(-not $NoShaderCache){
    $cacheFolder=if($ShaderIteration){if($null -ne $ShaderCacheFileBytes){'.cache/shader-iteration-budget'}else{'.cache/shader-iteration'}}elseif($null -ne $ShaderCacheFileBytes){'.cache/shader-budget'}else{'.cache/shader'}
    if(-not $ShaderIteration -and $null -eq $ShaderCacheFileBytes){
        # Older SDKs put explicit budget namespaces beneath the compatibility root.
        # Keep them intact and use a fresh independent root; legacy publication rejects
        # nested directories, so continuing there would recompile on every later Cook.
        foreach($part in @('.cache','.cache/shader','.cache/shader/native')){
            $path=Join-Path $taskGame $part
            if((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'AUTHORING_PERSISTENT_CACHE_PATH'}
        }
        $oldNative=Join-Path $taskGame '.cache/shader/native'
        if(Test-Path -LiteralPath $oldNative -PathType Container){
            $oldBudgets=@(Get-ChildItem -LiteralPath $oldNative -Directory -Filter 'budget-*' | Where-Object Name -Match '^budget-[0-9a-f]{64}$')
            if(@($oldBudgets | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count){throw 'AUTHORING_PERSISTENT_CACHE_PATH'}
            if($oldBudgets.Count){$cacheFolder='.cache/shader-standard';Write-Host 'GAME_SHADER_CACHE_NAMESPACE_SPLIT: retained legacy budget cache; using a separate compatibility cache.'}
        }
    }
    $taskArgs += [IO.Path]::GetFullPath((Join-Path $taskGame $cacheFolder))
}elseif($null -ne $ShaderCacheFileBytes -or $ShaderIteration){$taskArgs += '-'}
if($null -ne $ShaderCacheFileBytes){$taskArgs += $ShaderCacheFileBytes.ToString([Globalization.CultureInfo]::InvariantCulture)}elseif($ShaderIteration){$taskArgs += '-'}
if($ShaderIteration){$taskArgs += 'iteration'}
& $Dotnet (Join-Path $taskSdk 'tools/surface-cook/Engine.Rendering.WebGpu.Tool.dll') @taskArgs
if($LASTEXITCODE-ne0){throw 'Game Cook failed; previous generation unchanged'}
Write-CookTiming 'surface-cook'
Write-Output ('Game render generation: '+$taskOutput)
