#Requires -Version 7.0
[CmdletBinding()]param()
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'webgpu-toolchain.json') -Raw|ConvertFrom-Json
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
try{$null=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe'}catch{if(-not$IsWindows){throw 'Prepare .NET SDK 10.0.401 for Linux and set DOTNET_ROOT before webgpu setup.'};& (Join-Path $PSScriptRoot 'bootstrap.ps1');if($LASTEXITCODE-ne0){throw 'Fixed SDK setup failed.'}}
$taskSdk=Join-Path $taskRoot '.tools/emsdk';$taskDownloads=Join-Path $taskRoot '.tools/downloads';New-Item -ItemType Directory -Path $taskDownloads -Force|Out-Null
if(-not(Test-Path -LiteralPath (Join-Path $taskSdk 'emsdk.bat'))){
    $taskArchive=Join-Path $taskDownloads ('emsdk-'+$taskProfile.emsdkCommit+'.zip')
    if(-not(Test-Path -LiteralPath $taskArchive)){Invoke-WebRequest -Uri ('https://github.com/emscripten-core/emsdk/archive/'+$taskProfile.emsdkCommit+'.zip') -OutFile $taskArchive}
    if((Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash-ine$taskProfile.emsdkArchiveSha256){throw 'Emsdk archive identity mismatch.'}
    $taskExtract=Join-Path $taskDownloads ('emsdk-extract-'+[guid]::NewGuid().ToString('N'));Expand-Archive -LiteralPath $taskArchive -DestinationPath $taskExtract
    Move-Item -LiteralPath (Join-Path $taskExtract ('emsdk-'+$taskProfile.emsdkCommit)) -Destination $taskSdk
}
$taskEmsdkTool=Join-Path $taskSdk $(if($IsWindows){'emsdk.bat'}else{'emsdk.py'})
if($IsWindows){& $taskEmsdkTool install $taskProfile.emscriptenVersion}else{& python3 $taskEmsdkTool install $taskProfile.emscriptenVersion};if($LASTEXITCODE-ne0){throw 'Emscripten install failed.'}
if($IsWindows){& $taskEmsdkTool activate $taskProfile.emscriptenVersion *> (Join-Path $taskDownloads 'emscripten-activate.log')}else{& python3 $taskEmsdkTool activate $taskProfile.emscriptenVersion *> (Join-Path $taskDownloads 'emscripten-activate.log')};if($LASTEXITCODE-ne0){throw 'Emscripten activation failed.'}
try{$null=Find-WebGpuTool $taskRoot '.tools/slang-2026.19/bin/slangc.exe'}catch{& (Join-Path $PSScriptRoot 'bootstrap-shaders.ps1');if($LASTEXITCODE-ne0){throw 'Slang setup failed.'}}
$null=Set-WebGpuEnvironment $taskRoot
Write-Output ('WebGPU .NET/Slang/Emscripten tools ready: '+$taskRoot+'; pinned NativeAOT-LLVM packages are restored during build.')
