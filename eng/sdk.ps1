#Requires -Version 7.0
# Human entry point: eng/engine.ps1 sdk setup [--browser] | build [--browser] [--output <new-sdk-directory>]
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Show-SdkHelp {
    Write-Output @'
SDK setup and engine DLL build (Windows x64)
  pwsh -File eng/engine.ps1 sdk setup [--browser]
  pwsh -File eng/engine.ps1 sdk build [--browser] [--output <new-directory>]

setup prepares the locked .NET SDK, Shader compiler, the engine's libnode and dependency packages.
build compiles/reuses the Gravity/Physics/Scene/Scene-Window engine DLLs and exports a Windows SDK.
Add --browser to both for browser templates, Wasm and browser-surface presets (including SSGI and nature).
setup --browser also gets the pinned NativeAOT-LLVM compiler from Microsoft's dotnet-experimental feed.
Without --output, build reuses the last fully verified SDK when inputs match.
Use --output for a fresh directory. Treat exported SDK files as immutable.
The final line prints the SDK's absolute path. Existing SDKs are never replaced.
Game consumers use that SDK's new-game.ps1 and build-game.ps1.
NativeAOT games additionally need installed Visual Studio C++ tools.
'@
}
try {
    if($args.Count -eq 0 -or ($args.Count -eq 1 -and $args[0] -ceq '--help')){Show-SdkHelp;exit 0}
    $taskAction=[string]$args[0]
    if($taskAction -cnotin @('setup','build')){throw 'Use sdk setup or sdk build. See sdk --help.'}
    $taskExport=@{}
    if($taskAction -ceq 'build'){
        for($i=1;$i -lt $args.Count;$i++){
            if($args[$i] -ceq '--browser' -and !$taskExport.Browser){$taskExport.Browser=$true;continue}
            if($args[$i] -ceq '--output' -and !$taskExport.OutputDirectory -and
               ![string]::IsNullOrWhiteSpace($args[$i+1]) -and $args[$i+1] -notlike '--*'){
                $taskExport.OutputDirectory=[IO.Path]::GetFullPath([string]$args[++$i])
                continue
            }
            throw 'Use sdk build [--browser] [--output <new-directory>].'
        }
        & (Join-Path $PSScriptRoot 'export-binary-sdk.ps1') @taskExport
        exit 0
    }
    $taskBrowser=$args.Count -eq 2 -and $args[1] -ceq '--browser'
    if($args.Count -ne 1 -and !$taskBrowser){throw 'Use sdk setup [--browser].'}
    $taskPwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    foreach($taskBootstrap in @('bootstrap.ps1','bootstrap-shaders.ps1','libnode/fetch-libnode.ps1')){
        & $taskPwsh -NoProfile -File (Join-Path $PSScriptRoot $taskBootstrap)
        if($LASTEXITCODE -ne 0){throw ('SDK setup failed: '+$taskBootstrap)}
    }
    # Download the exact archives required by the binary exporter. This neutral
    # PackageDownload project restores tools/packages only; it has no game or
    # engine ProjectReference and does not compile any source project.
    $taskPackages=@{}
    foreach($taskLock in @('src/Samples.GravityGate/packages.development-coreclr.lock.json','src/Samples.GravityGate/packages.development-native.lock.json','src/Samples.PhysicsWalk/packages.development-coreclr.lock.json','src/Samples.PhysicsWalk/packages.development-native.lock.json','src/Engine.Gameplay.SdkGenerator/packages.lock.json','eng/WindowsSdk/packages.lock.json')){
        $taskData=Get-Content -LiteralPath (Join-Path $taskRoot $taskLock) -Raw | ConvertFrom-Json -AsHashtable
        foreach($taskTarget in $taskData.dependencies.Values){foreach($taskEntry in $taskTarget.GetEnumerator()){
            if($taskEntry.Value.type -ceq 'Project'){continue}
            $taskName=([string]$taskEntry.Key).ToLowerInvariant();$taskVersion=[string]$taskEntry.Value.resolved
            if($taskName -cnotmatch '^[a-z0-9_.-]{1,100}$' -or $taskVersion -cnotmatch '^[A-Za-z0-9.+-]+$'){throw 'Invalid fixed SDK dependency.'}
            if($taskPackages.ContainsKey($taskName) -and $taskPackages[$taskName] -cne $taskVersion){throw 'Conflicting fixed SDK dependency.'}
            $taskPackages[$taskName]=$taskVersion
        }}
    }
    $taskDownloads=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/framework-downloads.json') -Raw | ConvertFrom-Json
    if($taskDownloads.schemaVersion -ne 1 -or $taskDownloads.sdkVersion -cne '10.0.403' -or $taskDownloads.runtimeIdentifier -cne 'win-x64' -or @($taskDownloads.packages).Count -ne 4){throw 'Unsupported fixed SDK download manifest.'}
    foreach($taskPackage in $taskDownloads.packages){
        if($taskPackage.name -cnotmatch '^microsoft\.(netcore|windowsdesktop|aspnetcore)\.app\.runtime(\.nativeaot)?\.win-x64$' -or $taskPackage.version -cne '10.0.14' -or $taskPackages.ContainsKey($taskPackage.name)){throw 'Invalid or duplicate framework package.'}
        $taskPackages[$taskPackage.name]=$taskPackage.version
    }
    # Precompiles the development DLLs (private/export-development-readytorun.ps1). Without it the export falls back to IL.
    $taskPackages['microsoft.netcore.app.crossgen2.win-x64']=[string]$taskDownloads.packages[0].version
    # The Wasm compiler is not on nuget.org. Only these packages may come from the experimental feed;
    # the exporter checks their contentHash against the same lock.
    $taskLlvm=@{}
    if($taskBrowser){
        $taskData=Get-Content -LiteralPath (Join-Path $taskRoot 'examples/BrowserHostStarter/packages.host-Wasm.lock.json') -Raw | ConvertFrom-Json -AsHashtable
        foreach($taskTarget in $taskData.dependencies.Values){foreach($taskEntry in $taskTarget.GetEnumerator()){
            if($taskEntry.Key -match '\.ilcompiler\.llvm$'){$taskLlvm[([string]$taskEntry.Key).ToLowerInvariant()]=[string]$taskEntry.Value.resolved}
        }}
        if($taskLlvm.Count -ne 3){throw 'Unexpected NativeAOT-LLVM package lock.'}
    }
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskPrepare=Join-Path $taskRoot ('.cache/sdk-setup/'+[Guid]::NewGuid().ToString('N'))
    Assert-EngineBuildDirectory $taskPrepare $taskRoot -SkipSubtree
    $null=[IO.Directory]::CreateDirectory($taskPrepare)
    $taskUtf8=[Text.UTF8Encoding]::new($false)
    foreach($taskAnchor in @('Directory.Build.props','Directory.Build.targets')){[IO.File]::WriteAllText((Join-Path $taskPrepare $taskAnchor),'<Project />',$taskUtf8)}
    function Write-SdkDownloadProject([string]$Name,[hashtable]$Packages){
        $taskItems=($Packages.GetEnumerator() | Sort-Object Key | ForEach-Object {'<PackageDownload Include="'+$_.Key+'" Version="['+$_.Value+']" />'}) -join "`n"
        $taskDirectory=Join-Path $taskPrepare $Name;$null=[IO.Directory]::CreateDirectory($taskDirectory)
        $taskProject=Join-Path $taskDirectory "$Name.csproj"
        [IO.File]::WriteAllText($taskProject,('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup>'+$taskItems+'</ItemGroup></Project>'),$taskUtf8)
        return $taskProject
    }
    $taskRestores=@(,@((Write-SdkDownloadProject 'SdkDependencies' $taskPackages),'NuGet.Config'))
    if($taskLlvm.Count){$taskRestores+=,@((Write-SdkDownloadProject 'WasmCompiler' $taskLlvm),'src/Engine.Gameplay.Browser/NuGet.Config')}
    $taskEnvironment=@{}
    try {
        foreach($taskName in @('DOTNET_CLI_HOME','NUGET_PACKAGES','NUGET_HTTP_CACHE_PATH','NUGET_SCRATCH','NUGET_PLUGINS_CACHE_PATH')){$taskEnvironment[$taskName]=[Environment]::GetEnvironmentVariable($taskName,'Process')}
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
        $env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
        foreach($taskRestore in $taskRestores){
            & (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') restore $taskRestore[0] --configfile (Join-Path $taskRoot $taskRestore[1])
            if($LASTEXITCODE -ne 0){throw 'Fixed SDK package preparation failed. Existing SDK exports remain available.'}
        }
    } finally {foreach($taskName in $taskEnvironment.Keys){[Environment]::SetEnvironmentVariable($taskName,$taskEnvironment[$taskName],'Process')}}
    Write-Output ('SDK prerequisites ready: '+$taskRoot)
    exit 0
} catch {[Console]::Error.WriteLine($_.Exception.Message);exit 1}
