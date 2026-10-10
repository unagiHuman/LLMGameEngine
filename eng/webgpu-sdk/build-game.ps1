#Requires -Version 7.0
[CmdletBinding()]param([string]$Project=(Get-Location).Path,[string]$OutputDirectory,[string]$Dotnet,[string]$EmsdkRoot)
$ErrorActionPreference='Stop';$taskProject=[IO.Path]::GetFullPath($Project);$taskSdk=$PSScriptRoot
if(-not$Dotnet){for($taskParent=$taskSdk;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if(Test-Path -LiteralPath (Join-Path $taskParent '.tools/dotnet/dotnet.exe')){$Dotnet=Join-Path $taskParent '.tools/dotnet/dotnet.exe';break}}}
if(-not$Dotnet){$Dotnet=(Get-Command dotnet -ErrorAction Stop).Source}
if((& $Dotnet --version)-cne'10.0.401'){throw 'Browser SDK requires .NET SDK 10.0.401.'}
if(-not$EmsdkRoot){for($taskParent=$taskSdk;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if(Test-Path -LiteralPath (Join-Path $taskParent '.tools/emsdk/upstream/emscripten/emcc.bat')){$EmsdkRoot=Join-Path $taskParent '.tools/emsdk';break}}}
if(-not$EmsdkRoot){throw 'Provide -EmsdkRoot for pinned Emscripten 3.1.56.'}
$env:EMSDK=[IO.Path]::GetFullPath($EmsdkRoot);$env:EMSDK_NODE=Join-Path $env:EMSDK 'node/18.20.3_64bit/bin/node.exe';$env:EMSDK_PYTHON=Join-Path $env:EMSDK 'python/3.9.2-nuget_64bit/python.exe';$env:PATH=(Join-Path $env:EMSDK 'upstream/emscripten')+';'+$env:PATH
$taskEmcc=& (Join-Path $env:EMSDK 'upstream/emscripten/emcc.bat') --version;if($LASTEXITCODE-ne0-or$taskEmcc[0]-notmatch '^emcc .* 3\.1\.56(?:\s|$)'){throw 'Emscripten version mismatch.'}
& $env:EMSDK_NODE (Join-Path $taskSdk 'tools/sdk.cjs') validate $taskProject;if($LASTEXITCODE-ne0){throw 'Browser SDK binding validation failed.'}
if(-not$OutputDirectory){$OutputDirectory=Join-Path (Split-Path $taskProject -Parent) ('.build/webgpu-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path -LiteralPath $taskOutput){throw 'Output already exists.'}
foreach($taskInputRoot in @($taskSdk,$taskProject)){if($taskOutput.Equals($taskInputRoot,[StringComparison]::OrdinalIgnoreCase)-or$taskOutput.StartsWith($taskInputRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or$taskInputRoot.StartsWith($taskOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Output must not overlap SDK or game inputs.'}}
for($taskAncestor=Split-Path $taskOutput -Parent;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if(Test-Path -LiteralPath $taskAncestor){if((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'Output cannot follow redirected ancestors.'}}}
$taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
$env:DOTNET_CLI_HOME=Join-Path (Split-Path $taskProject -Parent) '.build/dotnet-home';$env:NUGET_PACKAGES=Join-Path (Split-Path $taskProject -Parent) '.build/nuget';$env:MSBuildEnableWorkloadResolver='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCsproj=Join-Path $taskProject 'BrowserGame.csproj';$taskArgs=@('restore',$taskCsproj,'-p:RuntimeIdentifier=browser-wasm','-p:NuGetLockFilePath=packages.browser-nativeaot.lock.json','--configfile',(Join-Path $taskProject 'NuGet.Config'))
if(Test-Path -LiteralPath (Join-Path $taskProject 'packages.browser-nativeaot.lock.json')){$taskArgs+='--locked-mode'}
& $Dotnet @taskArgs *> (Join-Path $taskStage 'restore.log');if($LASTEXITCODE-ne0){throw ('Browser restore failed: '+$taskStage)}
& $Dotnet publish $taskCsproj -c Release -r browser-wasm --no-restore -p:NuGetLockFilePath=packages.browser-nativeaot.lock.json -o (Join-Path $taskStage 'runtime') *> (Join-Path $taskStage 'nativeaot.log');if($LASTEXITCODE-ne0){throw ('Browser native publish failed: '+$taskStage)}
& $env:EMSDK_NODE (Join-Path $taskSdk 'tools/sdk.cjs') assemble $taskProject (Join-Path $taskStage 'runtime') (Join-Path $taskStage 'site') *> (Join-Path $taskStage 'assemble.log');if($LASTEXITCODE-ne0){throw ('Browser site assembly failed: '+$taskStage)}
New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null;Move-Item -LiteralPath $taskStage -Destination $taskOutput
Write-Output ('Browser NativeAOT site: '+(Join-Path $taskOutput 'site'))
