# Small source tree, no SDK or GPU.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/binary-sdk/game-product.ps1"
$dir=[IO.Directory]::CreateTempSubdirectory().FullName
try {
    $null=New-Item -ItemType Directory "$dir/src/bin"
    Set-Content "$dir/game-sdk-manifest.json" '{"templateId":"js-three"}'
    Set-Content "$dir/src/bin/mesh.js" 'v1'
    $first=Get-GameSourceFingerprint $dir
    Set-Content "$dir/src/bin/mesh.js" 'v2'
    if((Get-GameSourceFingerprint $dir) -eq $first){throw 'src/bin change missed'}
    foreach($name in '.env','test.key','notes.bak','art.psd','play.ts','swarm.compute.ts','swarm.compute.js','fish.png'){
        Set-Content -LiteralPath "$dir/src/$name" 'x'
    }
    Set-Content "$dir/src/index.html" '<script>import("./play.ts")</script>'
    $out=Join-Path $dir 'test'
    $log=Copy-JsProductSource $dir $out @('src/notes.bak')
    foreach($name in '.env','test.key','art.psd','swarm.compute.ts'){
        if((Test-Path "$out/src/$name") -or "$log" -notlike "*$name*"){throw $name}
    }
    $paths=(Get-GameProductFiles $out -Js).path
    foreach($name in 'play.ts','notes.bak','swarm.compute.js','fish.png','bin/mesh.js'){
        if("src/$name" -notin $paths){throw "missing $name"}
    }
} finally { [IO.Directory]::Delete($dir,$true) }
