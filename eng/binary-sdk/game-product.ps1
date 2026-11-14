# Shared by build-game and run-game; no engine source is used.
function Assert-SkeletonFixedShaders([string]$Game) {
    foreach($file in Get-ChildItem -LiteralPath $Game -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($Game,$file.FullName).Replace('\','/')
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($file.Extension -imatch '^\.(slang|hlsl|glsl|wgsl|spv|material)$' -or $file.Name -imatch '(^|[-_.])(plan|scene|material)\.json$' -or $relative -imatch '(^|/)(shaders|materials|render-plans)(/|$)'){
            throw "GAME_DEV_AUTHORING_UNSUPPORTED: $relative; use browser-surface for authored Shader, Material or render plans."
        }
        if($file.Extension -ieq '.cs' -and [IO.File]::ReadAllText($file.FullName) -match '\b(ShaderDevelopmentCooker|MaterialShaderAuthoring|RenderSceneDocument|ShaderProgram)\b'){
            throw "GAME_DEV_AUTHORING_UNSUPPORTED: $relative; use browser-surface for authored Shader, Material or render plans."
        }
        if($file.Extension -ieq '.cs' -and $relative -cnotin @('GameShell.cs','Program.cs') -and [IO.File]::ReadAllText($file.FullName) -match '\b(Shader\w*|MaterialShader\w*|MaterialProgram\w*|Spirv\w*|Render\w*Plan)\b'){
            throw "GAME_DEV_AUTHORING_UNSUPPORTED: $relative; use browser-surface for authored Shader, Material or render plans."
        }
    }
}
function Assert-SkeletonFixedHost([string]$Game,[string]$Sdk,[string]$TemplateDirectory='') {
    $current=$true;$legacy=$true;$stage1=$true;$stage3Timing=$true;$stage3Resize=$true;$stage3Prewarm=$true;$stage3Focus=$true;$stage3Resolution=$true
    # Exact normalized bytes of the pre-split skeleton host distributed in SDK
    # 20261113-070250-1b7f987. A matching pair remains eligible for process swap.
    $legacyHashes=@{'Program.cs'='9b345c7e52e5b27b7ccade91ed420b753c3ae31a4597bd5aecb88ba4d2715947';'GameShell.cs'='d500484e8df5e35b0bb066e5ff97475ec2b34805ccfa204796f295bd69af8f9a'}
    # Preserve exact earlier generated host pairs; do not accept mixed or edited hosts.
    $stage1Hashes=@{'Program.cs'='92cfc269cd7b3a65a8ffb155c682f3851b4a5b1c1e8263744d77a4a460fc2a95';'GameShell.cs'='d65b306df97f2e1230eae051582c4e5f6580fa3b15bd6840a8a22caca046888f'}
    $stage3TimingHashes=@{'Program.cs'='f2addd10cffa0944524560ffb5b26db88ddfe18f8b5b89eb992c8ea82d3c486c';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3ResizeHashes=@{'Program.cs'='59628ba123c200fd1592f4c782c3e6579e2c78b687ef399096d45d43ac2152e2';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3PrewarmHashes=@{'Program.cs'='24835a18b95461d6050b6b432160f9cd1e3189a25ee3a6b17fc16b954b131f31';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3FocusHashes=@{'Program.cs'='ecd69d0f0e5fa0242bf8de0c3bd88862c7b99edcd764bb8cb8c8bf5ced621302';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3ResolutionHashes=@{'Program.cs'='e15f0a8cd418a74431f9d0684bc40f3933572ea11e900c890bbb7731385407d3';'GameShell.cs'='1065c50dbfbc8c8c4673658879f1bbe54a266a21c2c21c8cc52117b278d9f66a'}
    foreach($name in @('GameShell.cs','Program.cs')){
        $path=Join-Path $Game $name;$template=if($TemplateDirectory){Join-Path $TemplateDirectory "$name.template"}else{Join-Path $Sdk "templates/game-skeleton/$name.template"}
        if(-not [IO.File]::Exists($path) -or -not [IO.File]::Exists($template)){throw "GAME_DEV_REBUILD_REQUIRED: $name; the standard host is required for state transfer."}
        $actual=[IO.File]::ReadAllText($path).Replace("`r`n","`n")
        if($name -ceq 'GameShell.cs'){$actual=$actual.Replace('public static bool PhysicsEnabled => true;','public static bool PhysicsEnabled => false;')}
        $expected=[IO.File]::ReadAllText($template).Replace("`r`n","`n")
        if($actual -cne $expected){$current=$false}
        $hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($actual)))
        if($hash -cne $legacyHashes[$name]){$legacy=$false}
        if($hash -cne $stage1Hashes[$name]){$stage1=$false}
        if($hash -cne $stage3TimingHashes[$name]){$stage3Timing=$false}
        if($hash -cne $stage3ResizeHashes[$name]){$stage3Resize=$false}
        if($hash -cne $stage3PrewarmHashes[$name]){$stage3Prewarm=$false}
        if($hash -cne $stage3FocusHashes[$name]){$stage3Focus=$false}
        if($hash -cne $stage3ResolutionHashes[$name]){$stage3Resolution=$false}
    }
    if(-not $current -and -not $legacy -and -not $stage1 -and -not $stage3Timing -and -not $stage3Resize -and -not $stage3Prewarm -and -not $stage3Focus -and -not $stage3Resolution){throw 'GAME_DEV_REBUILD_REQUIRED: GameShell.cs or Program.cs; rebuild and restart a custom host explicitly.'}
}
function Assert-SkeletonFixedBuildInputs([string]$Game) {
    $manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    foreach($entry in $manifest.files){
        if($entry.path -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if([IO.Path]::GetExtension($entry.path) -in @('.csproj','.props','.targets') -or [IO.Path]::GetFileName($entry.path) -in @('global.json','NuGet.Config')){
            $path=[IO.Path]::GetFullPath((Join-Path $Game $entry.path))
            if(-not $path.StartsWith([IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($path)){
                throw "GAME_DEV_REBUILD_REQUIRED: $($entry.path); restore build inputs or rebuild and restart explicitly."
            }
        }
    }
    foreach($file in Get-ChildItem -LiteralPath $Game -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($Game,$file.FullName).Replace('\','/')
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Extension -in @('.csproj','.props','.targets') -or $file.Name -in @('global.json','NuGet.Config')){
            $entry=@($manifest.files|Where-Object path -CEQ $relative)
            if($entry.Count -ne 1 -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ine $entry[0].sha256){
                throw "GAME_DEV_REBUILD_REQUIRED: $relative; rebuild and restart changed build inputs explicitly."
            }
        }
    }
}
# Development package input parser. This is not used to bypass the fixed-build
# check: a caller must also authenticate the restored closure before adoption.
# The original project bytes must still match the manifest exactly after the
# single, deliberately delimited PackageReference group is removed.
function Get-SkeletonManagedPackageDeclarations([string]$Game) {
    $manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    $name=[string]$manifest.gameName+'.csproj';$entry=@($manifest.files|Where-Object path -CEQ $name)
    if([IO.Path]::GetFileName($name) -cne $name -or $entry.Count -ne 1){throw 'GAME_DEV_PACKAGE_PROJECT_MANIFEST'}
    $path=Join-Path $Game $name
    if(-not [IO.File]::Exists($path) -or (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'GAME_DEV_PACKAGE_PROJECT_PATH'}
    $bytes=[IO.File]::ReadAllBytes($path);if($bytes.Length -gt 1048576){throw 'GAME_DEV_PACKAGE_PROJECT_SIZE'}
    $bom=$bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf
    $encoding=[Text.UTF8Encoding]::new($false,$true);$offset=if($bom){3}else{0};$text=$encoding.GetString($bytes,$offset,$bytes.Length-$offset)
    $begin='<!-- DEV_PACKAGES_BEGIN -->';$end='<!-- DEV_PACKAGES_END -->'
    $start=$text.IndexOf($begin,[StringComparison]::Ordinal)
    if($start -lt 0){
        if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ine [string]$entry[0].sha256){throw 'GAME_DEV_REBUILD_REQUIRED: changed project outside package declarations.'}
        return @()
    }
    if($text.IndexOf($begin,$start+$begin.Length,[StringComparison]::Ordinal) -ge 0){throw 'GAME_DEV_PACKAGE_MARKER'}
    $finish=$text.IndexOf($end,$start+$begin.Length,[StringComparison]::Ordinal)
    if($finish -lt 0 -or $text.IndexOf($end,$finish+$end.Length,[StringComparison]::Ordinal) -ge 0){throw 'GAME_DEV_PACKAGE_MARKER'}
    $segment=$text.Substring($start+$begin.Length,$finish-$start-$begin.Length)
    $baseline=$text.Remove($start,$finish+$end.Length-$start);$baselineBytes=$encoding.GetBytes($baseline)
    if($bom){$baselineBytes=[byte[]](@(0xef,0xbb,0xbf)+$baselineBytes)}
    if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($baselineBytes)) -ine [string]$entry[0].sha256){throw 'GAME_DEV_REBUILD_REQUIRED: changed project outside package declarations.'}
    $pattern='^\s*<ItemGroup>\s*(?<refs>(?:<PackageReference Include="[A-Za-z0-9_.-]+" Version="[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?"\s*/>\s*)+)</ItemGroup>\s*$'
    $parsed=[regex]::Match($segment,$pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if(-not $parsed.Success){throw 'GAME_DEV_PACKAGE_DECLARATION'}
    $items=[regex]::Matches($parsed.Groups['refs'].Value,'<PackageReference Include="(?<id>[A-Za-z0-9_.-]+)" Version="(?<version>[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?)"\s*/>')
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($item in $items){$id=$item.Groups['id'].Value;if(-not $seen.Add($id)){throw 'GAME_DEV_PACKAGE_DUPLICATE'};[pscustomobject]@{id=$id;version=$item.Groups['version'].Value}}
}
function Get-GameSourceFingerprint([string]$Game,[string]$IgnoreRelativePath='') {
    $root=[IO.Path]::GetFullPath($Game)
    $lines=foreach($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($IgnoreRelativePath -and $relative -ceq $IgnoreRelativePath){continue}
        $relative+':'+(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $bytes=[Text.Encoding]::UTF8.GetBytes((($lines | Sort-Object -CaseSensitive) -join "`n"))
    [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
}
function Get-GameProductFiles([string]$Product) {
    @(Get-ChildItem -LiteralPath $Product -File | Sort-Object Name -CaseSensitive | ForEach-Object {
        [ordered]@{path=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
}
