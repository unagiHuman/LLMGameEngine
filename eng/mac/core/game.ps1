. "$PSScriptRoot/plugins.ps1"

function New-CoreGame($Sdk,$Name,$Game) {
    if ($Name -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z') { throw "SDK_GAME_NAME: $Name" }
    if (Test-Path -LiteralPath $Game) { throw "SDK_GAME_EXISTS: $Game" }
    $temp = "$Game.$([guid]::NewGuid().ToString('N'))"
    $relative = [IO.Path]::GetRelativePath($Game,$Sdk).Replace('\','/')
    if ([IO.Path]::IsPathRooted($relative) -or $relative -match '[;,%*?\[\]$]') { throw "SDK_GAME_PATH: $relative" }
    $xml = [Security.SecurityElement]::Escape($relative)
    $template = "$Sdk/template"
    $catalog = Get-ModuleCatalog $Sdk -MacCore
    try {
        [void][IO.Directory]::CreateDirectory("$temp/src")
        foreach ($file in 'index.js','index.html') { [IO.File]::Copy("$template/src/$file","$temp/src/$file") }
        [IO.File]::Copy("$Sdk/global.json","$temp/global.json")
        foreach ($ext in 'props','targets') { [IO.File]::WriteAllText("$temp/Directory.Build.$ext",'<Project/>') }
        $project = [IO.File]::ReadAllText("$template/Game.csproj").Replace('__SDK__',$xml)
        [IO.File]::WriteAllText("$temp/$Name.csproj",$project)
        $program = [IO.File]::ReadAllText("$template/Program.cs.template").Replace('JsThreeGame',$Name)
        [IO.File]::WriteAllText("$temp/Program.cs",$program)
        [IO.File]::WriteAllText("$temp/NuGet.Config",'<configuration><packageSources><clear/><add key="core" value="'+$xml+'/packages"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>')
        $lock = 'packages.binary-coreclr.osx-arm64.lock.json'
        [IO.File]::Copy("$template/$lock","$temp/$lock")
        $null = Get-GameModules $temp $catalog -Create
        $fixed = [ordered]@{}
        foreach ($file in "$Name.csproj",'Program.cs','Directory.Build.props','Directory.Build.targets','global.json','NuGet.Config',$lock) {
            $fixed[$file] = Get-Sha "$temp/$file"
        }
        Save-Json "$temp/game-sdk-manifest.json" ([ordered]@{
            gameName=$Name;profile='js-three-v1';runtimeIdentifier='osx-arm64';files=$fixed
            binarySdk=@{id=$catalog.id;sdkRoot=$relative;binarySdkJsonSha256=$catalog.manifest;components=@('macos-arm64')}
        })
        [IO.File]::Copy("$template/README.md","$temp/README.md")
        [IO.File]::Copy("$template/AGENTS.md","$temp/AGENTS.md")
        [IO.File]::WriteAllText("$temp/CLAUDE.md","@AGENTS.md`n")
        [IO.Directory]::Move($temp,$Game)
    } finally { if ([IO.Directory]::Exists($temp)) { [IO.Directory]::Delete($temp,$true) } }
}
function Assert-CoreGame($Game,$Sdk,$Manifest,[switch]$SelectionOnly) {
    $binding = $Manifest.binarySdk
    $name = $Manifest.gameName
    if ($name -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z' -or $Manifest.profile -cne 'js-three-v1' -or
        $Manifest.runtimeIdentifier -cne 'osx-arm64' -or ($binding.components -join ',') -cne 'macos-arm64' -or
        $binding.sdkRoot -cne [IO.Path]::GetRelativePath($Game,$Sdk).Replace('\','/') -or
        $binding.binarySdkJsonSha256 -cne (Get-Sha "$Sdk/binary-sdk.json")) { throw 'SDK_GAME_BINDING: restore the pinned Mac SDK and game location.' }
    $lock = 'packages.binary-coreclr.osx-arm64.lock.json'
    foreach ($file in "$name.csproj",'Program.cs','Directory.Build.props','Directory.Build.targets','global.json','NuGet.Config',$lock) {
        Assert-Plain "$Game/$file"
        if ((Get-Sha "$Game/$file") -cne $Manifest.files[$file]) { throw "SDK_GAME_FILE: $file" }
    }
    if ($Manifest.files[$lock] -cne (Get-Sha "$Sdk/template/$lock")) { throw 'SDK_GAME_LOCK' }
    $catalog = Get-ModuleCatalog $Sdk -MacCore
    $modules = Get-GameModules $Game $catalog
    if (!$modules -or $binding.id -cne $catalog.id -or ($modules.targets.Keys -join ',') -cne 'osx-arm64-dev,macos-arm64') { throw 'SDK_MODULE_LOCK' }
    if ($SelectionOnly) { return $modules }
    Assert-GameModules $Game $catalog $modules 'osx-arm64-dev'
}
function Test-TypeScript($Game) {
    $null -ne (Get-ChildItem -LiteralPath "$Game/src" -File -Recurse -Include '*.ts','*.mts' | Where-Object Name -CNotMatch '\.(d|compute)\.ts$' | Select-Object -First 1)
}
function Build-CoreGame($Game,$Sdk,$Manifest,$Dotnet,$Output,[switch]$Types) {
    $modules = Assert-CoreGame $Game $Sdk $Manifest -SelectionOnly
    $catalog = Get-ModuleCatalog $Sdk -MacCore
    Assert-GameModules $Game $catalog $modules 'osx-arm64-dev'
    $name = $Manifest.gameName
    $key = Get-ModuleDigest "osx-arm64-dev/libnode/shaderc/$($Manifest.binarySdk.binarySdkJsonSha256)"
    $env:NUGET_PACKAGES = "$Game/.cache/$($key.Substring(0,16))"
    Push-Location -LiteralPath $Game
    try {
        $flags = @('-p:NuGetAudit=false','-p:UseSharedCompilation=false','-p:DisableImplicitNuGetFallbackFolder=true',
            '-p:RestoreFallbackFolders=','-m:1','-nr:false','-nologo','-v:q')
        & $Dotnet restore "$name.csproj" --locked-mode --force --no-http-cache --configfile NuGet.Config @flags | Out-Host
        if ($LASTEXITCODE) { throw 'SDK_RESTORE: locked osx-arm64 restore failed' }
        $assets = Read-Record "$Game/obj/project.assets.json"
        if ($assets.project.restore.sources.Count -ne 1 -or
            !($assets.project.restore.sources.Contains([IO.Path]::GetFullPath("$Sdk/packages"))) -or
            $assets.libraries.Values.type -contains 'project' -or $assets.packageFolders.Count -ne 1 -or
            [IO.Path]::TrimEndingDirectorySeparator([string]@($assets.packageFolders.Keys)[0]) -ne [IO.Path]::GetFullPath($env:NUGET_PACKAGES)) {
            throw 'SDK_GAME_SOURCE: expected only binary dependencies in the game cache'
        }
        if ($modules.resolved.Contains('physics')) { $flags += '-p:EnginePhysics=true' }
        & $Dotnet build "$name.csproj" -c Release --no-restore -o $Output @flags | Out-Host
        if ($LASTEXITCODE) { throw 'SDK_BUILD' }
        Copy-GameModules $Game $Sdk $Output $catalog $modules
        foreach ($path in $catalog.addons.physics.files -clike '*.dll') {
            $dll = "$Output/$([IO.Path]::GetFileName($path))"
            if ($modules.resolved.Contains('physics')) {
                if ((Get-Sha $dll) -cne $catalog.files[$path].sha256) { throw "SDK_BUILD_DLL: $path" }
            } elseif ([IO.File]::Exists($dll)) { throw "SDK_BUILD_EXTRA: $path" }
        }
        foreach ($file in "$name.dll",'js/engine/import.cjs','node_modules/three/package.json','libnode.dylib',
            'libshaderc_shared.dylib','libMoltenVK.dylib','shaders/material-default/package.json','src/index.html') {
            if (![IO.File]::Exists("$Output/$file")) { throw "SDK_BUILD_MISSING: $file" }
        }
        foreach ($dll in [IO.Directory]::GetFiles("$Sdk/lib",'*.dll')) {
            if ((Get-Sha $dll) -cne (Get-Sha "$Output/$([IO.Path]::GetFileName($dll))")) { throw "SDK_BUILD_DLL: $dll" }
        }
        if ($IsMacOS) {
            & $Dotnet "$Output/$name.dll" --validate-material
            if ($LASTEXITCODE) { throw 'SDK_SHADER: material-default validation failed' }
        }
        if ($IsMacOS) { Add-DevPlugins $Game $Output $Dotnet }
        if ($IsMacOS -and (Test-TypeScript $Game)) {
            $words = @('--typescript',$Game,'--typescript-tools',"$Sdk/tools/typescript") + @(if ($Types) { '--typescript-check' })
            & $Dotnet "$Output/$name.dll" @words 2>&1 | Out-Host
            if ($LASTEXITCODE) { throw $(if ($Types) { 'JS_TYPES_FAILED: see the lines above.' } else { 'JS_TYPESCRIPT_FAILED: see the lines above.' }) }
        }
    } finally { Pop-Location }
}
