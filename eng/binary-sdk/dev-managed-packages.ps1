#Requires -Version 7
# Development-only closure verification. The caller must independently validate
# and hold the SDK receipt, project inputs, assets and lock files throughout.
function Get-SkeletonVerifiedManagedClosure {
    param([Parameter(Mandatory)]$Assets,[Parameter(Mandatory)]$Lock,[Parameter(Mandatory)][object[]]$Declarations,
          [Parameter(Mandatory)][string]$PackageFolder,[Parameter(Mandatory)][string]$Feed,
          [Parameter(Mandatory)]$Inventory,[hashtable]$SharedVersions=@{})
    $packages=$Lock.dependencies.'net10.0';$target=$Assets.targets.'net10.0';$ridTarget=$Assets.targets.'net10.0/win-x64'
    if(-not $packages -or -not $target -or -not $Assets.libraries){throw 'GAME_DEV_PACKAGE_GRAPH'}
    if(-not $ridTarget){throw 'GAME_DEV_PACKAGE_RID_MISSING'}
    $root=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PackageFolder))+[IO.Path]::DirectorySeparatorChar
    $feedRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Feed))+[IO.Path]::DirectorySeparatorChar
    $queue=[Collections.Generic.Queue[string]]::new();$versions=@{};$pending=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($declaration in $Declarations){
        $id=[string]$declaration.id;$version=[string]$declaration.version
        if($id -notmatch '^[A-Za-z0-9_.-]+$' -or $version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$'){throw 'GAME_DEV_PACKAGE_DECLARATION'}
        $entry=$packages.PSObject.Properties[$id];if(-not $entry -or $entry.Value.type -cne 'Direct' -or [string]$entry.Value.resolved -ine $version){throw "GAME_DEV_PACKAGE_LOCK: $id"}
        if(-not $pending.Add($id)){throw 'GAME_DEV_PACKAGE_DUPLICATE'};$queue.Enqueue($id)
    }
    $assemblies=@{};$resultPackages=[Collections.Generic.List[object]]::new()
    while($queue.Count){
        $id=$queue.Dequeue();$entry=$packages.PSObject.Properties[$id];if(-not $entry){throw "GAME_DEV_PACKAGE_LOCK: $id"}
        $locked=$entry.Value;$version=[string]$locked.resolved
        if($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$'){throw "GAME_DEV_PACKAGE_VERSION: $id"}
        if($versions.ContainsKey($id)){if($versions[$id] -ine $version){throw "GAME_DEV_PACKAGE_VERSION_CONFLICT: $id"};continue};$versions[$id]=$version
        $key=$id+'/'+$version;$library=$Assets.libraries.PSObject.Properties[$key];$asset=$target.PSObject.Properties[$key]
        if(-not $library -or -not $asset -or $library.Value.type -cne 'package' -or $asset.Value.type -cne 'package' -or
           -not $locked.contentHash -or [string]$locked.contentHash -cne [string]$library.Value.sha512){throw "GAME_DEV_PACKAGE_LOCK: $key"}
        $lockDependencies=@(if($locked.dependencies){$locked.dependencies.PSObject.Properties.Name})
        $assetDependencies=@(if($asset.Value.dependencies){$asset.Value.dependencies.PSObject.Properties.Name})
        if($lockDependencies.Count -ne $assetDependencies.Count -or @($lockDependencies|Where-Object {$_ -notin $assetDependencies}).Count){throw "GAME_DEV_PACKAGE_DEPENDENCIES: $key"}
        foreach($dependency in $lockDependencies){if($dependency -notmatch '^[A-Za-z0-9_.-]+$'){throw "GAME_DEV_PACKAGE_DEPENDENCIES: $key"};if($pending.Add($dependency)){$queue.Enqueue($dependency)}}
        if($SharedVersions.ContainsKey($id)){
            if([string]$SharedVersions[$id] -ine $version){throw "GAME_DEV_PACKAGE_SHARED_VERSION: $key"}
            continue
        }
        $rid=$ridTarget.PSObject.Properties[$key];if(-not $rid){throw "GAME_DEV_PACKAGE_RID: $key"}
        $baseJson=ConvertTo-Json -InputObject $asset.Value -Depth 32 -Compress;$ridJson=ConvertTo-Json -InputObject $rid.Value -Depth 32 -Compress
        if($baseJson -cne $ridJson){throw "GAME_DEV_PACKAGE_RID: $key"}
        foreach($section in @('native','runtimeTargets','analyzers','contentFiles')){
            if($asset.Value.PSObject.Properties.Name -ccontains $section){throw "GAME_DEV_PACKAGE_UNSUPPORTED_ASSET: $key $section"}
        }
        foreach($section in @('build','buildTransitive','buildMultiTargeting')){
            $node=$asset.Value.PSObject.Properties[$section]
            if($node -and @($node.Value.PSObject.Properties.Name|Where-Object {-not $_.EndsWith('/_._',[StringComparison]::Ordinal)}).Count){throw "GAME_DEV_PACKAGE_UNSUPPORTED_ASSET: $key $section"}
        }
        if(@($library.Value.files|Where-Object {$_ -match '^(analyzers|build|buildTransitive|buildMultiTargeting|contentFiles)/' -and -not $_.EndsWith('/_._',[StringComparison]::Ordinal)}).Count){throw "GAME_DEV_PACKAGE_UNSUPPORTED_ASSET: $key build"}
        $compile=@($asset.Value.compile.PSObject.Properties.Name);$runtime=@($asset.Value.runtime.PSObject.Properties.Name)
        if($compile.Count -ne $runtime.Count -or @($compile|Where-Object {$_ -cnotin $runtime}).Count -or @($runtime|Where-Object {$_ -notmatch '^lib/[^/]+/[^/]+\.dll$'}).Count){throw "GAME_DEV_PACKAGE_COMPILE_RUNTIME: $key"}
        $relative=[string]$library.Value.path
        if($relative -cne ($id.ToLowerInvariant()+'/'+$version.ToLowerInvariant())){throw "GAME_DEV_PACKAGE_PATH: $key"}
        $archive=[IO.Path]::GetFullPath((Join-Path $feedRoot ($id.ToLowerInvariant()+'.'+$version.ToLowerInvariant()+'.nupkg')))
        if(-not $archive.StartsWith($feedRoot,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($archive)){throw "GAME_DEV_PACKAGE_NOT_IN_FIXED_FEED: $key"}
        $file=[IO.File]::Open($archive,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try{
            $contentHash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($file));if($contentHash -cne [string]$locked.contentHash){throw "GAME_DEV_PACKAGE_ARCHIVE_HASH: $key"};$file.Position=0
            $zip=[IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Read,$true)
            try{
                $specs=@($zip.Entries|Where-Object {$_.FullName -notmatch '[/\\]' -and $_.FullName.EndsWith('.nuspec',[StringComparison]::OrdinalIgnoreCase)})
                if($specs.Count -ne 1){throw "GAME_DEV_PACKAGE_NUSPEC: $key"}
                $settings=[Xml.XmlReaderSettings]::new();$settings.DtdProcessing=[Xml.DtdProcessing]::Prohibit;$settings.XmlResolver=$null
                $specStream=$specs[0].Open();try{$reader=[Xml.XmlReader]::Create($specStream,$settings);try{$xml=[Xml.XmlDocument]::new();$xml.XmlResolver=$null;$xml.Load($reader)}finally{$reader.Dispose()}}finally{$specStream.Dispose()}
                $metadata=$xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
                if(-not $metadata){throw "GAME_DEV_PACKAGE_NUSPEC: $key"}
                $specId=$metadata.SelectSingleNode("*[local-name()='id']");$specVersion=$metadata.SelectSingleNode("*[local-name()='version']")
                if(-not $specId -or -not $specVersion -or $specId.InnerText.Trim() -ine $id -or $specVersion.InnerText.Trim() -ine $version){throw "GAME_DEV_PACKAGE_NUSPEC: $key"}
                foreach($relativeDll in $runtime){
                    $dll=[IO.Path]::GetFullPath((Join-Path $root ($relative+'/'+$relativeDll)))
                    if(-not $dll.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) -or -not $Inventory.ContainsFile($dll)){throw "GAME_DEV_PACKAGE_NOT_LOCKED: $key $relativeDll"}
                    $entries=@($zip.Entries|Where-Object {$_.FullName -ceq $relativeDll});if($entries.Count -ne 1){throw "GAME_DEV_PACKAGE_CONTENT: $key $relativeDll"};$zipEntry=$entries[0]
                    if($zipEntry.Length -ne (Get-Item -LiteralPath $dll).Length){throw "GAME_DEV_PACKAGE_CONTENT: $key $relativeDll"}
                    $cached=[IO.File]::Open($dll,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
                    try{$hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($cached))}finally{$cached.Dispose()}
                    $zipped=$zipEntry.Open();try{$archiveHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($zipped))}finally{$zipped.Dispose()}
                    if($hash -cne $archiveHash){throw "GAME_DEV_PACKAGE_CONTENT: $key $relativeDll"}
                    if($assemblies.ContainsKey($dll)){throw 'GAME_DEV_PACKAGE_DUPLICATE_ASSET'};$assemblies[$dll]=$hash
                }
            }finally{$zip.Dispose()}
        }finally{$file.Dispose()}
        $resultPackages.Add([pscustomobject]@{id=$id;version=$version;contentHash=[string]$locked.contentHash})
    }
    if(-not $Inventory.Matches()){throw 'GAME_DEV_PACKAGE_INVENTORY_CHANGED'}
    return [pscustomobject]@{assemblies=$assemblies;packages=@($resultPackages)}
}
