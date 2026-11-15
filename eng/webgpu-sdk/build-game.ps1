#Requires -Version 7.0
[CmdletBinding()]param([string]$Project=(Get-Location).Path,[string]$OutputDirectory,[string]$Dotnet,[string]$EmsdkRoot)
$ErrorActionPreference='Stop';$taskCaller=(Get-Location).ProviderPath;$taskProject=[IO.Path]::GetFullPath($Project,$taskCaller);$taskSdk=$PSScriptRoot
if($Dotnet){$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskCaller)}
if($EmsdkRoot){$EmsdkRoot=[IO.Path]::GetFullPath($EmsdkRoot,$taskCaller)}
if($OutputDirectory){$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskCaller)}
Push-Location -LiteralPath $taskProject
try {
if(-not$Dotnet-and$env:DOTNET_ROOT){$taskCandidate=Join-Path $env:DOTNET_ROOT $(if($IsWindows){'dotnet.exe'}else{'dotnet'});if(Test-Path -LiteralPath $taskCandidate){$Dotnet=$taskCandidate}}
if(-not$Dotnet){for($taskParent=$taskSdk;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){$taskCandidate=Join-Path $taskParent $(if($IsWindows){'.tools/dotnet/dotnet.exe'}else{'.tools/dotnet/dotnet'});if(Test-Path -LiteralPath $taskCandidate){$Dotnet=$taskCandidate;break}}}
if(-not$Dotnet){$Dotnet=(Get-Command dotnet -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source}
if((& $Dotnet --version)-cne'10.0.403'){throw 'Browser SDK requires .NET SDK 10.0.403.'}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'browser-sdk.json') -Raw|ConvertFrom-Json
$taskHostRid=if($IsLinux){'linux-x64'}elseif($IsWindows){'win-x64'}else{throw 'Pinned NativeAOT Browser build host is not supported.'}
if($taskManifest.compilerHost-and$taskManifest.compilerHost-cne$taskHostRid){throw ('This SDK supplies NativeAOT packages for '+$taskManifest.compilerHost+'. Export a Browser SDK for '+$taskHostRid+'.')}
. (Join-Path $taskSdk 'tools/webgpu-environment.ps1')
Set-WebGpuEmscriptenEnvironment $taskSdk $EmsdkRoot
& $env:EMSDK_NODE (Join-Path $taskSdk 'tools/sdk.cjs') validate $taskProject;if($LASTEXITCODE-ne0){throw 'Browser SDK binding validation failed.'}
if(-not$OutputDirectory){$OutputDirectory=Join-Path (Split-Path $taskProject -Parent) ('.build/webgpu-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $taskOutput){throw 'Output already exists.'}
foreach($taskInputRoot in @($taskSdk,$taskProject)){if($taskOutput.Equals($taskInputRoot,[StringComparison]::OrdinalIgnoreCase)-or$taskOutput.StartsWith($taskInputRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$taskInputRoot.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Output must not overlap SDK or game inputs.'}}
for($taskAncestor=Split-Path $taskOutput -Parent;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if(Test-Path -LiteralPath $taskAncestor){if((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Output cannot follow redirected ancestors.'}}}
$taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path (Split-Path $taskProject -Parent) '.build/dotnet-home';$env:NUGET_PACKAGES=Join-Path (Split-Path $taskProject -Parent) '.build/nuget';$env:MSBuildEnableWorkloadResolver='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCsproj=Join-Path $taskProject 'BrowserGame.csproj';$taskArgs=@('restore',$taskCsproj,'-p:RuntimeIdentifier=browser-wasm','-p:NuGetLockFilePath=packages.browser-nativeaot.lock.json','--configfile',(Join-Path $taskProject 'NuGet.Config'))
$taskRestoreReceipt=Join-Path $taskProject 'packages.browser-nativeaot.restore-inputs'
$taskRestoreFingerprint=(@($taskCsproj,(Join-Path $taskProject 'browser-game.json'),(Join-Path $taskProject 'NuGet.Config'))|ForEach-Object{(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash})-join':'
if((Test-Path -LiteralPath $taskRestoreReceipt)-and(Get-Content -LiteralPath $taskRestoreReceipt -Raw).Trim()-ceq$taskRestoreFingerprint){$taskArgs+='--locked-mode'}else{$taskArgs+='--force-evaluate'}
& $Dotnet @taskArgs *> (Join-Path $taskStage 'restore.log');if($LASTEXITCODE-ne0){throw ('Browser restore failed: '+$taskStage)}
$taskRestoreFingerprint|Set-Content -LiteralPath $taskRestoreReceipt -Encoding utf8NoBOM
& $Dotnet publish $taskCsproj -c Release -r browser-wasm --no-restore -p:NuGetLockFilePath=packages.browser-nativeaot.lock.json -o (Join-Path $taskStage 'runtime') *> (Join-Path $taskStage 'nativeaot.log');if($LASTEXITCODE-ne0){throw ('Browser native publish failed: '+$taskStage)}
& $env:EMSDK_NODE (Join-Path $taskSdk 'tools/sdk.cjs') assemble $taskProject (Join-Path $taskStage 'runtime') (Join-Path $taskStage 'site') *> (Join-Path $taskStage 'assemble.log');if($LASTEXITCODE-ne0){throw ('Browser site assembly failed: '+$taskStage)}
New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null;Move-Item -LiteralPath $taskStage -Destination $taskOutput
Write-Output ('Browser NativeAOT site: '+(Join-Path $taskOutput 'site'))
} finally { Pop-Location }
