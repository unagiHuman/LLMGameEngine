# NativeAOT 10 hands its static libraries to clang without quotes, so a space in
# this path breaks the link. Games may live anywhere: build away from them.
function New-NativeWork {
    $name = "llmgameengine-release-$([guid]::NewGuid().ToString('N'))"
    foreach ($base in [IO.Path]::GetTempPath(),'/private/tmp') {
        $path = [IO.Path]::TrimEndingDirectorySeparator($base)
        if ($IsMacOS) { $path = & /bin/sh -c 'cd -P "$1" && pwd' sh $path }
        if ($path -cmatch '\A[A-Za-z0-9_./:\\~+-]+\z') {
            [void][IO.Directory]::CreateDirectory("$path/$name")
            return "$path/$name"
        }
    }
    throw 'ENGINE_RELEASE_WORK: set TMPDIR to a folder without spaces'
}
# The project is fixed by the product archive. No game-provided build targets.
function New-NativeProject($Work,$Sdk,$Tools) {
    [void][IO.Directory]::CreateDirectory($Work)
    foreach ($ext in 'props','targets') { [IO.File]::WriteAllText("$Work/Directory.Build.$ext",'<Project/>') }
    [IO.File]::Copy("$Sdk/global.json","$Work/global.json")
    foreach ($file in 'Program.cs','packages.binary-nativeaot.osx-arm64.lock.json','Product.csproj') {
        [IO.File]::Copy("$Tools/$file","$Work/$file")
    }
    $core = [Security.SecurityElement]::Escape("$Sdk/packages")
    $product = [Security.SecurityElement]::Escape("$Tools/packages")
    [IO.File]::WriteAllText("$Work/NuGet.Config",'<configuration><packageSources><clear/><add key="core" value="'+$core+'"/><add key="product" value="'+$product+'"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>')
}
function Restore-NativeProject($Work,$Sdk,$Tools,$Dotnet,$Flags) {
    $lock = 'packages.binary-nativeaot.osx-arm64.lock.json'
    $before = Get-Sha "$Tools/$lock"
    if ((Get-Sha "$Work/$lock") -cne $before) { throw 'SDK_PRODUCT_LOCK' }
    $env:NUGET_PACKAGES = [IO.Path]::GetFullPath("$Work/cache")
    & $Dotnet restore Product.csproj --locked-mode --force --no-http-cache --configfile NuGet.Config @Flags | Out-Host
    if ($LASTEXITCODE -or (Get-Sha "$Work/$lock") -cne $before) { throw 'SDK_PRODUCT_RESTORE: locked osx-arm64 NativeAOT restore failed' }
    $assets = Read-Record "$Work/obj/project.assets.json"
    $sources = $assets.project.restore.sources
    if ($sources.Count -ne 2 -or !$sources.Contains([IO.Path]::GetFullPath("$Sdk/packages")) -or !$sources.Contains([IO.Path]::GetFullPath("$Tools/packages")) -or
        $assets.libraries.Values.type -contains 'project' -or $assets.packageFolders.Count -ne 1 -or
        [IO.Path]::TrimEndingDirectorySeparator([string]@($assets.packageFolders.Keys)[0]) -ne $env:NUGET_PACKAGES) {
        throw 'SDK_PRODUCT_FEED: expected only the two local feeds and a fresh cache'
    }
}
function Build-NativePlayer($Work,$Sdk,$Tools,$Dotnet,$Modules,$MinimumOS) {
    New-NativeProject $Work $Sdk $Tools
    Push-Location -LiteralPath $Work
    try {
        $env:MACOSX_DEPLOYMENT_TARGET = $MinimumOS
        $flags = @('-p:NuGetAudit=false','-p:UseSharedCompilation=false','-p:DisableImplicitNuGetFallbackFolder=true',
            '-p:RestoreFallbackFolders=','-m:1','-nr:false','-nologo','-v:minimal','-p:Configuration=Release',
            "-p:EngineSdk=$Sdk","-p:MacOSXDeploymentTarget=$MinimumOS")
        if ($Modules.resolved.Contains('physics')) { $flags += '-p:EnginePhysics=true' }
        Restore-NativeProject $Work $Sdk $Tools $Dotnet $flags
        & $Dotnet publish Product.csproj --no-restore -o "$Work/native" @flags | Out-Host
        if ($LASTEXITCODE) { throw 'ENGINE_RELEASE_BUILD_FAILED: see the compiler or linker lines above.' }
    } finally { Pop-Location }
}
