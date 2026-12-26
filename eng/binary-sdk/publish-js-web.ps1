#Requires -Version 7.0
# A JS game (js-three) as a static folder for a browser: upload it as it is (itch.io, any web server; no special headers).
#   publish-js-web.ps1 -Project <game> -OutputDirectory <new folder> [-Product <built product>] [-Html src/index.html] [-Include <pattern>,...]
# What only the making of a game needs stays out, by name (source maps, TypeScript, notes in .md, keys, sources of pictures, dot files);
# the names are printed. -Include 'src/data/*.md' takes such files along.
# It takes the pages from a product (built here when none is given), where src/*.compute.ts are already converted: their
# kernels run as WGSL on the browser's WebGPU. The page's import map gets the entries it lacks: three, three/webgpu,
# three/tsl, three/addons/, engine/compute and engine/motion (which has nothing to offer there: null), and the npm packages
# that the game's scripts import (node_modules/packages.json of the product, made by the build). C# parts (Step, offload, engine/physics) are not in a browser build.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Product,[string]$Html='src/index.html',[string[]]$Include=@(),[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot
. (Join-Path $sdk 'sdk-path.ps1')
$game=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Project))
$output=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $OutputDirectory))
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
if($manifest.templateId -notlike 'js-*'){throw 'JS_WEB_TEMPLATE: publish-js-web.ps1 takes a JS game (js-three).'}
if(Test-Path -LiteralPath $output){throw "JS_WEB_OUTPUT_EXISTS: $output"}
$built=$null
try{
    if($Product){$from=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $Product))}
    else{
        $built=Join-Path ([IO.Path]::GetDirectoryName($game)) ('.build/'+$manifest.gameName+'/js-web-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
        $build=@{Project=$game;Runtime='CoreCLR';OutputDirectory=$built}
        if($Dotnet){$build.Dotnet=$Dotnet}
        & (Join-Path $sdk 'build-game.ps1') @build | Out-Host
        if($LASTEXITCODE -ne 0 -or -not(Test-Path -LiteralPath (Join-Path $built 'game-product.json'))){throw 'JS_WEB_BUILD_FAILED: see the build output above.'}
        $from=$built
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
        $to=Join-Path $output $relative
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        Copy-Item -LiteralPath $file.FullName -Destination $to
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
        $to=Join-Path $output $relative
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        Copy-Item -LiteralPath $file.FullName -Destination $to
    }
    $null=[IO.Directory]::CreateDirectory((Join-Path $output 'engine'))
    Copy-Item -LiteralPath (Join-Path $from 'js/engine/compute.js') -Destination (Join-Path $output 'engine/compute.js')
    Copy-Item -LiteralPath (Join-Path $from 'js/engine/motion.js') -Destination (Join-Path $output 'engine/motion.js')

    $up='../'*($Html.Split('/').Count-1)
    if(-not $up){$up='./'}
    $scripts=(Get-ChildItem -LiteralPath (Join-Path $output 'src') -File -Recurse -Include '*.js','*.mjs','*.html' | ForEach-Object {[IO.File]::ReadAllText($_.FullName)}) -join "`n"
    if($scripts -match "['""]engine/physics['""]"){Write-Warning "JS_WEB_ENGINE_ONLY: the page imports 'engine/physics', which a browser does not have."}
    # The engine's helpers that also run in a browser, for a page that imports them ('../js/engine/targets.js').
    foreach($helper in 'brain.js','instances.js','navigation.js','occlusion.js','room.js','targets.js','world.js'){
        if($scripts -notmatch ('js/engine/'+[regex]::Escape($helper))){continue}
        $null=[IO.Directory]::CreateDirectory((Join-Path $output 'js/engine'))
        Copy-Item -LiteralPath (Join-Path $from "js/engine/$helper") -Destination (Join-Path $output "js/engine/$helper")
    }
    # 'three' is the same file as on the engine, whatever else a page imports; both builds stand on three.core.js, so their classes are the same.
    $defaults=[ordered]@{'three'="${up}node_modules/three/build/three.module.js";'three/webgpu'="${up}node_modules/three/build/three.webgpu.js"
        'three/tsl'="${up}node_modules/three/build/three.tsl.js";'three/addons/'="${up}node_modules/three/examples/jsm/";'three/examples/jsm/'="${up}node_modules/three/examples/jsm/";'engine/compute'="${up}engine/compute.js";'engine/motion'="${up}engine/motion.js"}
    if($packages){foreach($key in $packages.imports.Keys){
        $name=if($key.StartsWith('./')){$up+$key.Substring(2)}else{$key}
        $defaults[$name]=$up+$packages.imports[$key].Substring(2)
    }}
    $file=Join-Path $output $Html
    $text=[IO.File]::ReadAllText($file)
    $found=[regex]::Match($text,'(?is)<script\b[^>]*\btype\s*=\s*["'']?importmap["'']?[^>]*>(.*?)</script>')
    $map=if($found.Success){$found.Groups[1].Value | ConvertFrom-Json -AsHashtable}else{[ordered]@{}}
    if(-not $map['imports']){$map['imports']=[ordered]@{}}
    foreach($key in $defaults.Keys){if(-not $map['imports'].Contains($key)){$map['imports'][$key]=$defaults[$key]}}
    $tag='<script type="importmap">'+($map | ConvertTo-Json -Depth 8 -Compress)+'</script>'
    if($found.Success){$text=$text.Remove($found.Index,$found.Length).Insert($found.Index,$tag)}
    else{
        $script=[regex]::Match($text,'(?i)<script\b')
        if(-not $script.Success){throw "JS_WEB_NO_SCRIPT: $Html has no <script>."}
        $text=$text.Insert($script.Index,$tag+"`n  ")
    }
    [IO.File]::WriteAllText($file,$text,[Text.UTF8Encoding]::new($false))
    if($Html -ne 'index.html'){
        [IO.File]::WriteAllText((Join-Path $output 'index.html'),"<!doctype html>`n<meta charset=`"utf-8`">`n<title></title>`n<script>location.replace('$Html' + location.search + location.hash);</script>`n",[Text.UTF8Encoding]::new($false))
    }
    if($left.Count){Write-Output ("JS_WEB_LEFT_OUT {0} file(s) that a player does not need (-Include '<pattern>' takes them along): {1}" -f $left.Count,(($left|Select-Object -First 20) -join ', ')+$(if($left.Count -gt 20){', ...'}))}
    $files=@(Get-ChildItem -LiteralPath $output -File -Recurse)
    Write-Output ('JS_WEB_SITE {0} ({1} files, {2:F1} MB, {3} compute file(s)). Open it through a web server; file: does not load modules.' -f $output,$files.Count,(($files|Measure-Object Length -Sum).Sum/1MB),$kernels.Count)
}finally{
    if($built -and (Test-Path -LiteralPath $built)){Remove-Item -LiteralPath $built -Recurse -Force}
}
