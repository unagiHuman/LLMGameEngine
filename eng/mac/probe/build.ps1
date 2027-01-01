$scene = @('Engine.Assets','Engine.Contracts','Engine.Core','Engine.Gameplay.Scene','Engine.Gameplay',
    'Engine.Physics.Session','Engine.Physics','Engine.Platform.Windows','Engine.Rendering.Vulkan','Engine.Rendering','Engine.Simulation')
$js = @('Engine.Rendering.WebGL2','Engine.Js','Engine.Js.Ecs','Engine.Js.Game')
$factory = "$out/factory"
$candidate = "$out/candidate"
$test = "$out/test"
$common = @('-p:RuntimeIdentifier=osx-arm64','-p:Configuration=Release','-p:NuGetAudit=false','-p:UseSharedCompilation=false',
    '-p:DisableImplicitNuGetFallbackFolder=true','-p:RestoreFallbackFolders=','-m:1','-nr:false','-nologo','-v:minimal')

function Copy-Inputs($From,$To) {
    New-Folder $To
    foreach ($item in Get-ChildItem -LiteralPath $From) {
        if ($item.Name -in 'bin','obj','.cache' -or $item.Name -like 'packages*.lock.json') { continue }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked input: $($item.FullName)" }
        if ($item.PSIsContainer) { Copy-Inputs $item.FullName "$To/$($item.Name)" }
        else { [IO.File]::Copy($item.FullName,"$To/$($item.Name)") }
    }
}

function New-Factory {
    New-Folder "$factory/src/Scene"
    foreach ($p in $scene + $js) { Copy-Inputs "$repo/src/$p" "$factory/src/$p" }
    foreach ($path in 'assets/shaders/pipeline','third_party/amd-fidelityfx-fsr2-2.2.1/shaders') {
        Copy-Inputs "$repo/$path" "$factory/$path"
    }
    foreach ($file in 'Directory.Build.props','Directory.Build.targets','global.json') {
        Copy-Item -LiteralPath "$repo/$file" -Destination $factory
    }
    Copy-Item -LiteralPath "$PSScriptRoot/Scene.csproj" -Destination "$factory/src/Scene"
    New-Folder "$candidate/lib"
}

function Get-Locks($Projects,$LockName) {
    $hashes = [ordered]@{}
    foreach ($dir in $Projects) {
        $lock = "$dir/$LockName"
        if (![IO.File]::Exists($lock)) { throw "Missing expected lock: $lock" }
        $data = Get-Content -Raw -LiteralPath $lock | ConvertFrom-Json -AsHashtable
        if (!$data.dependencies.Contains('net10.0/osx-arm64')) { throw "Wrong lock target: $lock" }
        $hashes[[IO.Path]::GetFileName($dir)] = Get-Digest $lock
    }
    return $hashes
}

# Stage 0 discovers then checks locks. The SDK supplies locks and runs only
# the locked pass. Every pass uses its own global
# packages folder, no HTTP cache and an explicit, single-source configuration.
function Invoke-RestorePair($Kind,$Project,$Projects,$Feed,$Properties,$LockedFrom) {
    $lockName = "packages.$Kind.osx-arm64.lock.json"
    $settings = $common + $Properties + @("-p:NuGetLockFilePath=$lockName")
    $work = Split-Path $Project
    $config = "$work/NuGet.Config"
    $xml = [Security.SecurityElement]::Escape($Feed)
    [IO.File]::WriteAllText($config, '<configuration><packageSources><clear/><add key="verified" value="'+$xml+'"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>')
    $passes = 'initial','locked'
    if ($LockedFrom) {
        $passes = @('locked')
        foreach ($dir in $Projects) {
            $id = [IO.Path]::GetFileName($dir)
            [IO.File]::Copy("$LockedFrom/$id.$lockName","$dir/$lockName")
        }
    }
    foreach ($pass in $passes) {
        $cache = "$out/cache/$Kind-$pass"
        if (Test-Path -LiteralPath $cache) { throw "Not an empty cache: $cache" }
        $env:NUGET_PACKAGES = $cache
        $flags = @('--force-evaluate')
        if ($pass -eq 'locked') {
            $before = Get-Locks $Projects $lockName
            $stage.sourceLockDiff = [ordered]@{}
            foreach ($dir in $Projects) {
                $id = [IO.Path]::GetFileName($dir)
                Copy-Item -LiteralPath "$dir/$lockName" -Destination "$out/locks/$id.$lockName"
                if ($id -notin ($scene + $js)) { continue }
                $old = Get-Content -LiteralPath "$repo/src/$id/packages.osx-arm64.lock.json"
                $new = Get-Content -LiteralPath "$dir/$lockName"
                $stage.sourceLockDiff[$id] = @(Compare-Object $old $new -SyncWindow 5 | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
            }
            $flags = @('--locked-mode','--force')
        }
        Invoke-Logged $dotnet (@('restore',$Project,'--no-http-cache','--configfile',$config) + $settings + $flags) "$Kind-$pass" 360 $work
        $stage[$pass] = Get-Locks $Projects $lockName
        $stage["${pass}Bytes"] = Get-Bytes $cache
    }
    $stage.changed = @($before.Keys | Where-Object { $before[$_] -ne $stage.locked[$_] })
    if ($stage.changed.Count) { throw "Locked restore changed $($stage.changed)" }
    foreach ($dir in $Projects) {
        $assets = Get-Content -Raw -LiteralPath "$dir/obj/project.assets.json" | ConvertFrom-Json -AsHashtable
        if ($assets.packageFolders.Count -ne 1 -or
            [IO.Path]::TrimEndingDirectorySeparator([string]@($assets.packageFolders.Keys)[0]) -ne [IO.Path]::GetFullPath($cache)) {
            throw "Unexpected cache: $($assets.packageFolders.Keys)"
        }
        if ($Kind -in 'core','aot' -and ($assets.libraries.Values.type -contains 'project' -or
            $assets.project.restore.projectPath -ne [IO.Path]::GetFullPath($Project))) { throw 'Game must use only candidate binaries' }
    }
    $stage.packages = @(Get-ChildItem -LiteralPath $cache -Filter '*.nupkg' -Recurse -File | ForEach-Object Name)
}

function Build-Libraries($Kind,$Entry,$Ids,$Dlls,$Properties,$LockedFrom) {
    $project = "$factory/src/$Entry/$Entry.csproj"
    $dirs = @($Ids | ForEach-Object { "$factory/src/$_" })
    Invoke-RestorePair $Kind $project $dirs "$out/feed" $Properties $LockedFrom
    $buildFlags = $common
    if ($LockedFrom) {
        # Independent projects may compile together. Keep locked restore, analyzers
        # and the isolated compiler processes. Bound workers on small machines.
        $buildFlags = @($common -ne '-m:1') + @('-m:3','-clp:PerformanceSummary')
        $stage.restoreSeconds = [math]::Round($timer.Elapsed.TotalSeconds,3)
    }
    # A library names the folder of its symbols. Give it one that says nothing about this Mac.
    # csc doubles , and = inside a path, and MSBuild reads , and ; as its own separators.
    $from = $factory.Replace(',',',,').Replace('=','==').Replace('%','%25').Replace(',','%2C').Replace(';','%3B')
    $buildFlags += "-p:PathMap=$from=/_"
    $compile = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Logged $dotnet (@('build',$project,'--no-restore') + $buildFlags + $Properties + "-p:NuGetLockFilePath=packages.$Kind.osx-arm64.lock.json") "$Kind-build" 600 $factory
    if ($LockedFrom) { $stage.buildSeconds = [math]::Round($compile.Elapsed.TotalSeconds,3) }
    $bin = "$factory/src/$Entry/bin/Release/net10.0/osx-arm64"
    foreach ($id in $Dlls) { Copy-Item -LiteralPath "$bin/$id.dll" -Destination "$candidate/lib" }
    if ($Kind -eq 'js') {
        Copy-Inputs "$bin/js" "$candidate/js"
        foreach ($id in $Dlls) {
            if ($id -notin $js) { Copy-Item -LiteralPath "$bin/$id.xml" -Destination "$candidate/lib" }
        }
    }
}

function New-Candidate {
    foreach ($file in 'Program.cs','Lake.csproj') { Copy-Item -LiteralPath "$PSScriptRoot/$file" -Destination $candidate }
    Copy-Item -LiteralPath "$repo/global.json" -Destination $candidate
    # Do not inherit a parent directory's MSBuild customization.
    foreach ($ext in 'props','targets') { [IO.File]::WriteAllText("$candidate/Directory.Build.$ext",'<Project/>') }
    Copy-Inputs "$repo/assets/templates/js-three/src" "$candidate/src"
    Copy-Inputs "$repo/third_party/three/r174" "$candidate/node_modules/three"
    Copy-Inputs "$out/feed" "$candidate/feed"
    if ($result.stages.molten.status -eq 'passed') {
        Copy-Item -LiteralPath "$out/native/libMoltenVK.dylib" -Destination $candidate
        Copy-Item -LiteralPath "$out/native/MoltenVK/LICENSE" -Destination "$candidate/MoltenVK-LICENSE"
    }
    if ((Get-Digest "$PSScriptRoot/shaders.zip") -ne 'b741ff7e2574d2b42e363859924412fb46319e2652705d6365606c16ec6207ea') { throw 'Shader fixture mismatch' }
    [IO.Compression.ZipFile]::ExtractToDirectory("$PSScriptRoot/shaders.zip","$candidate/shaders")
    if ($Material) {
        # The engine accepts only a package made by this host's own pinned Slang.
        # shaders.zip was cooked on Windows, so its material cannot load on a Mac.
        Remove-Item -LiteralPath "$candidate/shaders/material-default" -Recurse
        Copy-Inputs $Material "$candidate/shaders/material-default"
        $stage.materialCompiler = (Get-Content -Raw -LiteralPath "$Material/package.json" | ConvertFrom-Json).compilerSha256
        if ($stage.materialCompiler -ne 'd1d7dd986a765023b269efae76442107e521f2497f5145245dd87cd6e25e22cc') { throw 'Material was not cooked by the Mac Slang' }
    }
    foreach ($item in 'js/engine/import.cjs','js/engine/prepare.js','src/index.html','src/index.js',
        'shaders/forward.vert.spv','shaders/material-default/package.json','node_modules/three/package.json') {
        if (![IO.File]::Exists("$candidate/$item")) { throw "Missing $item" }
    }
    $stage.source = Get-Digest "$candidate/src/index.js"
    $stage.inputsMissing = @($libraries | Where-Object { $result.stages[$_].status -ne 'passed' })
    $stage.expandedBytes = Get-Bytes $candidate
    [IO.Compression.ZipFile]::CreateFromDirectory($candidate,"$out/candidate.zip")
    $stage.zipBytes = (Get-Item -LiteralPath "$out/candidate.zip").Length
    $stage.sha256 = Get-Digest "$out/candidate.zip"
    [IO.Compression.ZipFile]::ExtractToDirectory("$out/candidate.zip",$test)
    if ((Get-Bytes $test) -ne $stage.expandedBytes) { throw 'Extraction size mismatch' }
}

function Restore-Lake($Kind) {
    $props = @()
    if ($Kind -eq 'aot') {
        $props = @('-p:PublishAot=true')
        # Windows verification only: ask NuGet for the target Mac's host compiler.
        if ($IsWindows) { $props += @('-p:NETCoreSdkRuntimeIdentifier=osx-arm64','-p:NETCoreSdkPortableRuntimeIdentifier=osx-arm64') }
    }
    Invoke-RestorePair $Kind "$test/Lake.csproj" @($test) "$test/feed" $props
}

function Build-Lake($Kind) {
    $env:NUGET_PACKAGES = "$out/cache/$Kind-locked"
    $flags = @('build',"$test/Lake.csproj")
    if ($Kind -eq 'aot') { $flags = @('publish',"$test/Lake.csproj",'-p:PublishAot=true') }
    Invoke-Logged $dotnet ($flags + $common + @('--no-restore',"-p:NuGetLockFilePath=packages.$Kind.osx-arm64.lock.json",'-o',"$out/$Kind")) "$Kind-build" 1500 $test
    if ((Get-Digest "$out/$Kind/src/index.js") -ne $result.stages.candidate.source) { throw 'Page differs from candidate' }
    $stage.expandedBytes = Get-Bytes "$out/$Kind"
}

function Invoke-Factory {
    Invoke-Stage inputs @() { New-Factory }
    Invoke-Stage scene @('dotnet','inputs') { Build-Libraries scene Scene ($scene + 'Scene') $scene @() }
    Invoke-Stage js @('scene') { Build-Libraries js Engine.Js.Game $js $js @("-p:EngineSdkLibraries=$candidate/lib") }
    Invoke-Stage candidate @('js') { New-Candidate }
    Invoke-Stage coreRestore @('candidate') { Restore-Lake core }
    Invoke-Stage coreBuild @('coreRestore') { Build-Lake core }
}
