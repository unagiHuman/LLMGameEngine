#Requires -Version 7
# A session-only restore proof. Failure to establish or retain it always uses
# the ordinary locked restore. No proof survives the read locks or session.
$script:devRestoreProof=$null
function Close-DevRestoreProof {
    if($script:devRestoreProof){$script:devRestoreProof.inventory.Dispose();$script:devRestoreProof=$null}
}
function Get-DevRestoreHash([string]$text){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text)))}
function Test-DevRestoreStandardProject {
    try{
        if(-not $IsWindows -or -not $env:ENGINE_SKELETON_DEV_SESSION_NONCE -or
           $env:ENGINE_SKELETON_DEV_SESSION_NONCE -cne $env:ENGINE_BINARY_SDK_RECEIPT_NONCE -or -not $env:ENGINE_BINARY_SDK_RECEIPT){return $false}
        try{$probe=[IO.File]::Open((Join-Path $sdk 'binary-sdk.json'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$probe.Dispose();return $false}
        catch [IO.IOException]{} catch [UnauthorizedAccessException]{return $false}
        $expected=@{
            'build/profiles/game-skeleton-v1.props'='d2c30c3f3ec9b36d53d2552f49b45c21b29298b2919f08eea672a62d44057ea9'
            'build/scene-window.props'='b3d30a5ef1a2be63ca58c252bd7ae8b1c19ff02e57be91fa6fdc4be49c7b91ea'
            'build/Engine.BinarySdk.props'='45f8e42158dbacb0613d14dafe10ef3ac0826fa494e3e8c03e534a358ae132c0'
            'NuGet.Config'='77e356fedbd427d633fa15e5fb995a7c6fc2e10ce7b02abce88220dcf337d446'
        }
        foreach($name in $expected.Keys){if((Get-FileHash -LiteralPath (Join-Path $sdk $name) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected[$name]){return $false}}
        foreach($name in @('Directory.Build.props','Directory.Build.targets')){if([IO.File]::ReadAllText((Join-Path $game $name)).Trim() -cne '<Project />'){return $false}}
        for($parent=$game;$parent;$parent=[IO.Path]::GetDirectoryName($parent)){if([IO.File]::Exists((Join-Path $parent 'Directory.Packages.props'))){return $false}}
        if(-not [IO.File]::Exists((Join-Path $game 'packages.binary-coreclr.lock.json'))){return $false}
        if((Get-Item -LiteralPath $projectFile).Length -gt 1048576){return $false}
        $packageDeclarations=@(Get-SkeletonManagedPackageDeclarations $game)
        $projectText=[IO.File]::ReadAllText($projectFile)
        if($packageDeclarations.Count){
            $begin='<!-- DEV_PACKAGES_BEGIN -->';$end='<!-- DEV_PACKAGES_END -->'
            $first=$projectText.IndexOf($begin,[StringComparison]::Ordinal);$last=$projectText.IndexOf($end,$first+$begin.Length,[StringComparison]::Ordinal)
            if($first -lt 0 -or $last -lt 0){return $false};$projectText=$projectText.Remove($first,$last+$end.Length-$first)
        }
        [xml]$xml=$projectText
        $rootNodes=$xml.SelectNodes('//EngineBinarySdkRoot');$hashNodes=$xml.SelectNodes('//EngineBinarySdkManifestSha256');$excludeNodes=$xml.SelectNodes('//DefaultItemExcludes')
        if($excludeNodes.Count -eq 2){
            $reserved=$excludeNodes[0];$group=$reserved.ParentNode
            if($reserved.InnerText -cne '$(DefaultItemExcludes);work/**/*;reference/**/*' -or $group.Name -cne 'PropertyGroup' -or $group.Attributes.Count -ne 0 -or $group.ChildNodes.Count -ne 1){return $false}
            [void]$group.ParentNode.RemoveChild($group);$excludeNodes=$xml.SelectNodes('//DefaultItemExcludes')
        }
        $imports=$xml.SelectNodes('/Project/Import');$remove=$xml.SelectNodes('/Project/ItemGroup[not(@Condition)]/Compile[@Remove]')
        if($rootNodes.Count -ne 1 -or $hashNodes.Count -ne 1 -or $excludeNodes.Count -ne 1 -or $imports.Count -ne 1 -or $remove.Count -ne 1){return $false}
        $relative=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/')
        if($rootNodes[0].InnerText -cne ('$(MSBuildProjectDirectory)/'+$relative+'/') -or
           $hashNodes[0].InnerText -cne [string]$manifest.binarySdk.manifestSha256 -or
           $excludeNodes[0].InnerText -cne ('$(DefaultItemExcludes);'+$relative+'/**/*') -or
           $imports[0].GetAttribute('Project') -cne ($relative+'/build/profiles/game-skeleton-v1.props') -or
           $remove[0].GetAttribute('Remove') -cne ($relative+'/**/*.cs')){return $false}
        foreach($node in @($rootNodes[0],$hashNodes[0],$excludeNodes[0])){$node.InnerText='CANONICAL'}
        $imports[0].SetAttribute('Project','CANONICAL');$remove[0].SetAttribute('Remove','CANONICAL')
        return (Get-DevRestoreHash $xml.OuterXml) -ceq '73d3b65bda4bed4e3482430148563942a63ab5aea45c50dac3a8abeefc52cbb0'
    }catch{return $false}
}
function Get-DevRestoreStableStamp {
    $lines=[Collections.Generic.List[string]]::new();$inputs=Get-Inputs
    foreach($key in @($inputs.Keys|Sort-Object -CaseSensitive)){if(-not $key.EndsWith('.cs',[StringComparison]::OrdinalIgnoreCase)){$lines.Add('game:'+ $key+':'+$inputs[$key])}}
    foreach($origin in @($game,(Get-Location).Path)){
        for($parent=[IO.Path]::GetFullPath($origin);$parent;$parent=[IO.Path]::GetDirectoryName($parent)){
            foreach($name in @('global.json','Directory.Packages.props','Directory.Build.props','Directory.Build.targets','NuGet.Config','nuget.config','.editorconfig')){
                $path=Join-Path $parent $name
                if([IO.File]::Exists($path)){
                    if(([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_RESTORE_PROOF_LINK'}
                    $lines.Add('ancestor:'+ $path+':'+(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash)
                }
                else{$lines.Add('absent:'+ $path)}
            }
        }
    }
    $environment=@(Get-ChildItem Env:|ForEach-Object {$name=$_.Name.ToUpperInvariant();$value=[string]$_.Value;[string]$name.Length+':'+$name+[string]$value.Length+':'+$value}|Sort-Object -CaseSensitive)
    $lines.Add('environment:'+ (Get-DevRestoreHash ($environment -join "`n")))
    return Get-DevRestoreHash ($lines -join "`n")
}
function Get-DevRestoreInputStamp {
    $lines=[Collections.Generic.List[string]]::new();$lines.Add('stable:'+ (Get-DevRestoreStableStamp))
    $objectDirectory=Join-Path $game 'obj'
    if(([IO.File]::GetAttributes($objectDirectory) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_RESTORE_PROOF_LINK'}
    foreach($name in @('project.assets.json','project.nuget.cache',($manifest.gameName+'.csproj.nuget.dgspec.json'),($manifest.gameName+'.csproj.nuget.g.props'),($manifest.gameName+'.csproj.nuget.g.targets'))){
        $path=Join-Path $objectDirectory $name
        if(-not [IO.File]::Exists($path) -or (Get-Item -LiteralPath $path).Length -gt 16777216){throw 'GAME_DEV_RESTORE_PROOF_OUTPUT'}
        if(([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_RESTORE_PROOF_LINK'}
        $lines.Add('restore:'+ $name+':'+(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash)
    }
    return Get-DevRestoreHash ($lines -join "`n")
}
function Get-DevRestoreRoots([string]$ObjectDirectory=(Join-Path $game 'obj')) {
    $dotnetPath=if([IO.File]::Exists($Dotnet)){[IO.Path]::GetFullPath($Dotnet)}else{(Get-Command $Dotnet -CommandType Application -ErrorAction Stop).Source}
    $toolRoot=[IO.Path]::GetDirectoryName($dotnetPath)
    if(-not [IO.File]::Exists((Join-Path $toolRoot 'sdk/10.0.401/MSBuild.dll'))){throw 'GAME_DEV_RESTORE_PROOF_SDK'}
    $assetsPath=Join-Path $ObjectDirectory 'project.assets.json';$cachePath=Join-Path $ObjectDirectory 'project.nuget.cache'
    if((Get-Item -LiteralPath $assetsPath).Length -gt 16777216 -or (Get-Item -LiteralPath $cachePath).Length -gt 16777216){throw 'GAME_DEV_RESTORE_PROOF_OUTPUT'}
    $assets=Get-Content -LiteralPath $assetsPath -Raw|ConvertFrom-Json
    $cache=Get-Content -LiteralPath $cachePath -Raw|ConvertFrom-Json
    if(-not $cache.success -or -not $cache.expectedPackageFiles -or -not $assets.packageFolders){throw 'GAME_DEV_RESTORE_PROOF_PACKAGES'}
    $folders=@($assets.packageFolders.PSObject.Properties.Name|ForEach-Object {[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($_))+[IO.Path]::DirectorySeparatorChar})
    $roots=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$null=$roots.Add($toolRoot)
    foreach($entry in $cache.expectedPackageFiles){
        if($entry -isnot [string] -or -not [IO.Path]::IsPathFullyQualified($entry) -or -not $entry.EndsWith('.nupkg.sha512',[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_RESTORE_PROOF_PACKAGE_PATH'}
        $full=[IO.Path]::GetFullPath($entry);if(-not [IO.File]::Exists($full) -or @($folders|Where-Object {$full.StartsWith($_,[StringComparison]::OrdinalIgnoreCase)}).Count -ne 1){throw 'GAME_DEV_RESTORE_PROOF_PACKAGE_PATH'}
        $null=$roots.Add([IO.Path]::GetDirectoryName($full))
    }
    return @($roots|Sort-Object -CaseSensitive)
}
function Test-DevRestoreProof {
    if(-not $script:devRestoreProof){return $false}
    try{
        if(-not(Test-DevRestoreStandardProject) -or (Get-DevRestoreInputStamp) -cne $script:devRestoreProof.inputStamp){return $false}
        return $script:devRestoreProof.inventory.Matches()
    }catch{return $false}
}
function New-DevRestoreProof([string[]]$restoreArguments){
    if(-not(Test-DevRestoreStandardProject)){return}
    $inventory=$null;$verificationFailed=$false
    try{
        $roots=@(Get-DevRestoreRoots)
        $serverDll=if($DevToolsDirectory){Join-Path $tools 'build-server/Engine.SkeletonBuildServer.dll'}else{Join-Path $sdk 'tools/skeleton-build-server/Engine.SkeletonBuildServer.dll'}
        if(-not [IO.File]::Exists($serverDll)){throw 'GAME_DEV_RESTORE_PROOF_TOOL'}
        $assembly=[Reflection.Assembly]::LoadFrom($serverDll);$inventoryType=$assembly.GetType('Engine.SkeletonBuildServer.RestoreInventory',$true)
        $parameters=[object[]]::new(1);$parameters[0]=[string[]]$roots
        $inventory=$inventoryType.GetMethod('Acquire').Invoke($null,$parameters)
        $before=Get-DevRestoreStableStamp
        $verified=@($restoreArguments|Where-Object {$_ -cne '--locked-mode'})+@('--locked-mode')
        & $Dotnet @verified | Out-Host
        if($LASTEXITCODE -ne 0){$verificationFailed=$true;throw "GAME_DEV_RESTORE_PROOF_VERIFY: exit $LASTEXITCODE"}
        # Restore may rewrite its own files; the post-restore stamp is authoritative.
        # Game/config/environment inputs and locked package/tool files must remain stable.
        if(-not $inventory.Matches() -or (Get-DevRestoreStableStamp) -cne $before -or -not(Test-DevRestoreStandardProject)){throw 'GAME_DEV_RESTORE_PROOF_CHANGED'}
        $after=Get-DevRestoreInputStamp
        $script:devRestoreProof=@{inventory=$inventory;inputStamp=$after}
        Write-Host ('GAME_DEV_RESTORE_PROOF_READY: locked files='+$inventory.Count)
    }catch{
        if($inventory){$inventory.Dispose()}
        if($verificationFailed){throw}
        Write-Warning ('GAME_DEV_RESTORE_PROOF_UNAVAILABLE: '+$_.Exception.Message+'; subsequent builds use locked restore.')
    }
}
