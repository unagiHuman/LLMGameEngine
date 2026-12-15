#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Sdk,
      [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($Sdk)
$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $out){throw 'Choose a new verification output directory.'}
[void][IO.Directory]::CreateDirectory($out)
$map=Get-Content -Raw -LiteralPath (Join-Path $sdk 'docs/api-search/threejs-map.json') | ConvertFrom-Json
$water=@($map.rows | Where-Object name -CEQ 'Water / Water2')
if($water.Count -ne 1 -or $water[0].engine -cne 'WaterSurfaceAuthoring' -or $water[0].difference -cnotmatch 'examples/coastal-shoreline'){throw 'Water / Water2 mapping is missing or incomplete.'}
foreach($type in @('WaterCoastAuthoring','WaterFoamDetailAuthoring','WaterFilmAuthoring')){
    $found=(& (Join-Path $sdk 'find-api.ps1') -Type $type -Json | Out-String | ConvertFrom-Json)
    if(-not @($found.types | Where-Object { $_.examples -ccontains 'examples/coastal-shoreline/README.md' }).Count){throw "Shoreline example not discoverable for $type."}
}
$foundWater=(& (Join-Path $sdk 'find-api.ps1') -ThreeJs Water -Json | Out-String | ConvertFrom-Json)
if(-not @($foundWater.types | Where-Object type -CEQ 'Water / Water2').Count){throw 'Water / Water2 is not discoverable.'}
foreach($term in 'AnimationMixer','WebGLRenderTarget','ShaderMaterial','Data3DTexture','Vector3.reflect','GLSL3','ping-pong','anisotropy','anisotropyRotation','anisotropyMap'){
    $found=& (Join-Path $sdk 'find-api.ps1') -ThreeJs $term -Json | Out-String | ConvertFrom-Json
    $first=$found.types[0]
    if($first.scope -cne 'game-three' -or $first.engine -cnotlike 'Engine.Three.*' -or !$first.example){
        throw "Expected a game-three example first for '$term'."
    }
    if(($found.types.scope -join ',') -cmatch 'engine,game-three'){
        throw "Lower-level results precede game-three for '$term'."
    }
}
$sourceMap=Join-Path $PSScriptRoot 'binary-sdk/docs/api-search/threejs-map.json'
if((Get-FileHash -LiteralPath $sourceMap).Hash -cne (Get-FileHash -LiteralPath (Join-Path $sdk 'docs/api-search/threejs-map.json')).Hash){throw 'SDK mapping source differs from checkout.'}
& (Join-Path $PSScriptRoot 'generate-threejs-map.ps1') -Check
if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/docs/threejs-map.md')).Hash -cne (Get-FileHash -LiteralPath (Join-Path $sdk 'docs/threejs-map.md')).Hash){throw 'SDK mapping markdown differs from generated checkout.'}
$index=Get-Content -Raw -LiteralPath (Join-Path $sdk 'docs/api-index.json') | ConvertFrom-Json
$ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$types=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$members=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach($entry in $index.entries){
    [void]$ids.Add([string]$entry.docId)
    $short=([string]$entry.type -split '\.')[-1]
    if($entry.kind -ceq 'type'){[void]$types.Add($short);[void]$types.Add([string]$entry.type);continue}
    $prefix=([string]$entry.docId).Substring(2)
    if($prefix.StartsWith(([string]$entry.type)+'.',[StringComparison]::Ordinal)){
        $member=$prefix.Substring(([string]$entry.type).Length+1).Split('(')[0] -replace '``[0-9]+$',''
        [void]$members.Add($short+'.'+$member)
        [void]$members.Add(([string]$entry.type)+'.'+$member)
    }
}
foreach($row in $map.rows){foreach($id in $row.refs){if(-not $ids.Contains([string]$id)){throw "API index does not contain $id ($($row.name))."}}}
foreach($row in $map.rows | Where-Object { $_.examplePath -or $_.plannedGroup }){
    $path=([string]$row.examplePath -split '#',2)[0]
    if($path -and -not (Test-Path -LiteralPath (Join-Path $sdk $path) -PathType Leaf)){
        throw "Missing distributed example $path ($($row.name))."
    }
    foreach($term in @($row.name)+@($row.searchTerms | Where-Object { $_ })){
        $result=& (Join-Path $sdk 'find-api.ps1') -ThreeJs $term -Limit 100 -Json | Out-String | ConvertFrom-Json
        $matches=@($result.types | Where-Object { $_.type -ceq $row.name -and $_.engine -ceq $row.engine })
        if($matches.Count -ne 1 -or ($row.plannedGroup -and $matches[0].plannedGroup -cne $row.plannedGroup)){
            throw "Three.js query '$term' did not resolve $($row.name)."
        }
    }
}
foreach($row in $map.rows){
    if($row.engine -ceq '無し'){continue} # Explicit unavailable rows have no engine entry to validate.
    $current=''
    foreach($part in ($row.engine -split '\s*/\s*')){
        if($types.Contains($part)){$current=$part}
        elseif($part.Contains('.')){
            $current=$part.Substring(0,$part.LastIndexOf('.'))
            if(-not $types.Contains($current) -or -not $members.Contains($part)){throw "Unindexed mapping entry $part ($($row.name))."}
        }
        elseif(-not $current -or -not $members.Contains($current+'.'+$part)){throw "Unindexed mapping entry $part ($($row.name))."}
    }
}
. (Join-Path $sdk 'dotnet-host.ps1')
$dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
function New-Game([string]$name,[string]$template='scene-window'){
    $game=Join-Path $out $name
    & pwsh -NoProfile -File (Join-Path $sdk 'new-game.ps1') -Template $template -Name $name -OutputDirectory $game *> (Join-Path $out "$name-generate.log")
    if($LASTEXITCODE){throw "Generate failed: $name"}
    return $game
}
function Build-Game([string]$name,[string]$game){
    $product=Join-Path $out "$name-product"
    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime CoreCLR -OutputDirectory $product *> (Join-Path $out "$name-build.log")
    if($LASTEXITCODE){throw "Build failed: $name; see $name-build.log"}
    return $product
}
# Each JSON snippet remains a separate method, so names and local declarations do not collide.
$game=New-Game 'MapExamples'
$usings=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$methods=[Collections.Generic.List[string]]::new()
$calls=[Collections.Generic.List[string]]::new()
for($i=0;$i -lt $map.rows.Count;$i++){
    if(-not $map.rows[$i].example){continue}
    $body=[Collections.Generic.List[string]]::new()
    foreach($line in ($map.rows[$i].example -split "`n")){
        if($line -match '^using [A-Za-z0-9_.]+;$'){[void]$usings.Add($line)}else{$body.Add($line)}
    }
    $methods.Add("    static void Example$($i+1)() {`n"+($body -join "`n")+"`n    }")
    $calls.Add("        try { Example$($i+1)(); } catch (System.Exception e) { throw new System.Exception(`"Mapping example $($i+1) failed`", e); }")
}
$program=(($usings | Sort-Object) -join "`n")+"`nstatic class MapExamples {`n    static void Main() {`n"+($calls -join "`n")+"`n    }`n"+($methods -join "`n")+"`n}`n"
[IO.File]::WriteAllText((Join-Path $game 'Program.cs'),$program,[Text.UTF8Encoding]::new($false))
$examplesProduct=Build-Game 'MapExamples' $game
& $dotnet (Join-Path $examplesProduct 'MapExamples.dll') *> (Join-Path $out 'MapExamples-run.log')
if($LASTEXITCODE){throw 'A CPU example failed; see MapExamples-run.log'}

# The three complete distributed examples exercise material, direct light/shadow, and authored post output.
foreach($kind in @('Material','Shadow','Post')){
    $game=New-Game "Map$kind"
    $example=switch($kind){'Material'{'offscreen-capture'} 'Shadow'{'moving-forward-shadow'} 'Post'{'outdoor-sky-fog'}}
    Copy-Item -LiteralPath (Join-Path $sdk "examples/$example/Program.cs") -Destination (Join-Path $game 'Program.cs') -Force
    if($kind -ceq 'Material'){Copy-Item -LiteralPath (Join-Path $sdk 'examples/state-checkpoint/StateCheckpoint.cs') -Destination $game}
    $product=Build-Game "Map$kind" $game
    $capture=Join-Path $out "$kind-capture"
    $arg=if($kind -ceq 'Post'){$sdk}else{Join-Path $sdk 'shaders'}
    & $dotnet (Join-Path $product "Map$kind.dll") $arg $capture *> (Join-Path $out "$kind-run.log")
    if($LASTEXITCODE){throw "GPU example failed: $kind; see $kind-run.log"}
}
$discoverability=Join-Path $sdk 'examples/threejs-discoverability'
$game=New-Game 'ThreeJsExamples' 'game-skeleton'
$sources=Get-ChildItem -LiteralPath $discoverability -Filter '*.cs' -File | ForEach-Object FullName
Copy-Item -LiteralPath $sources -Destination $game -Force
$product=Build-Game 'ThreeJsExamples' $game
$g0Cases=@('gltf','animation','texture','lod','normals','line','cutout','text','environment','probe','particles','ao','bloom','resolution')
foreach($case in $g0Cases){
    $capture=Join-Path $out "g0-$case"
    & $dotnet (Join-Path $product 'ThreeJsExamples.dll') $sdk $capture $case *> (Join-Path $out "g0-$case.log")
    if($LASTEXITCODE -or -not (Test-Path -LiteralPath (Join-Path $capture "$case.ppm") -PathType Leaf)){
        throw "GPU example failed: $case; see g0-$case.log"
    }
}
[ordered]@{rows=$map.rows.Count;withoutEquivalent=@($map.rows | Where-Object noEquivalent).Count;apiReferences='passed';generatedMarkdown='passed';coreClrBuild='passed';gpuExamples=@('Material','Shadow','Post');discoverabilityGpuExamples=$g0Cases} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'results.json') -Encoding utf8
Write-Output "PASS: $($methods.Count) snippets, $($map.rows.Count) mappings and $(3 + $g0Cases.Count) GPU examples."
