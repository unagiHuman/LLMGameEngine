#Requires -Version 7.0
[CmdletBinding()]param([Parameter(Mandatory)][string]$Publication,[string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
$taskCaller=(Get-Location).ProviderPath;$taskPublication=[IO.Path]::GetFullPath($Publication,$taskCaller);$taskReport=Get-Content -LiteralPath (Join-Path $taskPublication 'build-report.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskReport.profile-cne'render-authoring-webgpu-v1'){throw 'A successful common rendering publication is required.'}
$taskSourceGame=$null;$taskSourceGamePath=Join-Path $taskPublication 'source-game.json'
if(Test-Path -LiteralPath $taskSourceGamePath){
    $taskSourceGame=Get-Content -LiteralPath $taskSourceGamePath -Raw|ConvertFrom-Json
    if($taskSourceGame.schemaVersion-ne1-or$taskSourceGame.profile-cne'source-render-game-v1'-or$taskSourceGame.cameraMode-cne'source'-or@($taskSourceGame.sourceFiles).Count-lt1-or@($taskSourceGame.sourceFiles).Count-gt16-or$taskSourceGame.game-cne'runtime-game.cs'){throw 'Invalid owned source-game closure.'}
    foreach($taskRuntimeSource in $taskSourceGame.sourceFiles){if($taskRuntimeSource-cnotmatch'^runtime-sources/[A-Za-z0-9_.-]+\.cs$'-or-not(Test-Path -LiteralPath (Join-Path $taskPublication $taskRuntimeSource) -PathType Leaf)){throw 'Invalid runtime source path.'}}
}
$taskSourceBases=@('Directory.Build.props','global.json','eng/webgpu-toolchain.json','eng/export-render-webgpu-sdk.ps1','src/Engine.Core','src/Engine.Gameplay','src/Engine.Gameplay.Browser.Runtime','src/Engine.Rendering.WebGpu','eng/webgpu-native','eng/webgpu-sdk','eng/private/webgpu-environment.ps1')
if($taskSourceGame){$taskSourceBases+=@('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Rendering.Live.Contracts','src/Engine.Rendering.Live/RenderLiveContracts.cs','src/Engine.Gameplay.Browser.AuthoringRuntime')}
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/webgpu-sdk/EngineRenderBrowserSdk-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskCaller)
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new SDK output directory.'}
$taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskOutput)
if($taskRelative.StartsWith('..')-or[IO.Path]::IsPathRooted($taskRelative)-or$taskRelative.Split([IO.Path]::DirectorySeparatorChar)[0]-cne'artifacts'){throw 'SDK output must be a new artifact directory in this checkout.'}
foreach($taskInput in @($taskOutput,$taskPublication)){for($taskAncestor=$taskInput;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'SDK refuses redirected paths.'}}}
if($taskOutput.StartsWith($taskPublication+[IO.Path]::DirectorySeparatorChar)-or$taskPublication.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar)){throw 'SDK output and publication must not overlap.'}
$taskInputs=@(Get-ChildItem -LiteralPath $taskPublication -File -Recurse|ForEach-Object{
    if($_.Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Publication refuses redirected files.'}
    [ordered]@{path=[IO.Path]::GetRelativePath($taskPublication,$_.FullName).Replace('\','/');sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
})
if(@(Get-ChildItem -LiteralPath $taskPublication -Force -Recurse|Where-Object{$_.Attributes-band[IO.FileAttributes]::ReparsePoint}).Count){throw 'Publication refuses redirected directories.'}
$taskSourceInputs=@(foreach($taskBase in $taskSourceBases){
    Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskBase) -File -Recurse|Where-Object{$_.FullName-notmatch '[\\/](?:bin|obj)[\\/]'}|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/');sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
})
$taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
function Copy-RenderSdkFile([string]$From,[string]$To){$taskTarget=Join-Path $taskStage $To;New-Item -ItemType Directory -Path (Split-Path $taskTarget -Parent) -Force|Out-Null;Copy-Item -LiteralPath $From -Destination $taskTarget}
$taskDotnet=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe';Set-WebGpuBuildHostEnvironment $taskRoot
$taskAssemblyProject=if($taskSourceGame){'Engine.Gameplay.Browser.AuthoringRuntime'}else{'Engine.Gameplay.Browser.Runtime'}
$taskProject=Join-Path $taskRoot ('src/'+$taskAssemblyProject+'/'+$taskAssemblyProject+'.csproj');$taskBuild=Join-Path $taskRoot '.cache/webgpu-browser-il'
$taskArgs=@('build',$taskProject,'-c','Release','--artifacts-path',$taskBuild,'-p:PublishAot=false','-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false','-v','minimal')+@(Get-WebGpuPortableBuildArguments $taskRoot $taskProject)
if($taskSourceGame){$taskArgs+='-p:RestoreLockedMode=false'}
Push-Location -LiteralPath $taskRoot
try{& $taskDotnet @taskArgs *> (Join-Path $taskStage 'engine-il.log');$taskBuildExit=$LASTEXITCODE}finally{Pop-Location}
if($taskBuildExit-ne0){throw ('Browser engine IL build failed: '+$taskStage)}
foreach($taskAssembly in Get-ChildItem -LiteralPath (Join-Path $taskBuild ('bin/'+$taskAssemblyProject+'/release')) -Filter '*.dll' -File){
    if($taskAssembly.Name-cmatch'CodeAnalysis|Engine\.Rendering\.Live\.dll'){throw 'Shipping SDK refuses the CoreCLR compiler.'}
    Copy-RenderSdkFile $taskAssembly.FullName ('lib/'+$taskAssembly.Name)
}
$taskProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'webgpu-toolchain.json') -Raw|ConvertFrom-Json
$taskHostRid=if($IsLinux){'linux-x64'}elseif($IsWindows){'win-x64'}else{throw 'Pinned NativeAOT Browser build host is not supported.'}
$taskPackages=Join-Path $taskRoot '.cache/webgpu-browser-packages';New-Item -ItemType Directory -Path $taskPackages -Force|Out-Null
$taskPackageProject=Join-Path $taskPackages 'BrowserPackages.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><RuntimeIdentifier>browser-wasm</RuntimeIdentifier><SelfContained>true</SelfContained><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><NuGetLockFilePath>packages.lock.json</NuGetLockFilePath><MSBuildEnableWorkloadResolver>false</MSBuildEnableWorkloadResolver></PropertyGroup><ItemGroup><PackageReference Include="Microsoft.DotNet.ILCompiler.LLVM" Version="[$($taskProfile.compilerVersion),$($taskProfile.compilerVersion)]" /><PackageReference Include="runtime.$taskHostRid.Microsoft.DotNet.ILCompiler.LLVM" Version="[$($taskProfile.compilerVersion),$($taskProfile.compilerVersion)]" /></ItemGroup></Project>
"@|Set-Content -LiteralPath $taskPackageProject -Encoding utf8NoBOM
$taskRestore=@('restore',$taskPackageProject,'--configfile',(Join-Path $taskRoot 'src/Engine.Gameplay.Browser/NuGet.Config'),'-p:NuGetAudit=false','-v','minimal')
$taskRestoreReceipt=Join-Path $taskPackages 'restore-success.sha256'
$taskRestoreFingerprint=(Get-FileHash -LiteralPath $taskPackageProject -Algorithm SHA256).Hash
if((Test-Path -LiteralPath $taskRestoreReceipt)-and(Get-Content -LiteralPath $taskRestoreReceipt -Raw).Trim()-ceq$taskRestoreFingerprint){$taskRestore+='--locked-mode'}else{$taskRestore+='--force-evaluate'}
Push-Location -LiteralPath $taskRoot
try{& $taskDotnet @taskRestore *> (Join-Path $taskStage 'restore-packages.log');$taskRestoreExit=$LASTEXITCODE}finally{Pop-Location}
if($taskRestoreExit-ne0){throw ('Pinned NativeAOT package restore failed: '+$taskStage)}
$taskRestoreFingerprint|Set-Content -LiteralPath $taskRestoreReceipt -Encoding utf8NoBOM
$taskLock=Get-Content -LiteralPath (Join-Path $taskPackages 'packages.lock.json') -Raw|ConvertFrom-Json -AsHashtable;$taskPackageNames=@{}
foreach($taskTarget in $taskLock.dependencies.Values){foreach($taskItem in $taskTarget.GetEnumerator()){if($taskItem.Value.type-ceq'Project'){continue};$taskId=$taskItem.Key.ToLowerInvariant();$taskVersion=$taskItem.Value.resolved;$taskPackageNames[$taskId+'/'+$taskVersion]=$taskId+'.'+$taskVersion+'.nupkg'}}
foreach($taskItem in $taskPackageNames.GetEnumerator()){Copy-RenderSdkFile (Join-Path (Join-Path $env:NUGET_PACKAGES $taskItem.Key) $taskItem.Value) ('packages/'+$taskItem.Value)}
foreach($taskInput in $taskInputs){
    if($taskSourceGame-and($taskInput.path-cin@('source-game.json','source-export-receipt.json','runtime-game.cs')-or$taskInput.path.StartsWith('runtime-sources/'))){continue}
    Copy-RenderSdkFile (Join-Path $taskPublication $taskInput.path) ('web/'+$taskInput.path)
}
# Cooked Plan/Scene remain publication-owned. The matching Game Host and executor belong to this SDK build.
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering.WebGpu') -Filter 'webgpu*.mjs' -File){Copy-RenderSdkFile $taskFile.FullName ('web/'+$taskFile.Name)}
foreach($taskFile in @{'render-game-host.mjs'='render-game-host.mjs';'render-game-main.mjs'='main.mjs';'render-game-camera.mjs'='camera.mjs';'render-game-index.html'='index.html';'render-game-startup-ui.mjs'='startup-ui.mjs';'render-game-startup-ui.css'='startup-ui.css'}.GetEnumerator()){Copy-RenderSdkFile (Join-Path $PSScriptRoot ('webgpu-sdk/'+$taskFile.Key)) ('web/'+$taskFile.Value)}
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'webgpu-sdk/templates/render-game') -File){Copy-RenderSdkFile $taskFile.FullName ('templates/render-game/'+$taskFile.Name)}
if($taskSourceGame){
    Copy-RenderSdkFile (Join-Path $taskPublication $taskSourceGame.game) 'templates/render-game/Game.cs'
    foreach($taskRuntimeSource in $taskSourceGame.sourceFiles){Copy-RenderSdkFile (Join-Path $taskPublication $taskRuntimeSource) ('templates/render-game/RuntimeSources/'+[IO.Path]::GetFileName($taskRuntimeSource))}
    Copy-RenderSdkFile $taskSourceGamePath 'templates/render-game/source-game.json'
}
foreach($taskName in @('Directory.Build.props','Directory.Build.targets')){'<Project />'|Set-Content -LiteralPath (Join-Path $taskStage ('templates/render-game/'+$taskName)) -Encoding utf8NoBOM}
Copy-RenderSdkFile (Join-Path $PSScriptRoot 'webgpu-sdk/sdk.cjs') 'tools/sdk.cjs'
Copy-RenderSdkFile (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1') 'tools/webgpu-environment.ps1'
Copy-RenderSdkFile (Join-Path $PSScriptRoot 'webgpu-sdk/Browser.props') 'build/Browser.props'
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'webgpu-sdk/native') -File){Copy-RenderSdkFile $taskFile.FullName ('native/'+$taskFile.Name)}
Copy-RenderSdkFile (Join-Path $PSScriptRoot 'webgpu-sdk/render-game-README.md') 'README.md'
foreach($taskName in @('new-game.ps1','build-game.ps1')){Copy-RenderSdkFile (Join-Path $PSScriptRoot ('webgpu-sdk/'+$taskName)) $taskName}
Copy-RenderSdkFile (Join-Path $PSScriptRoot 'webgpu-toolchain.json') 'webgpu-toolchain.json';Copy-RenderSdkFile (Join-Path $taskRoot 'global.json') 'global.json';Copy-RenderSdkFile (Join-Path $taskRoot 'LICENSE') 'LICENSE'
$taskSnapshotBases=@('src/Engine.Core','src/Engine.Gameplay','src/Engine.Gameplay.Browser.Runtime','src/Engine.Rendering.WebGpu','eng/webgpu-native','eng/webgpu-toolchain.json')
if($taskSourceGame){$taskSnapshotBases+=@('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Rendering.Live.Contracts','src/Engine.Rendering.Live/RenderLiveContracts.cs','src/Engine.Gameplay.Browser.AuthoringRuntime')}
foreach($taskBase in $taskSnapshotBases){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskBase) -File -Recurse){if($taskFile.FullName-match '[\\/](?:bin|obj)[\\/]'){continue};Copy-RenderSdkFile $taskFile.FullName ('sources/'+[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/'))}}
$taskNode=(Get-Command node -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
& $taskNode (Join-Path $taskStage 'sources/eng/webgpu-native/topology-kernel.cjs') --verify --root (Join-Path $taskStage 'sources')
if($LASTEXITCODE-ne0){throw 'SDK source snapshot contains a stale topology kernel.'}
$taskSources=@(Get-ChildItem -LiteralPath (Join-Path $taskStage 'sources') -File -Recurse|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath((Join-Path $taskStage 'sources'),$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
$taskSources|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $taskStage 'sources/source-manifest.json') -Encoding utf8NoBOM
foreach($taskInput in $taskInputs){if((Get-FileHash -LiteralPath (Join-Path $taskPublication $taskInput.path) -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskInput.sha256){throw 'Publication changed during SDK export.'}}
foreach($taskInput in $taskSourceInputs){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskInput.path) -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskInput.sha256){throw 'Source changed during SDK export.'}}
[ordered]@{schemaVersion=1;profile='render-game-webgpu-v1';runtime='NativeAOT-LLVM';compilerHost=$taskHostRid;sourceRevision=(& git -C $taskRoot rev-parse HEAD);sourceDirty=(@(& git -C $taskRoot status --porcelain).Count-gt0);sourceHashes=$taskSourceInputs;renderingInputs=$taskInputs}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskStage 'build-receipt.json') -Encoding utf8NoBOM
$taskFiles=@(Get-ChildItem -LiteralPath $taskStage -File -Recurse|Where-Object{-not$_.FullName.StartsWith((Join-Path $taskStage 'sources')+[IO.Path]::DirectorySeparatorChar)}|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskStage,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
[ordered]@{schemaVersion=1;profile='render-game-webgpu-v1';runtime='NativeAOT-LLVM';sdkVersion=$taskProfile.sdkVersion;compilerHost=$taskHostRid;experimental=$true;sourceRevision=(& git -C $taskRoot rev-parse HEAD);renderPlanSha256=$taskReport.planSha256;files=$taskFiles}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskStage 'browser-sdk.json') -Encoding utf8NoBOM
New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null;Move-Item -LiteralPath $taskStage -Destination $taskOutput
Write-Output ('Generic Browser binary SDK: '+$taskOutput)
