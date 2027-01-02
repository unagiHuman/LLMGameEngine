# A game's own C# or C (plugins/<name>): built here, called by js/engine/plugins.js through Engine.Js.Game's JsPlugins.
#   plugin.json   {"functions": {"step": ["f32", "f32", "number"]}, "tolerance": 0}
#   *.cs          public static class Plugin { public static double step(Span<float> p, Span<float> v, double dt) ... }
#   or *.c        double step(float* p, int pLength, float* v, int vLength, double dt) ...
$pluginKinds = [ordered]@{f32=@('float','float');f64=@('double','double');i32=@('int','int');u32=@('uint','unsigned int');u8=@('byte','unsigned char')}

function Get-GamePlugins($Game) {
    if (![IO.Directory]::Exists("$Game/plugins")) { return }
    $null = Get-Payload "$Game/plugins"
    foreach ($folder in [IO.DirectoryInfo]::new("$Game/plugins").GetDirectories() | Sort-Object Name) {
        $name = $folder.Name
        $bad = "JS_PLUGIN_SETTINGS: plugins/$name"
        if ($name -cnotmatch '\A[a-z][a-z0-9]{0,39}\z') { throw "${bad}: use small letters and digits for its name, a letter first" }
        if (![IO.File]::Exists("$folder/plugin.json")) { throw "${bad}: plugin.json is missing" }
        try { $own = Read-Record "$folder/plugin.json" } catch { throw "${bad}/plugin.json: $($_.Exception.Message)" }
        if ($own -isnot [Collections.IDictionary] -or $own.functions -isnot [Collections.IDictionary] -or !$own.functions.Count) { throw "${bad}/plugin.json needs functions: {`"step`": [`"f32`", `"number`"]}" }
        foreach ($key in $own.Keys) { if ($key -cnotin 'functions','tolerance') { throw "${bad}/plugin.json: unknown $key" } }
        $tolerance = $own.tolerance ?? 0
        if ($tolerance -isnot [double] -and $tolerance -isnot [long] -and $tolerance -isnot [int] -or $tolerance -lt 0 -or $tolerance -gt 0.01) { throw "${bad}/plugin.json: tolerance is a number from 0 to 0.01" }
        $functions = [ordered]@{}
        foreach ($f in $own.functions.Keys) {
            $shape = @($own.functions[$f])
            if ($f -cnotmatch '\A[A-Za-z][A-Za-z0-9]{0,39}\z' -or $shape.Count -gt 16 -or @($shape | Where-Object { $_ -cnotin (@($pluginKinds.Keys) + 'number') }).Count) {
                throw "${bad}/plugin.json: $f takes up to 16 of number, $($pluginKinds.Keys -join ', ')"
            }
            $functions[$f] = [object[]]$shape
        }
        $cs = @($folder.GetFiles('*.cs') | Sort-Object Name); $c = @($folder.GetFiles('*.c') | Sort-Object Name)
        if (!$cs.Count -eq !$c.Count) { throw "${bad}: put either .cs or .c files beside plugin.json" }
        @{name=$name;functions=$functions;tolerance=[double]$tolerance;folder=$folder.FullName;language=$(if ($cs.Count) { 'cs' } else { 'c' });files=@(($cs + $c).FullName)}
    }
}
# The code between the page's slots and what the author wrote.
function New-PluginExports($Plugin) {
    $parts = foreach ($f in $Plugin.functions.Keys) {
        $i = 0
        $give = @(); $take = @()
        foreach ($kind in $Plugin.functions[$f]) {
            if ($kind -ceq 'number') { $give += "a[$i].Number"; $take += 'double' }
            elseif ($Plugin.language -ceq 'cs') { $give += "new System.Span<$($pluginKinds[$kind][0])>((void*)a[$i].Data, (int)a[$i].Length)" }
            else { $type = $pluginKinds[$kind][1]; $give += "($type*)a[$i].Data, (int)a[$i].Length"; $take += "$type*",'int' }
            $i++
        }
        if ($Plugin.language -ceq 'cs') {
@"
    [System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = "engine_plugin_$f")]
    public static double engine_plugin_$f(Slot* a, int count)
    {
        try { return global::Plugin.$f($($give -join ', ')); }
        catch (System.Exception e) { a[count].Length = System.Text.Encoding.UTF8.GetBytes(e.GetType().Name + ": " + (e.Message.Length > 90 ? e.Message[..90] : e.Message), new System.Span<byte>((void*)a[count].Data, (int)a[count].Number)); return double.NaN; }
    }
"@
        } else { "double $f($(if ($take.Count) { $take -join ', ' } else { 'void' }));","__attribute__((visibility(`"default`"))) double engine_plugin_$f(EnginePluginSlot* a, int count) { return $f($($give -join ', ')); }" }
    }
    if ($Plugin.language -ceq 'cs') { "public static unsafe class EnginePluginExports`n{`n    public struct Slot { public nint Data; public long Length; public double Number; }`n$($parts -join "`n")`n}`n" }
    else { "typedef struct { void* Data; long long Length; double Number; } EnginePluginSlot;`n$($parts -join "`n")`n" }
}
# One library. Target: dev (this Mac, C# as an ordinary .dll), macos-arm64 or ios-arm64 (native; Feed has the packages of NativeAOT).
function Build-Plugin($Plugin,$Target,$Work,$To,$Dotnet,$Feed,$Minimum) {
    $name = $Plugin.name
    $failed = "JS_PLUGIN_BUILD: plugins/$name, see the compiler lines above."
    [void][IO.Directory]::CreateDirectory($Work)
    [void][IO.Directory]::CreateDirectory($To)
    $ios = $Target -ceq 'ios-arm64'
    if ($Plugin.language -ceq 'c') {
        $null = & /usr/bin/xcode-select -p 2>$null
        if ($LASTEXITCODE) { throw 'JS_PLUGIN_TOOLS: a C plugin needs the compiler of Xcode: xcode-select --install' }
        [IO.File]::WriteAllText("$Work/exports.c",(New-PluginExports $Plugin))
        $words = @('--sdk',$(if ($ios) { 'iphoneos' } else { 'macosx' }),'clang','-target',$(if ($ios) { "arm64-apple-ios$Minimum" } else { "arm64-apple-macos$Minimum" }),
            '-std=c17','-O3','-ffp-contract=off','-fvisibility=hidden','-Wall','-Werror=implicit-function-declaration','-dynamiclib','-install_name',"@rpath/$name.dylib",
            '-include',"$Work/exports.c",'-o',"$To/$name.dylib")
        # The wrapper stands before the author's own lines, so that a function of another shape does not compile. It is in the first file only.
        $objects = @()
        foreach ($file in $Plugin.files) { $objects += $file }
        if ($objects.Count -gt 1) { [IO.File]::WriteAllText("$Work/all.c",(($objects | ForEach-Object { "#include `"$_`"" }) -join "`n")+"`n"); $objects = @("$Work/all.c") }
        & /usr/bin/xcrun @words @objects 2>&1 | ForEach-Object { "$_" } | Out-Host
        if ($LASTEXITCODE) { throw $failed }
        return
    }
    $escape = { param($text) [Security.SecurityElement]::Escape($text) }
    foreach ($ext in 'props','targets') { [IO.File]::WriteAllText("$Work/Directory.Build.$ext",'<Project/>') }
    [IO.File]::Copy("$PSScriptRoot/global.json","$Work/global.json",$true)
    $source = if ($Feed) { '<add key="tools" value="'+(& $escape $Feed)+'"/>' }
    [IO.File]::WriteAllText("$Work/NuGet.Config","<configuration><packageSources><clear/>$source</packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>")
    [IO.File]::WriteAllText("$Work/Exports.cs",(New-PluginExports $Plugin))
    $native = if ($Target -cne 'dev') {
        "<RuntimeIdentifier>$(if ($ios) { 'ios-arm64' } else { 'osx-arm64' })</RuntimeIdentifier><PublishAot>true</PublishAot><PublishAotUsingRuntimePack>true</PublishAotUsingRuntimePack><NativeLib>Shared</NativeLib>" +
        "<OptimizationPreference>Speed</OptimizationPreference><StripSymbols>true</StripSymbols><AppleMinOSVersion>$Minimum</AppleMinOSVersion>"
    }
    $compile = ($Plugin.files | ForEach-Object { '<Compile Include="'+(& $escape $_)+'"/>' }) -join ''
    [IO.File]::WriteAllText("$Work/$name.csproj",'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><AllowUnsafeBlocks>true</AllowUnsafeBlocks>' +
        '<EnableDefaultItems>false</EnableDefaultItems><InvariantGlobalization>true</InvariantGlobalization><DebugType>none</DebugType><GenerateDependencyFile>false</GenerateDependencyFile>' +
        "$native</PropertyGroup><ItemGroup><Compile Include=`"Exports.cs`"/>$compile</ItemGroup></Project>")
    $flags = @('-c','Release',"-p:PathMap=$Work=/_/","-p:NuGetAudit=false",'-p:UseSharedCompilation=false','-nr:false','-nologo','-v:q')
    $old = $env:NUGET_PACKAGES
    $env:NUGET_PACKAGES = "$Work/cache"
    Push-Location -LiteralPath $Work
    try {
        if ($Target -ceq 'dev') { & $Dotnet build "$name.csproj" -o "$Work/out" @flags | Out-Host }
        else { & $Dotnet publish "$name.csproj" -o "$Work/out" @flags | Out-Host }
        if ($LASTEXITCODE) { throw $failed }
    } finally { Pop-Location; $env:NUGET_PACKAGES = $old }
    $file = Get-PluginFile $Plugin $Target
    [IO.File]::Copy("$Work/out/$file","$To/$file",$true)
}
function Get-PluginFile($Plugin,$Target) { "$($Plugin.name).$(if ($Target -ceq 'dev' -and $Plugin.language -ceq 'cs') { 'dll' } else { 'dylib' })" }
# What the product's page may call, and from which file.
function Write-PluginList($Plugins,$To,$Target) {
    $list = [ordered]@{}
    foreach ($p in $Plugins) { $list[$p.name] = [ordered]@{library=Get-PluginFile $p $Target;tolerance=$p.tolerance;functions=$p.functions} }
    [void][IO.Directory]::CreateDirectory($To)
    Save-Json "$To/plugins.json" $list
}
# For this Mac, kept in the game's .cache while neither the source nor the SDK changes.
function Add-DevPlugins($Game,$Output,$Dotnet) {
    $plugins = @(Get-GamePlugins $Game)
    if (!$plugins.Count) { return }
    foreach ($p in $plugins) {
        $key = (@(Get-Sha "$PSScriptRoot/plugins.ps1") + @(Get-Payload $p.folder | ForEach-Object { "$($_.path) $($_.sha256)" })) -join ' '
        $kept = "$Game/.cache/plugins/$($p.name)-$((Get-ModuleDigest $key).Substring(0,16))"
        if (![IO.Directory]::Exists($kept)) {
            $work = "$Game/.cache/plugins/work-$([guid]::NewGuid().ToString('N'))"
            try {
                Build-Plugin $p dev "$work/work" "$work/made" $Dotnet '' '15.0'
                [IO.Directory]::Move("$work/made",$kept)
            } finally { if ([IO.Directory]::Exists($work)) { [IO.Directory]::Delete($work,$true) } }
        }
        $file = Get-PluginFile $p dev
        [void][IO.Directory]::CreateDirectory("$Output/plugins")
        [IO.File]::Copy("$kept/$file","$Output/plugins/$file")
    }
    Write-PluginList $plugins "$Output/plugins" dev
}
function Build-NativePlugins($Plugins,$Target,$Work,$Dotnet,$Feed,$Minimum) {
    foreach ($p in $Plugins) {
        Write-Host "Building the plugin $($p.name) for $Target"
        Build-Plugin $p $Target "$Work/plugin-$($p.name)" "$Work/plugins" $Dotnet $Feed $Minimum
        $path = "$Work/plugins/$($p.name).dylib"
        $text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($path))
        foreach ($local in $Work,$env:HOME) { if ($local -and $text.Contains("$local/")) { throw "SDK_APP_PRIVATE: build path in plugins/$($p.name)" } }
        foreach ($line in @(Invoke-Apple otool @('-L',$path)) -match '^\s+\S' -replace '^\s+(\S+) \(.*','$1') {
            if ($line -cnotmatch '^(/System/Library/|/usr/lib/)' -and $line -cne "@rpath/$($p.name).dylib") { throw "SDK_APP_DEPS: plugins/$($p.name) needs $line" }
        }
    }
}
# The first lines that say what a plugin did wrong.
function Get-PluginFailure($Text) {
    $lines = @($Text -split '\r?\n' -match 'JS_PLUGIN_(?!SAME)[A-Z]+:' | ForEach-Object { $_ -replace '^.*?(?=JS_PLUGIN_)' } | Select-Object -Unique -First 3)
    if ($lines.Count) { $lines -join [Environment]::NewLine }
}
function Test-GamePlugins($Plugins,[string[]]$Command) {
    $text = (& $Command[0] @($Command | Select-Object -Skip 1) --self-test --plugin-check 2>&1 | ForEach-Object { "$_" }) -join [Environment]::NewLine
    if ($LASTEXITCODE) {
        $why = Get-PluginFailure $text
        if (!$why) { $why = ($text -split '\r?\n' -notmatch '^\[mvk-|^\tVK_|^\s*$' | Select-Object -Last 15) -join [Environment]::NewLine }
        throw "JS_PLUGIN_CHECK: the page failed with its plugins.$([Environment]::NewLine)$why"
    }
    Show-PluginCheck $Plugins $text
}
# --self-test --plugin-check compares every call; a function that no frame of it called was not compared.
function Show-PluginCheck($Plugins,$Text) {
    $missed = @(foreach ($p in $Plugins) { foreach ($f in $p.functions.Keys) { if (!$Text.Contains("JS_PLUGIN_SAME $($p.name).$f")) { "$($p.name).$f" } } })
    if ($missed.Count) { "JS_PLUGIN_NOT_COMPARED: $($missed -join ', '): the first 120 frames of the page do not call it" }
    else { 'JS_PLUGINS_OK: the same results as the TypeScript versions' }
}
