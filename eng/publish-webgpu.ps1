#Requires -Version 7.0
[CmdletBinding()]param([Parameter(Mandatory)][string]$Project,[string]$OutputDirectory,[string]$Dotnet,[string]$CompilerPath,[string]$NativeBridgePath)
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
$taskSelected=[IO.Path]::GetFullPath($Project,(Get-Location).ProviderPath);$taskSample=Join-Path $taskRoot 'src/Samples.GravityGate'
if(Test-Path -LiteralPath (Join-Path $taskSelected 'browser-game.json')){
    $taskBinding=Get-Content -LiteralPath (Join-Path $taskSelected 'browser-game.json') -Raw|ConvertFrom-Json
    if($taskBinding.profile-cne'render-game-webgpu-v1'){throw 'WEBGPU_PROFILE_UNSUPPORTED: use the bound Browser SDK build-game wrapper for this profile.'}
    $taskSdk=[IO.Path]::GetFullPath((Join-Path $taskSelected $taskBinding.sdkRoot));$taskBuildArgs=@{Project=$taskSelected};if($OutputDirectory){$taskBuildArgs.OutputDirectory=$OutputDirectory};if($Dotnet){$taskBuildArgs.Dotnet=$Dotnet}
    & (Join-Path $taskSdk 'build-game.ps1') @taskBuildArgs
    return
}
if($taskSelected-cnotin@($taskSample,(Join-Path $taskSample 'Samples.GravityGate.csproj'))){throw 'WEBGPU_PROFILE_UNSUPPORTED: initial Browser profile supports src/Samples.GravityGate. Other game modules require an explicit Browser profile.'}
$taskHost=Set-WebGpuEnvironment $taskRoot $Dotnet;$taskCompiler=Find-WebGpuTool $taskRoot '.tools/slang-2026.19/bin/slangc.exe' $CompilerPath
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/webgpu/publish-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $taskOutput){throw 'Publish output already exists. Use a new directory.'}
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Publish output must be below this checkout.'}
$taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
$taskRuntime=Join-Path $taskStage 'runtime';$taskWeb=Join-Path $taskStage 'site';$taskWatch=[Diagnostics.Stopwatch]::StartNew()
$taskInputPaths=@('Directory.Build.props','src/Engine.Gameplay.Browser/Engine.Gameplay.Browser.csproj','src/Engine.Gameplay.Browser/BrowserExports.cs','src/Samples.GravityGate/GravityGateModule.cs','eng/webgpu-toolchain.json')
foreach($taskBase in @('src/Engine.Core','src/Engine.Gameplay','src/Engine.Gameplay.Browser.Runtime')){$taskInputPaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskBase) -File -Recurse|Where-Object{$_.Extension-in@('.cs','.csproj')-and$_.FullName-notmatch '[\\/](?:bin|obj)[\\/]'}|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})}
$taskSourceHashes=@($taskInputPaths|Sort-Object -Unique|ForEach-Object{[ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_) -Algorithm SHA256).Hash.ToLowerInvariant()}})
Push-Location -LiteralPath $taskRoot
try{
    $taskBrowser=Join-Path $taskRoot 'src/Engine.Gameplay.Browser/Engine.Gameplay.Browser.csproj'
    $taskProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'webgpu-toolchain.json') -Raw|ConvertFrom-Json
    $taskProps='-p:NuGetLockFilePath=packages.webgpu-nativeaot.lock.json'
    $taskBrowserLock=Join-Path $taskRoot 'src/Engine.Gameplay.Browser/packages.webgpu-nativeaot.lock.json'
    $taskRestoreArgs=@('restore',$taskBrowser,'-r','browser-wasm','-p:RuntimeIdentifier=browser-wasm',$taskProps,'--configfile',(Join-Path $taskRoot 'src/Engine.Gameplay.Browser/NuGet.Config'))
    if(Test-Path -LiteralPath $taskBrowserLock){$taskRestoreArgs+='--locked-mode'}
    & $taskHost @taskRestoreArgs *> (Join-Path $taskStage 'restore.log');if($LASTEXITCODE-ne0){throw ('NativeAOT restore failed: '+$taskStage)}
    & $taskHost publish $taskBrowser -c Release -r browser-wasm $taskProps --no-restore -o $taskRuntime *> (Join-Path $taskStage 'nativeaot.log');if($LASTEXITCODE-ne0){throw ('NativeAOT publish failed: '+$taskStage)}
    $taskIl=Join-Path $taskStage 'engine-il';New-Item -ItemType Directory -Path $taskIl|Out-Null
    $taskNativeBin=Join-Path $taskRoot 'src/Engine.Gameplay.Browser/bin/Release/net10.0/browser-wasm'
    foreach($taskAssembly in @('Engine.Core.dll','Engine.Gameplay.dll','Engine.Gameplay.Browser.Runtime.dll')){Copy-Item -LiteralPath (Join-Path $taskNativeBin $taskAssembly) -Destination (Join-Path $taskIl $taskAssembly)}
    $taskBuilder=Join-Path $taskRoot 'src/Engine.WebGpu.Build/Engine.WebGpu.Build.csproj';$taskBuild=Join-Path $taskRoot '.cache/webgpu-build'
    $taskBuildArgs=@('build',$taskBuilder,'-c','Release','--artifacts-path',$taskBuild,'-p:NuGetLockFilePath=packages.webgpu-cook.lock.json','-v','minimal')
    if(Test-Path -LiteralPath (Join-Path $taskRoot 'src/Engine.WebGpu.Build/packages.webgpu-cook.lock.json')){$taskBuildArgs+='-p:RestoreLockedMode=true'}
    & $taskHost @taskBuildArgs *> (Join-Path $taskStage 'cook-tool.log');if($LASTEXITCODE-ne0){throw ('WebGPU cooker build failed: '+$taskStage)}
    $taskDll=Join-Path $taskBuild 'bin/Engine.WebGpu.Build/release/Engine.WebGpu.Build.dll'
    $taskCookArgs=@($taskDll,'--repository',$taskRoot,'--content',(Join-Path $taskRoot 'assets/gameplay'),'--runtime-output',$taskRuntime,'--output',$taskWeb,'--compiler',$taskCompiler,'--cache',(Join-Path $taskRoot '.cache/webgpu-shader-cook'))
    if(-not$NativeBridgePath){$taskDefaultBridge=Join-Path $taskRoot 'artifacts/webgpu-shaders/native-bridge/slang-webgpu-bridge.dll';if(Test-Path -LiteralPath $taskDefaultBridge){$NativeBridgePath=$taskDefaultBridge}}
    if($NativeBridgePath){$taskCookArgs+=@('--native-bridge',[IO.Path]::GetFullPath($NativeBridgePath))}
    & $taskHost @taskCookArgs *> (Join-Path $taskStage 'cook.log');if($LASTEXITCODE-ne0){throw ('WebGPU Cook failed: '+$taskStage)}
    $taskWatch.Stop()
    $taskSafeDirectory='safe.directory='+$taskRoot.Replace('\','/')
    $taskGitStatus=@(& git -c $taskSafeDirectory status --porcelain)
    if($LASTEXITCODE-ne0){throw 'Cannot record source status.'}
    foreach($taskInput in $taskSourceHashes){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskInput.path) -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskInput.sha256){throw ('Source changed during publish: '+$taskInput.path)}}
    $taskIlFiles=@(Get-ChildItem -LiteralPath $taskIl -File|Sort-Object Name|ForEach-Object{[ordered]@{path='engine-il/'+$_.Name;bytes=$_.Length;sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
    [ordered]@{schemaVersion=1;runtime='NativeAOT-LLVM';experimental=$true;profile='gravity-gate-v1';sdk=$taskProfile.sdkVersion;compiler=$taskProfile.compilerVersion;emscripten=$taskProfile.emscriptenVersion;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;sourceRevision=(& git -c $taskSafeDirectory rev-parse HEAD);sourceDirty=($taskGitStatus.Count-gt0);sourceHashes=$taskSourceHashes;engineIl=$taskIlFiles}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskStage 'build-receipt.json') -Encoding utf8NoBOM
    New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null;Move-Item -LiteralPath $taskStage -Destination $taskOutput
    Write-Output ('WebGPU NativeAOT publish: '+(Join-Path $taskOutput 'site'))
    Write-Output ('Preview: node '+(Join-Path $PSScriptRoot 'webgpu-preview.cjs')+' '+(Join-Path $taskOutput 'site'))
}finally{Pop-Location}
