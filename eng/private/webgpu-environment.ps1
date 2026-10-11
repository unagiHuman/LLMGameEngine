function Find-WebGpuTool([string]$Root,[string]$Relative,[string]$Explicit='') {
    if($Explicit){$taskTool=[IO.Path]::GetFullPath($Explicit);if(-not(Test-Path -LiteralPath $taskTool -PathType Leaf)){throw ('Tool missing: '+$taskTool)};return $taskTool}
    $taskDirectory=$Root
    while($taskDirectory){$taskTool=Join-Path $taskDirectory $Relative;if(Test-Path -LiteralPath $taskTool -PathType Leaf){return $taskTool};$taskDirectory=[IO.Path]::GetDirectoryName($taskDirectory)}
    throw ('WebGPU tool missing: '+$Relative+'. Run eng/engine.ps1 webgpu setup.')
}
function Set-WebGpuEnvironment([string]$Root,[string]$Dotnet='') {
    $taskHost=Find-WebGpuTool $Root '.tools/dotnet/dotnet.exe' $Dotnet
    $taskProfile=Get-Content -LiteralPath (Join-Path $Root 'eng/webgpu-toolchain.json') -Raw|ConvertFrom-Json
    $taskVersion=& $taskHost --version;if($LASTEXITCODE-ne0-or$taskVersion-cne$taskProfile.sdkVersion){throw 'WebGPU requires the fixed .NET SDK.'}
    $env:DOTNET_CLI_HOME=Join-Path $Root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $Root '.cache/nuget/packages';$env:NUGET_HTTP_CACHE_PATH=Join-Path $Root '.cache/nuget/http'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:MSBuildEnableWorkloadResolver='false'
    $env:EMSDK=Join-Path $Root '.tools/emsdk'
    if(-not(Test-Path -LiteralPath (Join-Path $env:EMSDK 'upstream/emscripten/emcc.bat'))){throw 'WebGPU Emscripten is missing. Run eng/engine.ps1 webgpu setup.'}
    $env:PATH=(Join-Path $env:EMSDK 'upstream/emscripten')+';'+$env:PATH
    $env:EMSDK_NODE=Join-Path $env:EMSDK 'node/18.20.3_64bit/bin/node.exe';$env:EMSDK_PYTHON=Join-Path $env:EMSDK 'python/3.9.2-nuget_64bit/python.exe'
    $taskEmccVersion=& (Join-Path $env:EMSDK 'upstream/emscripten/emcc.bat') --version
    if($LASTEXITCODE-ne0-or$taskEmccVersion[0]-notmatch ('^emcc .* '+[regex]::Escape($taskProfile.emscriptenVersion)+'(?:\s|$)')){throw 'WebGPU requires the pinned Emscripten version. Run webgpu setup.'}
    [xml]$taskBrowserProject=Get-Content -LiteralPath (Join-Path $Root 'src/Engine.Gameplay.Browser/Engine.Gameplay.Browser.csproj') -Raw
    if($taskBrowserProject.Project.PropertyGroup.LlvmCompilerVersion-cnotcontains$taskProfile.compilerVersion){throw 'WebGPU compiler package and toolchain profile disagree.'}
    return $taskHost
}
