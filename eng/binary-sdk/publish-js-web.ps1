#Requires -Version 7.0
# A JS game (js-three) as a static folder for a browser: upload it as it is (itch.io, any web server; no special headers).
#   publish-js-web.ps1 -Project <game> -OutputDirectory <new folder> [-Product <built product>] [-Html src/index.html] [-Include <pattern>,...] [-Slim]
# It takes the pages from a product (built here when none is given), where src/*.compute.ts are already converted: their
# kernels run as WGSL on the browser's WebGPU. The import map of every page gets the entries it lacks: three and what else its
# package names (three/webgpu, three/tsl, three/addons ...), engine/compute and engine/motion (which has nothing to offer there:
# null). C# parts (Step, offload, engine/physics) are not in a browser build.
# What only the making of a game needs stays out, by name (source maps, TypeScript, notes in .md, keys, sources of pictures, dot files);
# the names are printed. -Include 'src/data/*.md' takes such files along. -Slim leaves out the files of three.js that no page imports
# or names. What the pages import is followed, and what a browser would not find is told as a warning.
# The npm packages that the game's scripts import come from node_modules/packages.json of the product (made by the build) and are in the import maps too.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Product,[string]$Html='src/index.html',[string[]]$Include=@(),[switch]$Slim,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot
. (Join-Path $sdk 'sdk-path.ps1')
. (Join-Path $sdk 'game-product.ps1')
$game=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Project))
$target=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $OutputDirectory))
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
if($manifest.templateId -notlike 'js-*'){throw 'JS_WEB_TEMPLATE: publish-js-web.ps1 takes a JS game (js-three).'}
if(Test-Path -LiteralPath $target){throw "JS_WEB_OUTPUT_EXISTS: $target"}
# Made beside its place and named at the end: a folder of that name is a whole one.
$output=$target+'.part-'+[Guid]::NewGuid().ToString('N').Substring(0,8)

function Copy-One([string]$From,[string]$Relative) {
    $to=Join-Path $output $Relative
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
    Copy-Item -LiteralPath $From -Destination $to
}
# The <script> elements of a page, without those inside comments.
$scriptPattern=[regex]'(?is)<!--.*?-->|<script\b(?<attributes>(?:"[^"]*"|''[^'']*''|[^>"''])*)>(?<text>.*?)</script\s*>'
function Get-PageScripts([string]$Text) {
    foreach($m in $scriptPattern.Matches($Text)){
        if($m.Value.StartsWith('<!--')){continue}
        $a=$m.Groups['attributes'].Value
        $value={param($name) $v=[regex]::Match($a,"(?is)(?:^|\s)$name\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))"); if($v.Success){[Net.WebUtility]::HtmlDecode($v.Groups[1].Value+$v.Groups[2].Value+$v.Groups[3].Value).Trim()}}
        [pscustomobject]@{Index=$m.Index;Length=$m.Length;Type=(& $value 'type');Src=(& $value 'src');Text=$m.Groups['text'].Value}
    }
}
# What a script imports, as it is written: import and export ... from, import('...'), new URL('...', import.meta.url).
$importPattern=[regex]'(?s)(?<![\w$.])(?:import|export)\s*(?:[\w$*\s{},]*?\bfrom\s*)?["'']([^"''\r\n]+)["'']|(?<![\w$.])import\s*\(\s*["'']([^"''\r\n]+)["'']\s*[,)]|\bnew\s+URL\(\s*["'']([^"''\r\n]+\.m?js)["'']\s*,\s*import\.meta\.url'
$commentPattern=[regex]'(?s)(?<=^|[\s;{}(,])/\*.*?\*/|(?m)(?<=^|[\s;{}(,])//[^\r\n]*'
function Get-Imports([string]$Text) {
    foreach($m in $importPattern.Matches($commentPattern.Replace($Text,' '))){
        [pscustomobject]@{Name=$m.Groups[1].Value+$m.Groups[2].Value+$m.Groups[3].Value;IsUrl=$m.Groups[3].Success}
    }
}
$built=$null
try{
    if($Product){
        $from=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Product))
        $receipt=Join-Path $from 'game-product.json'
        if(-not(Test-Path -LiteralPath $receipt)){throw "JS_WEB_PRODUCT_RECEIPT: $from has no game-product.json; -Product is a folder that build-game.ps1 made."}
        $receipt=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
        if($receipt.gameName -cne $manifest.gameName){throw "JS_WEB_PRODUCT_OTHER: $from is the game $($receipt.gameName), not $($manifest.gameName)."}
        if($receipt.sourceFingerprint -cne (Get-GameSourceFingerprint $game)){throw "JS_WEB_PRODUCT_OLD: the game changed after $from was built; build it again, or leave -Product out."}
    }
    else{
        $built=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.build/'+$manifest.gameName+'/js-web-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
        $build=@{Project=$game;Runtime='CoreCLR';OutputDirectory=$built}
        if($Dotnet){$build.Dotnet=$Dotnet}
        & (Join-Path $sdk 'build-game.ps1') @build | Out-Host
        if($LASTEXITCODE -ne 0 -or -not(Test-Path -LiteralPath (Join-Path $built 'game-product.json'))){throw 'JS_WEB_BUILD_FAILED: see the build output above.'}
        $from=$built
    }
    # -Product bypasses build-game. Bind the exported helper set to the same
    # declaration and SDK, including files that were removed or replaced later.
    if(Test-Path -LiteralPath (Join-Path $game 'engine.modules.json')){
        . (Join-Path $sdk 'game-modules.ps1')
        $catalog=Get-ModuleCatalog $sdk
        $lock=Get-GameModules $game $catalog
        if(!$lock.targets.Contains('web-js')){throw 'SDK_MODULE_TARGET: web-js'}
        if($Product){
            if($receipt.sdkManifestSha256 -cne $catalog.manifest){throw 'JS_WEB_PRODUCT_OLD: SDK changed.'}
            foreach($helper in $catalog.owners.Keys){
                $file=Join-Path $from "js/engine/$helper"
                $selected=$lock.resolved.Contains($catalog.owners[$helper])
                if([IO.File]::Exists($file) -ne $selected -or ($selected -and (Get-ModuleHash $file) -cne $catalog.files["js/engine/$helper"].sha256)){
                    throw "SDK_MODULE_HASH: $helper differs from the lock. Rebuild the product."
                }
            }
        }
    }
    # The page: a file in src of the product, under the name it has there (a server tells large from small letters).
    $src=Join-Path $from 'src'
    $page=[IO.Path]::GetFullPath((Join-Path $from $Html))
    if(-not $page.StartsWith($src+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "JS_WEB_HTML_OUTSIDE: -Html is a page in src of the game, as 'src/index.html'; not $Html"}
    $page=@(Get-ChildItem -LiteralPath $src -File -Recurse -Force | Where-Object {$_.FullName -eq $page})[0]
    if(-not $page){throw "JS_WEB_HTML_MISSING: $Html is not in $from"}
    $Html=[IO.Path]::GetRelativePath($from,$page.FullName).Replace('\','/')
    $kernels=@(Get-ChildItem -LiteralPath (Join-Path $game 'src') -File -Recurse -Filter '*.compute.ts')
    foreach($k in $kernels){
        $js=Join-Path $from ('src/'+[IO.Path]::GetRelativePath((Join-Path $game 'src'),$k.FullName) -replace '\.ts$','.js')
        if(-not(Test-Path -LiteralPath $js)){throw "JS_WEB_PRODUCT_OLD: $from has no $([IO.Path]::GetFileName($js)); build the game again."}
    }
    $null=[IO.Directory]::CreateDirectory($output)
    $private='(?i)(^|/)\.|\.(map|tsx?|mts|cts|tsbuildinfo|pem|key|pfx|p12|psd|blend1?|kra|xcf|aseprite|bak|orig|log)$|(^|/)(tsconfig[^/]*\.json|thumbs\.db|desktop\.ini)$'
    $notes='(?i)\.md$'
    $licence='(?i)(licen[cs]e|notice|copying|credits|copyright|attribution)[^/]*$'
    $left=[Collections.Generic.List[string]]::new()
    $public={param($relative) foreach($p in $Include){if($relative -like $p.Replace('\','/')){return $true}}
        return $relative -notmatch $private -and ($relative -notmatch $notes -or $relative -match $licence)}
    foreach($file in Get-ChildItem -LiteralPath $src -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($from,$file.FullName).Replace('\','/')
        if(-not(& $public $relative)){$left.Add($relative);continue}
        Copy-One $file.FullName $relative
    }
    $modules=Join-Path $from 'node_modules'
    $listFile=Join-Path $modules 'packages.json'
    $packages=if(Test-Path -LiteralPath $listFile){Get-Content -LiteralPath $listFile -Raw | ConvertFrom-Json -AsHashtable}
    if($packages.blocked){throw ("JS_WEB_PACKAGES: a browser cannot load what the game imports:`n  "+($packages.blocked -join "`n  "))}
    foreach($file in Get-ChildItem -LiteralPath $modules -File -Recurse){
        $relative=[IO.Path]::GetRelativePath($from,$file.FullName).Replace('\','/')
        if($relative -eq 'node_modules/packages.json'){continue}
        # the parts of three.js a page can load
        if($relative -like 'node_modules/three/*' -and $relative -notmatch '^node_modules/three/(LICENSE|package\.json|examples/.+|build/three\.(core|module|webgpu|tsl)(\.min)?\.js)$'){continue}
        if(-not(& $public $relative)){continue}
        Copy-One $file.FullName $relative
    }
    $sources=@(Get-ChildItem -LiteralPath (Join-Path $output 'src') -File -Recurse -Include '*.js','*.mjs','*.html')
    $scripts=($sources | ForEach-Object {[IO.File]::ReadAllText($_.FullName)}) -join "`n"
    if($scripts -match "['""]engine/physics['""]"){Write-Warning "JS_WEB_ENGINE_ONLY: the page imports 'engine/physics', which a browser does not have."}
    if(Test-Path -LiteralPath (Join-Path $game 'public')){Write-Warning "JS_WEB_PUBLIC_FOLDER: the folder 'public' of the game is in no build (not in a product either); put its files into src."}
    # Only helpers in this product. Both spellings share one URL.
    $helpers=@('compute','motion','lamps','lamp-shadows','light','prepare','ecs','animal','animator','bounce','bounce-solve','bounce-worker','brain','character','cloth','cloth-solve','clouds','cover','cutscene','distort','film','follow','haze','human','body','legs','fracture','fracture-cut','fracture-solve','impact','instances','language','limbs','lying','matrices','navigation','occlusion','ocean','outdoor','particles','parts','plants','pose-solve','ragdoll','ragdoll-solve','river','room','save','sky','targets','terrain','volumetric','lens','wear','world')
    # 'three' is the same file as on the engine, whatever else a page imports; both builds stand on three.core.js, so their classes are the same.
    $defaults=[ordered]@{'three'='node_modules/three/build/three.module.js';'three/webgpu'='node_modules/three/build/three.webgpu.js'
        'three/tsl'='node_modules/three/build/three.tsl.js';'three/addons'='node_modules/three/examples/jsm/Addons.js';'three/addons/'='node_modules/three/examples/jsm/'
        'three/examples/'='node_modules/three/examples/'}
    foreach($helper in $helpers){
        $relative="js/engine/$helper.js"
        $source=Join-Path $from $relative
        if(![IO.File]::Exists($source)){continue}
        Copy-One $source $relative
        if($helper -eq 'lamps' -and !$scripts.Contains('engine/lamps')){continue}
        $defaults["engine/$helper"]=$relative
        $defaults["engine/$helper.js"]=$relative
    }
    if($packages){foreach($key in $packages.imports.Keys){if(-not $key.StartsWith('./')){$defaults[$key]=$packages.imports[$key].Substring(2)}}}
    # Follows what the pages import, as a browser does. Paths are relative to the folder.
    $exact=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($f in [IO.Directory]::EnumerateFiles($output,'*',[IO.SearchOption]::AllDirectories)){$null=$exact.Add([IO.Path]::GetRelativePath($output,$f).Replace('\','/'))}
    $needed=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal) # by any page; `$reached: by the page at hand
    $told=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $root=[Uri]'http://game/'
    function Find-Module([string]$Name,[Uri]$Base,$Map,[string]$Where) {
        $url=$null
        if($Name -match '^(\.{0,2}/|[a-zA-Z][\w+.-]*:)'){$url=[Uri]::new($Base,$Name)}
        $key=if($url){$url.AbsoluteUri}else{$Name}
        foreach($entry in $Map){
            if($entry.Key -ceq $key){$url=$entry.Value;break}
            if($entry.Key.EndsWith('/') -and $key.StartsWith($entry.Key,[StringComparison]::Ordinal)){$url=[Uri]::new($entry.Value.AbsoluteUri+$key.Substring($entry.Key.Length));break}
        }
        if(-not $url){if($told.Add($Name)){Write-Warning "JS_WEB_IMPORT: $Where imports '$Name', which a browser cannot find by that name. In the import map of the page: ""$Name"": ""<the file, for example ../node_modules/$Name/...js>"""};return}
        if($url.Scheme -in 'data','blob'){return}
        if($url.Host -cne 'game'){if($told.Add($url.AbsoluteUri)){Write-Warning "JS_WEB_EXTERNAL: $Where loads $($url.AbsoluteUri) from another server; the game stops when that one does. Put the file into src."};return}
        $relative=[Uri]::UnescapeDataString($url.AbsolutePath.Substring(1))
        if($exact.Contains($relative)){return $relative}
        if($told.Add($relative)){
            $other=@($exact | Where-Object {$_ -eq $relative})[0]
            Write-Warning ("JS_WEB_FILE_MISSING: $Where loads $relative, which is not in the folder"+$(if($other){"; the file is called $other (a web server tells large from small letters)"}else{'.'}))
        }
    }
    function Add-Reached([string]$Relative,$Map) {
        $queue=[Collections.Generic.Queue[string]]::new();$queue.Enqueue($Relative)
        while($queue.Count){
            $next=$queue.Dequeue(); if(-not $reached.Add($next) -or $next -notmatch '\.m?js$'){continue}
            $base=[Uri]::new($root,(($next.Split('/') | ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'))
            foreach($import in Get-Imports ([IO.File]::ReadAllText((Join-Path $output $next)))){
                $file=Find-Module $import.Name $base $(if($import.IsUrl){@()}else{$Map}) $next
                if($file){$queue.Enqueue($file)}
            }
        }
    }
    foreach($file in $sources | Where-Object Extension -eq '.html'){
        $relative=[IO.Path]::GetRelativePath($output,$file.FullName).Replace('\','/')
        $text=[IO.File]::ReadAllText($file.FullName)
        $all=@(Get-PageScripts $text)
        $maps=@($all | Where-Object Type -eq 'importmap')
        if($relative -cne $Html -and -not $maps.Count -and -not @($all | Where-Object Type -eq 'module').Count){continue}
        if(-not $all.Count){throw "JS_WEB_NO_SCRIPT: $relative has no <script>."}
        $reached=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $up='../'*($relative.Split('/').Count-1)
        $given=@(foreach($m in $maps){try{$m.Text | ConvertFrom-Json -AsHashtable}catch{throw "JS_WEB_IMPORT_MAP: the import map of $relative is not JSON: $($_.Exception.Message)"}})
        $map=if($given.Count){$given[0]}else{[ordered]@{}}
        if(-not $map['imports']){$map['imports']=[ordered]@{}}
        foreach($key in $defaults.Keys){if(-not @($given | Where-Object {$_['imports'] -and $_['imports'].Contains($key)}).Count){$map['imports'][$key]=$up+$defaults[$key]}}
        # npm files that a script names by their path ('../node_modules/a/b.js') and that the build put under another name
        if($packages){foreach($key in $packages.imports.Keys){if($key.StartsWith('./')){$map['imports'][$up+$key.Substring(2)]=$up+$packages.imports[$key].Substring(2)}}}
        $tag='<script type="importmap">'+($map | ConvertTo-Json -Depth 8 -Compress)+'</script>'
        $text=if($maps.Count){$text.Remove($maps[0].Index,$maps[0].Length).Insert($maps[0].Index,$tag)}else{$text.Insert($all[0].Index,$tag+"`n  ")}
        [IO.File]::WriteAllText($file.FullName,$text,[Text.UTF8Encoding]::new($false))
        # the longest key first; the first of several maps wins. Scopes are read as if they were for all: enough to find files.
        $base=[Uri]::new($root,(($relative.Split('/') | ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'))
        $entries=@(foreach($one in @($map)+@($given | Select-Object -Skip 1)){foreach($list in @($one['imports'])+@($one['scopes']?.Values)){if($list){foreach($key in $list.Keys){if($list[$key] -is [string]){
            [pscustomobject]@{Key=$(if($key -match '^(\.{0,2}/|[a-zA-Z][\w+.-]*:)'){[Uri]::new($base,$key).AbsoluteUri}else{$key});Value=[Uri]::new($base,$list[$key])}}}}}})
        $entries=@($entries | Sort-Object -Stable {-$_.Key.Length})
        foreach($script in $all | Where-Object {$_.Type -ne 'importmap'}){
            if($script.Src){$found=Find-Module $(if($script.Src -match '^(\.{0,2}/|[a-zA-Z][\w+.-]*:)'){$script.Src}else{'./'+$script.Src}) $base @() $relative; if($found){Add-Reached $found $entries}}
            else{foreach($import in Get-Imports $script.Text){$found=Find-Module $import.Name $base $entries $relative; if($found){Add-Reached $found $entries}}}
        }
        # Many lamps (js/engine/lamps.js) lies between three.js and its lights: before the scripts of a page that draws with WebGLRenderer.
        if($reached.Contains('node_modules/three/build/three.module.js')){[IO.File]::WriteAllText($file.FullName,$text.Replace($tag,$tag+"`n  <script type=`"module`" src=`"$($up)js/engine/lamps.js`"></script>"),[Text.UTF8Encoding]::new($false))}
        $needed.UnionWith($reached)
    }
    if($Slim){
        # Kept: what is imported, and what a page names (decoders, fonts: 'node_modules/three/examples/jsm/libs/draco/').
        $named=@([regex]::Matches($scripts,'(?:three/addons|examples/jsm|examples)/[\w./-]+') | ForEach-Object {$_.Value -replace '^three/addons/','examples/jsm/'} | Where-Object {$_ -match '/(libs|fonts)/.'} | Sort-Object -Unique)
        foreach($relative in $exact){
            if($relative -notlike 'node_modules/three/*' -or $needed.Contains($relative) -or $relative -match '^node_modules/three/(LICENSE|package\.json)$'){continue}
            if(@($named | Where-Object {$relative.StartsWith('node_modules/three/'+$_,[StringComparison]::Ordinal)}).Count){continue}
            [IO.File]::Delete((Join-Path $output $relative))
        }
        foreach($dir in [IO.Directory]::GetDirectories((Join-Path $output 'node_modules'),'*',[IO.SearchOption]::AllDirectories) | Sort-Object Length -Descending){if([IO.Directory]::GetFileSystemEntries($dir).Length -eq 0){[IO.Directory]::Delete($dir)}}
    }
    $address=($Html.Split('/') | ForEach-Object {[Uri]::EscapeDataString($_)}) -join '/'
    [IO.File]::WriteAllText((Join-Path $output 'index.html'),"<!doctype html>`n<meta charset=`"utf-8`">`n<title></title>`n<script>location.replace('$address' + location.search + location.hash);</script>`n",[Text.UTF8Encoding]::new($false))
    for($try=1;;$try++){try{[IO.Directory]::Move($output,$target);break}catch{if($try -ge 20 -or (Test-Path -LiteralPath $target)){throw};Start-Sleep -Milliseconds 250}} # a virus scanner may still read it
    if($left.Count){Write-Output ("JS_WEB_LEFT_OUT {0} file(s) that a player does not need (-Include '<pattern>' takes them along): {1}" -f $left.Count,(($left|Select-Object -First 20) -join ', ')+$(if($left.Count -gt 20){', ...'}))}
    $files=@(Get-ChildItem -LiteralPath $target -File -Recurse)
    Write-Output ('JS_WEB_SITE {0} ({1} files, {2:F1} MB, {3} compute file(s)). Open it through a web server; file: does not load modules.' -f $target,$files.Count,(($files|Measure-Object Length -Sum).Sum/1MB),$kernels.Count)
}finally{
    if(Test-Path -LiteralPath $output){Remove-Item -LiteralPath $output -Recurse -Force}
    if($built -and (Test-Path -LiteralPath $built)){Remove-Item -LiteralPath $built -Recurse -Force}
}
