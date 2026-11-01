[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='CoreCLR',
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$EmsdkRoot,[switch]$UpdateLocks,
    [string]$EngineProductRoot='artifacts/instant-game-host-sdk-20261021/EngineSdk-v1/lib/scene-window/CoreCLR')
$ErrorActionPreference='Stop';$PSNativeCommandUseErrorActionPreference=$false
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $taskOutput){throw 'Output exists'}
$taskProducts=[IO.Path]::GetFullPath($EngineProductRoot)
if(-not(Test-Path -LiteralPath (Join-Path $taskProducts 'Engine.Gameplay.dll'))){throw 'Engine products missing'}
$null=New-Item -ItemType Directory -Path $taskOutput
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:MSBuildEnableWorkloadResolver='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskLib=Join-Path $taskOutput 'lib';$null=New-Item -ItemType Directory -Path $taskLib
Copy-Item -LiteralPath (Join-Path $taskProducts 'Engine.Core.dll'),(Join-Path $taskProducts 'Engine.Gameplay.dll') -Destination $taskLib
$taskRuntimeProject=Join-Path $taskRoot 'src/Engine.Gameplay.Browser.Runtime/Engine.Gameplay.Browser.Runtime.csproj'
$taskLocked=([bool](-not$UpdateLocks)).ToString().ToLowerInvariant()
& $taskDotnet build $taskRuntimeProject -c Release -p:PublishAot=false -p:NuGetAudit=false -p:NuGetLockFilePath=packages.host.lock.json "-p:RestoreLockedMode=$taskLocked" "-p:EngineProductRoot=$taskLib" --artifacts-path (Join-Path $taskOutput 'il-build') -m:1 -nr:false -p:UseSharedCompilation=false -o $taskLib 2>&1|Tee-Object (Join-Path $taskOutput 'il-build.log')
if($LASTEXITCODE-ne0){throw 'Browser runtime IL build failed'}
$taskProject=Join-Path $taskRoot 'examples/BrowserHostStarter/BrowserHostStarter.csproj'
$taskRid=if($Runtime-eq'Wasm'){'browser-wasm'}else{'win-x64'}
$taskAot=if($Runtime-eq'NativeAOT'){'true'}else{'false'}
$taskCommon=@('-c','Release','-r',$taskRid,"-p:PublishAot=$taskAot","-p:EngineProductRoot=$taskLib",'-p:NuGetAudit=false',"-p:NuGetLockFilePath=packages.host-$Runtime.lock.json","-p:RestoreLockedMode=$taskLocked",'--artifacts-path',(Join-Path $taskOutput 'game-build'),'-m:1','-nr:false','-p:UseSharedCompilation=false')
if($Runtime-eq'Wasm'){
    . (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
    Set-WebGpuEmscriptenEnvironment $taskRoot $EmsdkRoot
    # Reuse the fixed offline compiler feed when available, without modifying that worktree.
    $taskFeed=Join-Path $taskRoot 'artifacts/worktrees/webgpu/.cache/nuget/packages'
    $taskCommon+=@('--source',$taskFeed,'--source',(Join-Path $taskRoot '.cache/nuget/packages'))
}
$taskPublish=Join-Path $taskOutput 'product'
if($Runtime-eq'NativeAOT'){
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskBuild=Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments (@('publish',$taskProject)+$taskCommon+@('-o',$taskPublish))
    $taskBuild.StandardOutput+$taskBuild.StandardError|Tee-Object (Join-Path $taskOutput 'game-build.log');if($taskBuild.ExitCode-ne0){throw 'Native build failed'}
}else{
    & $taskDotnet publish $taskProject @taskCommon -o $taskPublish 2>&1|Tee-Object (Join-Path $taskOutput 'game-build.log')
    if($LASTEXITCODE-ne0){throw 'Game build failed'}
}
if($Runtime-eq'CoreCLR'){& $taskDotnet (Join-Path $taskPublish 'BrowserHostStarter.dll') (Join-Path $taskOutput 'verification.json');if($LASTEXITCODE-ne0){throw 'CoreCLR verification failed'}}
if($Runtime-eq'NativeAOT'){& (Join-Path $taskPublish 'BrowserHostStarter.exe') (Join-Path $taskOutput 'verification.json');if($LASTEXITCODE-ne0){throw 'NativeAOT verification failed'}}
[ordered]@{status='built';runtime=$Runtime;product=$taskPublish;engineProducts=$taskProducts;scope='Common Host browser adapter and portable client; sample references binary engine DLLs.'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskOutput 'build-report.json') -Encoding utf8
Write-Output $taskOutput
