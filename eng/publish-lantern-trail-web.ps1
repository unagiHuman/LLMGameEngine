#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$EmsdkRoot,[string]$Dotnet,[string]$PackageCache,[ValidateSet("lantern-trail","clockwork-crossing","river-spear")][string]$Game="lantern-trail")
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
. (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1')
Assert-EngineBuildDirectory $taskOutput $taskRoot -SkipSubtree
if(Test-Path -LiteralPath $taskOutput){throw 'Choose a new output directory.'}
$Dotnet=Find-WebGpuTool $taskRoot '.tools/dotnet/dotnet.exe' $Dotnet
$taskProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'webgpu-toolchain.json') -Raw|ConvertFrom-Json
if((& $Dotnet --version)-cne$taskProfile.sdkVersion){throw 'WebGPU .NET SDK version mismatch.'}
if(-not$EmsdkRoot){$EmsdkRoot=Join-Path $taskRoot '.tools/emsdk'}
$env:EMSDK=[IO.Path]::GetFullPath($EmsdkRoot)
$env:EMSDK_NODE=Join-Path $env:EMSDK 'node/18.20.3_64bit/bin/node.exe'
$env:EMSDK_PYTHON=Join-Path $env:EMSDK 'python/3.9.2-nuget_64bit/python.exe'
$env:PATH=(Join-Path $env:EMSDK 'upstream/emscripten')+';'+$env:PATH
$taskEmcc=& (Join-Path $env:EMSDK 'upstream/emscripten/emcc.bat') --version
if($LASTEXITCODE-ne0-or$taskEmcc[0]-notmatch ('^emcc .* '+[regex]::Escape($taskProfile.emscriptenVersion)+'(?:\s|$)')){throw 'Emscripten version mismatch.'}
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:MSBuildEnableWorkloadResolver='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
if($PackageCache){$env:NUGET_PACKAGES=[IO.Path]::GetFullPath($PackageCache)}elseif(-not$env:NUGET_PACKAGES){$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'}
[xml]$taskBrowserProject=Get-Content -LiteralPath (Join-Path $taskRoot 'src/Samples.LanternTrail.Browser/Samples.LanternTrail.Browser.csproj') -Raw
if($taskBrowserProject.Project.PropertyGroup.LlvmCompilerVersion-cnotcontains$taskProfile.compilerVersion){throw 'LLVM package profile mismatch.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
function Invoke-WebBuild([string]$Name,[string]$Executable,[string[]]$Arguments){
    & $Executable @Arguments 2>&1|Tee-Object -FilePath (Join-Path $taskOutput ($Name+'.log'))
    if($LASTEXITCODE-ne0){throw "$Name failed"}
}
Push-Location -LiteralPath $taskRoot
try{
    # Compile-input and tool/host/shader snapshot; no source tree is needed by the resulting site.
    $taskSources=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    $taskSourceDirs=@('Engine.Core','Engine.Contracts','Engine.Simulation','Engine.Rendering','Engine.Rendering.WebGpu','Engine.Rendering.WebGpu.Cook','Engine.Rendering.WebGpu.Tool','Samples.LanternTrail','Samples.LanternTrail.Browser','Samples.LanternTrail.WebBuild')
    foreach($taskDir in $taskSourceDirs){
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot ('src/'+$taskDir)) -Recurse -File|Where-Object{$_.FullName-notmatch'[/\\](bin|obj)[/\\]'}){
            $taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/')
            $taskSources.Add($taskRelative,(Get-FileHash -LiteralPath $taskFile.FullName).Hash.ToLowerInvariant())
        }
    }
    foreach($taskFile in @('Directory.Build.props','Directory.Build.targets','global.json','eng/publish-lantern-trail-web.ps1','eng/render-webgpu.ps1','eng/webgpu-toolchain.json','eng/verify-lantern-trail-wasm.cjs','eng/webgpu-sdk/common/CodeGameExports.cs')){
        if(Test-Path -LiteralPath $taskFile){$taskSources.Add($taskFile,(Get-FileHash -LiteralPath $taskFile).Hash.ToLowerInvariant())}
    }
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/shaders') -Recurse -File){$taskSources.Add([IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/'),(Get-FileHash -LiteralPath $taskFile.FullName).Hash.ToLowerInvariant())}
    $taskText=($taskSources.GetEnumerator()|ForEach-Object{$_.Key+':'+$_.Value})-join"`n"
    $taskHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskText)))
    [ordered]@{sourceHash=$taskHash;files=$taskSources}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'sources.json') -Encoding utf8NoBOM
    $taskProject='src/Samples.LanternTrail.Browser/Samples.LanternTrail.Browser.csproj'
    Invoke-WebBuild 'restore' $Dotnet @('restore',$taskProject,'-r','browser-wasm','-p:RuntimeIdentifier=browser-wasm','-p:NuGetLockFilePath=packages.webgpu-nativeaot.lock.json','--configfile','src/Samples.LanternTrail.Browser/NuGet.Config','--locked-mode')
    Invoke-WebBuild 'nativeaot' $Dotnet @('publish',$taskProject,'--no-restore','-c','Release','-r','browser-wasm','-p:NuGetLockFilePath=packages.webgpu-nativeaot.lock.json','-o',(Join-Path $taskOutput 'runtime'))
    Invoke-WebBuild 'tool' $Dotnet @('build','src/Samples.LanternTrail.WebBuild/Samples.LanternTrail.WebBuild.csproj','-c','Release','-p:NuGetLockFilePath=packages.webgpu-cook.lock.json','-p:RestoreLockedMode=true','-o',(Join-Path $taskOutput 'tool'))
    Invoke-WebBuild 'export' $Dotnet @((Join-Path $taskOutput 'tool/Samples.LanternTrail.WebBuild.dll'),(Join-Path $taskOutput 'export'),$taskHash,$Game)
    Invoke-WebBuild 'render' (Get-Process -Id $PID).Path @('-NoProfile','-File',(Join-Path $PSScriptRoot 'render-webgpu.ps1'),'publish','--target','webgpu','--plan',(Join-Path $taskOutput 'export/plan.json'),'--scene',(Join-Path $taskOutput 'export/scene.json'),'--output',(Join-Path $taskOutput 'site'))
    Copy-Item -Path (Join-Path $taskRoot 'src/Samples.LanternTrail.Browser/web/*') -Destination (Join-Path $taskOutput 'site')
    Copy-Item -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering.WebGpu/code-game-host.mjs') -Destination (Join-Path $taskOutput 'site')
    New-Item -ItemType Directory -Path (Join-Path $taskOutput 'site/runtime')|Out-Null
    foreach($taskFile in @('Samples.LanternTrail.Browser.js','Samples.LanternTrail.Browser.wasm')){Copy-Item -LiteralPath (Join-Path $taskOutput ('runtime/'+$taskFile)) -Destination (Join-Path $taskOutput ('site/runtime/'+$taskFile))}
    foreach($taskFile in @('coreclr.json','target-diagnostics.json')){Copy-Item -LiteralPath (Join-Path $taskOutput ('export/'+$taskFile)) -Destination (Join-Path $taskOutput ('site/'+$taskFile))}
    Copy-Item -LiteralPath (Join-Path $taskOutput 'sources.json') -Destination (Join-Path $taskOutput 'site/source-manifest.json')
    Invoke-WebBuild 'wasm-verify' $env:EMSDK_NODE @((Join-Path $PSScriptRoot 'verify-lantern-trail-wasm.cjs'),(Join-Path $taskOutput 'site/runtime'),(Join-Path $taskOutput 'site/coreclr.json'),(Join-Path $taskOutput 'nativeaot-wasm.json'))
    $taskFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskOutput 'site') -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath((Join-Path $taskOutput 'site'),$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
    [ordered]@{contract='lantern-trail-web-v1';sourceHash=$taskHash;runtime=$taskProfile.runtime;experimental=$true;disabledFeatures=@('directional-shadow','bloom','fxaa');files=$taskFiles}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskOutput 'site/distribution.manifest.json') -Encoding utf8NoBOM
    [ordered]@{sourceHash=$taskHash;site=(Join-Path $taskOutput 'site');files=$taskFiles.Count;bytes=($taskFiles|ForEach-Object{$_.bytes}|Measure-Object -Sum).Sum;toolchain=$taskProfile;browserVerified=$false}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'publish-receipt.json') -Encoding utf8NoBOM
    Write-Output ('Web site: '+(Join-Path $taskOutput 'site'))
}finally{Pop-Location}
