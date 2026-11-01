function Get-WebGpuShaderToolchain([string]$Root) {
    $taskLock=Get-Content -LiteralPath (Join-Path $Root 'eng/shader-toolchain.json') -Raw|ConvertFrom-Json
    if([Runtime.InteropServices.RuntimeInformation]::OSArchitecture-ne[Runtime.InteropServices.Architecture]::X64){throw 'The fixed Slang distributions support x64 build hosts.'}
    if($IsWindows){
        return [pscustomobject]@{version=$taskLock.version;host=$taskLock.host;archive=$taskLock.archive;downloadUrl=$taskLock.downloadUrl;sha256=$taskLock.sha256;installDirectory=('.tools/slang-'+$taskLock.version);compiler='bin/slangc.exe'}
    }
    if($IsLinux-and$taskLock.hosts.'linux-x86_64'){
        $taskLinux=$taskLock.hosts.'linux-x86_64'
        return [pscustomobject]@{version=$taskLock.version;host='linux-x86_64';archive=$taskLinux.archive;downloadUrl=$taskLinux.downloadUrl;sha256=$taskLinux.sha256;installDirectory=$taskLinux.installDirectory;compiler=$taskLinux.compiler}
    }
    throw 'A fixed Slang distribution is not configured for this build host.'
}
function Confirm-WebGpuDotnet([string]$Root,[string]$Tool) {
    $taskExpected=(Get-Content -LiteralPath (Join-Path $Root 'global.json') -Raw|ConvertFrom-Json).sdk.version
    Push-Location -LiteralPath $Root
    try{
        $taskVersion=@(& $Tool --version 2>&1)
        if($LASTEXITCODE-ne0-or($taskVersion-join "`n")-cne$taskExpected){throw ('WebGPU requires the fixed .NET SDK '+$taskExpected+'.')}
    }finally{Pop-Location}
    return $Tool
}
function Confirm-WebGpuSlang([string]$Root,[string]$Tool) {
    $taskExpected=(Get-WebGpuShaderToolchain $Root).version
    $taskVersion=@(& $Tool -version 2>&1)
    if($LASTEXITCODE-ne0-or($taskVersion-join "`n")-notmatch[regex]::Escape($taskExpected)){throw ('WebGPU requires Slang '+$taskExpected+'.')}
    return $Tool
}
function Find-WebGpuTool([string]$Root,[string]$Relative,[string]$Explicit='') {
    $taskName=[IO.Path]::GetFileName($Relative)
    $taskDotnet=$taskName-in@('dotnet','dotnet.exe')
    $taskSlang=$taskName-in@('slangc','slangc.exe')
    $taskExecutable=if($IsWindows){$taskName}else{$taskName-replace'\.exe$',''}
    if($taskSlang){$taskProfile=Get-WebGpuShaderToolchain $Root;$Relative=Join-Path $taskProfile.installDirectory $taskProfile.compiler}
    elseif(-not$IsWindows){$Relative=$Relative-replace'\.exe$',''}
    if(-not$Explicit){
        if($taskDotnet-and$env:DOTNET_ROOT){$Explicit=Join-Path $env:DOTNET_ROOT $taskExecutable}
        elseif($taskSlang-and$env:SLANGC){$Explicit=$env:SLANGC}
        elseif($taskSlang-and$env:SLANG_ROOT){$Explicit=Join-Path $env:SLANG_ROOT $taskProfile.compiler}
    }
    if($Explicit){
        $taskTool=[IO.Path]::GetFullPath($Explicit)
        if(-not(Test-Path -LiteralPath $taskTool -PathType Leaf)){throw ('Tool missing: '+$taskTool)}
        if($taskDotnet){return Confirm-WebGpuDotnet $Root $taskTool}
        if($taskSlang){return Confirm-WebGpuSlang $Root $taskTool}
        return $taskTool
    }
    for($taskDirectory=$Root;$taskDirectory;$taskDirectory=[IO.Path]::GetDirectoryName($taskDirectory)){
        $taskTool=Join-Path $taskDirectory $Relative
        if(Test-Path -LiteralPath $taskTool -PathType Leaf){if($taskDotnet){return Confirm-WebGpuDotnet $Root $taskTool};if($taskSlang){return Confirm-WebGpuSlang $Root $taskTool};return $taskTool}
    }
    $taskCommand=Get-Command $taskExecutable -CommandType Application -ErrorAction SilentlyContinue|Select-Object -First 1
    if($taskCommand){if($taskDotnet){return Confirm-WebGpuDotnet $Root $taskCommand.Source};if($taskSlang){return Confirm-WebGpuSlang $Root $taskCommand.Source};return $taskCommand.Source}
    throw ('WebGPU tool missing: '+$Relative+'. Prepare the fixed build-host tools.')
}
function Set-WebGpuBuildHostEnvironment([string]$Root) {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    if(-not$env:DOTNET_CLI_HOME){$env:DOTNET_CLI_HOME=Join-Path $Root '.cache/dotnet-home'}
    if(-not$env:NUGET_PACKAGES){$env:NUGET_PACKAGES=Join-Path $Root '.cache/nuget/packages'}
    $env:MSBuildEnableWorkloadResolver='false';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
}
function Get-WebGpuPortableBuildArguments([string]$Root,[string]$Project) {
    if(-not$IsLinux){return @('-p:NuGetLockFilePath=packages.webgpu-cook.lock.json','-p:RestoreLockedMode=true')}
    $taskDirectory=Join-Path $Root '.cache/webgpu-tools'
    $taskLocks=Join-Path $taskDirectory 'locks'
    [IO.Directory]::CreateDirectory($taskLocks)|Out-Null
    $taskTargets=Join-Path $taskDirectory 'linux-locks.targets'
    $taskRepositoryTargets=[Security.SecurityElement]::Escape((Join-Path $Root 'Directory.Build.targets'))
    $taskLockPath=[Security.SecurityElement]::Escape((Join-Path $taskLocks '$(MSBuildProjectName).lock.json'))
    $taskXml="<Project><Import Project=`"$taskRepositoryTargets`" Condition=`"Exists('$taskRepositoryTargets')`" /><PropertyGroup><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><NuGetLockFilePath>$taskLockPath</NuGetLockFilePath></PropertyGroup></Project>`n"
    if(-not(Test-Path -LiteralPath $taskTargets)-or[IO.File]::ReadAllText($taskTargets)-cne$taskXml){[IO.File]::WriteAllText($taskTargets,$taskXml,[Text.UTF8Encoding]::new($false))}
    $taskProjectName=[IO.Path]::GetFileNameWithoutExtension($Project)
    $taskLocked=(Test-Path -LiteralPath (Join-Path $taskLocks ($taskProjectName+'.lock.json'))).ToString().ToLowerInvariant()
    return @(('-p:DirectoryBuildTargetsPath='+$taskTargets),('-p:RestoreLockedMode='+$taskLocked))
}
function Set-WebGpuEmscriptenEnvironment([string]$Root,[string]$EmsdkRoot='') {
    $taskProfilePath=Join-Path $Root 'eng/webgpu-toolchain.json';if(-not(Test-Path -LiteralPath $taskProfilePath)){$taskProfilePath=Join-Path $Root 'webgpu-toolchain.json'}
    $taskProfile=Get-Content -LiteralPath $taskProfilePath -Raw|ConvertFrom-Json
    if(-not$EmsdkRoot){for($taskParent=$Root;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){$taskCandidate=Join-Path $taskParent '.tools/emsdk';if(Test-Path -LiteralPath (Join-Path $taskCandidate 'upstream/emscripten')){$EmsdkRoot=$taskCandidate;break}}}
    if(-not$EmsdkRoot){throw 'Provide -EmsdkRoot for pinned Emscripten 3.1.56, or run webgpu setup.'}
    if([Runtime.InteropServices.RuntimeInformation]::OSArchitecture-ne[Runtime.InteropServices.Architecture]::X64-or(-not$IsWindows-and-not$IsLinux)){throw 'Pinned Browser build hosts are Windows x64 and Linux x64.'}
    $env:EMSDK=[IO.Path]::GetFullPath($EmsdkRoot)
    $taskEmcc=Join-Path $env:EMSDK ('upstream/emscripten/'+$(if($IsWindows){'emcc.bat'}else{'emcc'}))
    $env:EMSDK_NODE=Join-Path $env:EMSDK ('node/18.20.3_64bit/bin/'+$(if($IsWindows){'node.exe'}else{'node'}))
    $env:EMSDK_PYTHON=if($IsWindows){Join-Path $env:EMSDK 'python/3.9.2-nuget_64bit/python.exe'}else{(Get-Command python3 -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source}
    foreach($taskTool in @($taskEmcc,$env:EMSDK_NODE,$env:EMSDK_PYTHON)){if(-not(Test-Path -LiteralPath $taskTool -PathType Leaf)){throw ('Pinned Emscripten tool missing: '+$taskTool)}}
    $env:PATH=(Join-Path $env:EMSDK 'upstream/emscripten')+[IO.Path]::PathSeparator+$env:PATH
    $taskEmccVersion=@(& $taskEmcc --version)
    if($LASTEXITCODE-ne0-or$taskEmccVersion[0]-notmatch('^emcc .* '+[regex]::Escape($taskProfile.emscriptenVersion)+'(?:\s|$)')){throw 'Pinned Emscripten version mismatch.'}
}
function Set-WebGpuEnvironment([string]$Root,[string]$Dotnet='', [string]$EmsdkRoot='') {
    $taskHost=Find-WebGpuTool $Root '.tools/dotnet/dotnet.exe' $Dotnet
    $taskProfile=Get-Content -LiteralPath (Join-Path $Root 'eng/webgpu-toolchain.json') -Raw|ConvertFrom-Json
    $taskVersion=& $taskHost --version;if($LASTEXITCODE-ne0-or$taskVersion-cne$taskProfile.sdkVersion){throw 'WebGPU requires the fixed .NET SDK.'}
    $env:DOTNET_CLI_HOME=Join-Path $Root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $Root '.cache/nuget/packages';$env:NUGET_HTTP_CACHE_PATH=Join-Path $Root '.cache/nuget/http'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:MSBuildEnableWorkloadResolver='false'
    Set-WebGpuEmscriptenEnvironment $Root $EmsdkRoot
    [xml]$taskBrowserProject=Get-Content -LiteralPath (Join-Path $Root 'src/Engine.Gameplay.Browser/Engine.Gameplay.Browser.csproj') -Raw
    if($taskBrowserProject.Project.PropertyGroup.LlvmCompilerVersion-cnotcontains$taskProfile.compilerVersion){throw 'WebGPU compiler package and toolchain profile disagree.'}
    return $taskHost
}
