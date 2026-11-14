#Requires -Version 7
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
    $localGroup='<PropertyGroup><RestoreAdditionalProjectSources>$(MSBuildProjectDirectory)/packages</RestoreAdditionalProjectSources></PropertyGroup>'
    $pattern='^\s*<ItemGroup>\s*(?<refs>(?:<PackageReference Include="[A-Za-z0-9_.-]+" Version="[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?"\s*/>\s*)+)</ItemGroup>\s*(?<local>'+[regex]::Escape($localGroup)+')?\s*$'
    $parsed=[regex]::Match($segment,$pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if(-not $parsed.Success){throw 'GAME_DEV_PACKAGE_DECLARATION'}
    $items=[regex]::Matches($parsed.Groups['refs'].Value,'<PackageReference Include="(?<id>[A-Za-z0-9_.-]+)" Version="(?<version>[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?)"\s*/>')
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($item in $items){$id=$item.Groups['id'].Value;if(-not $seen.Add($id)){throw 'GAME_DEV_PACKAGE_DUPLICATE'};[pscustomobject]@{id=$id;version=$item.Groups['version'].Value;localSource=$parsed.Groups['local'].Success}}
}
# The standard product check remains strict. The development check repeats the
# same file-presence and hash rules, with only the separately validated marked
# package group admitted for the one generated project.
function Assert-DevSkeletonFixedBuildInputs([string]$Game) {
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
        if($relative -match '^(work|reference)/'){continue}
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Extension -in @('.csproj','.props','.targets') -or $file.Name -in @('global.json','NuGet.Config')){
            $entry=@($manifest.files|Where-Object path -CEQ $relative)
            if($entry.Count -ne 1){throw "GAME_DEV_REBUILD_REQUIRED: $relative; rebuild and restart changed build inputs explicitly."}
            if((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ine $entry[0].sha256){
                if($relative -ceq ([string]$manifest.gameName+'.csproj')){Get-SkeletonManagedPackageDeclarations $Game|Out-Null;continue}
                throw "GAME_DEV_REBUILD_REQUIRED: $relative; rebuild and restart changed build inputs explicitly."
            }
        }
    }
}
function Get-DevPackageArchiveIdentity([string]$Path) {
    if(-not [IO.Path]::IsPathFullyQualified($Path)){throw 'GAME_DEV_PACKAGE_ARCHIVE_PATH'}
    $full=[IO.Path]::GetFullPath($Path)
    if(-not [IO.File]::Exists($full) -or [IO.Path]::GetExtension($full) -ine '.nupkg' -or
       (([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'GAME_DEV_PACKAGE_ARCHIVE_PATH'}
    $stream=[IO.File]::Open($full,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        if($stream.Length -le 0 -or $stream.Length -gt 536870912){throw 'GAME_DEV_PACKAGE_ARCHIVE_SIZE'}
        $hash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream));$stream.Position=0
        $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try{
            if($zip.Entries.Count -gt 16384){throw 'GAME_DEV_PACKAGE_ARCHIVE_BOUNDS'}
            $specs=@($zip.Entries|Where-Object {$_.FullName -notmatch '[/\\]' -and $_.FullName.EndsWith('.nuspec',[StringComparison]::OrdinalIgnoreCase)})
            if($specs.Count -ne 1){throw 'GAME_DEV_PACKAGE_NUSPEC'}
            $settings=[Xml.XmlReaderSettings]::new();$settings.DtdProcessing=[Xml.DtdProcessing]::Prohibit;$settings.XmlResolver=$null;$settings.MaxCharactersInDocument=1048576
            $specStream=$specs[0].Open();try{$reader=[Xml.XmlReader]::Create($specStream,$settings);try{$xml=[Xml.XmlDocument]::new();$xml.XmlResolver=$null;$xml.Load($reader)}finally{$reader.Dispose()}}finally{$specStream.Dispose()}
            $metadata=$xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
            if(-not $metadata){throw 'GAME_DEV_PACKAGE_NUSPEC'}
            $idNode=$metadata.SelectSingleNode("*[local-name()='id']");$versionNode=$metadata.SelectSingleNode("*[local-name()='version']")
            if(-not $idNode -or -not $versionNode){throw 'GAME_DEV_PACKAGE_NUSPEC'}
            $id=$idNode.InnerText.Trim();$version=$versionNode.InnerText.Trim()
            if($id -notmatch '^[A-Za-z0-9]+(?:[A-Za-z0-9_.-]*[A-Za-z0-9])?$' -or $version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$'){throw 'GAME_DEV_PACKAGE_NUSPEC'}
            return [pscustomobject]@{path=$full;id=$id;version=$version;contentHash=$hash;bytes=$stream.Length}
        }finally{$zip.Dispose()}
    }finally{$stream.Dispose()}
}
# Development-only closure verification. The caller must independently validate
# and hold the SDK receipt, project inputs, assets and lock files throughout.
function Get-SkeletonVerifiedManagedClosure {
    param([Parameter(Mandatory)]$Assets,[Parameter(Mandatory)]$Lock,[Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Declarations,
          [Parameter(Mandatory)][string]$PackageFolder,[Parameter(Mandatory)][string]$Feed,
          [Parameter(Mandatory)]$Inventory,[hashtable]$SharedVersions=@{},[string]$LocalFeed='',[hashtable]$LocalArchiveHashes=@{})
    $packages=$Lock.dependencies.'net10.0';$target=$Assets.targets.'net10.0';$ridTarget=$Assets.targets.'net10.0/win-x64'
    if(-not $packages -or -not $target -or -not $Assets.libraries){throw 'GAME_DEV_PACKAGE_GRAPH'}
    if(-not $ridTarget){throw 'GAME_DEV_PACKAGE_RID_MISSING'}
    $root=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PackageFolder))+[IO.Path]::DirectorySeparatorChar
    $feedRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Feed))+[IO.Path]::DirectorySeparatorChar
    $localRoot=if($LocalFeed){[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($LocalFeed))+[IO.Path]::DirectorySeparatorChar}else{$null}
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
        $archiveName=$id.ToLowerInvariant()+'.'+$version.ToLowerInvariant()+'.nupkg';$archives=[Collections.Generic.List[string]]::new()
        foreach($sourceRoot in @($feedRoot,$localRoot)){
            if(-not $sourceRoot){continue};$candidate=[IO.Path]::GetFullPath((Join-Path $sourceRoot $archiveName))
            if(-not $candidate.StartsWith($sourceRoot,[StringComparison]::OrdinalIgnoreCase)){throw "GAME_DEV_PACKAGE_PATH: $key"}
            if(-not [IO.File]::Exists($candidate)){continue}
            if($localRoot -and $sourceRoot -ceq $localRoot -and (-not $LocalArchiveHashes.ContainsKey($candidate) -or [string]$LocalArchiveHashes[$candidate] -cne [string]$locked.contentHash)){throw "GAME_DEV_PACKAGE_LOCAL_NOT_LOCKED: $key"}
            $candidateStream=[IO.File]::Open($candidate,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            try{$candidateHash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($candidateStream))}finally{$candidateStream.Dispose()}
            if($candidateHash -cne [string]$locked.contentHash){throw "GAME_DEV_PACKAGE_ARCHIVE_HASH: $key"};$archives.Add($candidate)
        }
        if(-not $archives.Count){throw "GAME_DEV_PACKAGE_NOT_IN_FEEDS: $key"};$archive=$archives[0]
        $file=[IO.File]::Open($archive,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try{
            $contentHash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($file));if($contentHash -cne [string]$locked.contentHash){throw "GAME_DEV_PACKAGE_ARCHIVE_HASH: $key"};$file.Position=0
            $zip=[IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Read,$true)
            try{
                if($zip.Entries.Count -gt 16384){throw 'GAME_DEV_PACKAGE_ARCHIVE_BOUNDS'}
                $specs=@($zip.Entries|Where-Object {$_.FullName -notmatch '[/\\]' -and $_.FullName.EndsWith('.nuspec',[StringComparison]::OrdinalIgnoreCase)})
                if($specs.Count -ne 1){throw "GAME_DEV_PACKAGE_NUSPEC: $key"}
                $settings=[Xml.XmlReaderSettings]::new();$settings.DtdProcessing=[Xml.DtdProcessing]::Prohibit;$settings.XmlResolver=$null;$settings.MaxCharactersInDocument=1048576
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

# Builds a temporary lock and restore output inside the development session.
# No game lock is changed until the caller has verified and accepted the proof.
# The SDK receipt and all input hashes are still checked by the caller.
function New-DevManagedNativeLock($CoreLock,[string]$Directory) {
    $oldPath=Join-Path $game 'packages.binary-nativeaot.lock.json'
    if(-not [IO.File]::Exists($oldPath)){return $null}
    foreach($location in @($game,$session)){
        $free=([IO.DriveInfo]::new([IO.Path]::GetPathRoot([IO.Path]::GetFullPath($location)))).AvailableFreeSpace
        if($free -lt 20GB){throw 'STORAGE_LOW: the existing 20 GiB reserve is required before NativeAOT locked restore.'}
    }
    if((Get-Item -LiteralPath $oldPath).Length -gt 16777216 -or (([IO.File]::GetAttributes($oldPath) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'GAME_DEV_PACKAGE_NATIVE_LOCK'}
    $native=Get-Content -LiteralPath $oldPath -Raw|ConvertFrom-Json -AsHashtable
    if($native.version -ne 1 -or $CoreLock.version -ne 1 -or -not $native.dependencies['net10.0'] -or -not $CoreLock.dependencies.'net10.0'){throw 'GAME_DEV_PACKAGE_NATIVE_LOCK'}
    $original=ConvertTo-Json -InputObject $native -Depth 64 -Compress
    foreach($entry in $CoreLock.dependencies.'net10.0'.PSObject.Properties){
        if($native.dependencies['net10.0'].ContainsKey($entry.Name)){
            $old=$native.dependencies['net10.0'][$entry.Name]
            if([string]$old.resolved -ine [string]$entry.Value.resolved -or [string]$old.contentHash -cne [string]$entry.Value.contentHash){throw "GAME_DEV_PACKAGE_NATIVE_LOCK_VERSION: $($entry.Name)"}
        }
        $native.dependencies['net10.0'][$entry.Name]=($entry.Value|ConvertTo-Json -Depth 64|ConvertFrom-Json -AsHashtable)
    }
    $path=Join-Path $Directory 'native-packages.lock.json';$artifacts=Join-Path $Directory 'native-artifacts'
    [IO.File]::WriteAllText($path,($native|ConvertTo-Json -Depth 64),[Text.UTF8Encoding]::new($false))
    if((Get-Item -LiteralPath $path).Length -gt 16777216){throw 'GAME_DEV_PACKAGE_NATIVE_LOCK'}
    $hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $arguments=@('restore',$projectFile,'-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:PublishAot=true',('-p:NuGetLockFilePath='+$path),'--configfile',(Join-Path $sdk 'NuGet.Config'),'--artifacts-path',$artifacts,'-p:NuGetAudit=false','--locked-mode')
    & $Dotnet @arguments | Out-Host
    if($LASTEXITCODE -ne 0){throw "GAME_DEV_PACKAGE_NATIVE_LOCKED_RESTORE: exit $LASTEXITCODE; accepted process remains active."}
    if(-not [IO.File]::Exists($path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $hash){throw 'GAME_DEV_PACKAGE_NATIVE_LOCK_CHANGED'}
    if((ConvertTo-Json -InputObject $native -Depth 64 -Compress) -ceq $original){return $null}
    return ,[IO.File]::ReadAllBytes($path)
}
function New-DevManagedPackageEvidence([object[]]$Declarations,[hashtable]$SharedVersions,[switch]$UpdateNativeLock) {
    if(-not (Test-DevRestoreStandardProject)){throw 'GAME_DEV_PACKAGE_PROJECT_PROOF'}
    foreach($path in @($game,$session)){
        $free=([IO.DriveInfo]::new([IO.Path]::GetPathRoot([IO.Path]::GetFullPath($path)))).AvailableFreeSpace
        if($free -lt 20GB){throw 'STORAGE_LOW: the existing 20 GiB reserve is required before package restore.'}
    }
    $oldLockPath=Join-Path $game 'packages.binary-coreclr.lock.json'
    if(-not [IO.File]::Exists($oldLockPath)){throw 'GAME_DEV_PACKAGE_OLD_LOCK_MISSING'}
    $oldLock=Get-Content -LiteralPath $oldLockPath -Raw|ConvertFrom-Json
    $directory=New-DevPath 'package-restore';$null=New-Item -ItemType Directory -Path $directory
    $tempLock=Join-Path $directory 'packages.lock.json';$artifacts=Join-Path $directory 'artifacts'
    $restoreArguments=@('restore',$projectFile,'-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:PublishAot=false',('-p:NuGetLockFilePath='+$tempLock),'--configfile',(Join-Path $sdk 'NuGet.Config'),'--artifacts-path',$artifacts,'-p:NuGetAudit=false')
    $inventory=$null;$handles=[Collections.Generic.List[IO.FileStream]]::new();$localHashes=@{};$localFeed=''
    try{
        $usesLocal=@($Declarations|Where-Object {$_.localSource}).Count -gt 0
        if($usesLocal){
            if(@($Declarations|Where-Object {-not $_.localSource}).Count){throw 'GAME_DEV_PACKAGE_DECLARATION'}
            $localFeed=Join-Path $game 'packages'
            if(-not [IO.Directory]::Exists($localFeed) -or (([IO.File]::GetAttributes($localFeed) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'GAME_DEV_PACKAGE_LOCAL_PATH'}
            $localFiles=@(Get-ChildItem -LiteralPath $localFeed -Force)
            if($localFiles.Count -gt 8192){throw 'GAME_DEV_PACKAGE_LOCAL_BOUNDS'}
            [long]$localBytes=0
            foreach($entry in $localFiles){
                if($entry.PSIsContainer -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $entry.Extension -ine '.nupkg' -or $entry.Length -gt 536870912){throw 'GAME_DEV_PACKAGE_LOCAL_PATH'}
                $localBytes += [long]$entry.Length;if($localBytes -gt 2147483648){throw 'GAME_DEV_PACKAGE_LOCAL_BOUNDS'}
                $stream=[IO.File]::Open($entry.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read);$handles.Add($stream)
                $localHashes[[IO.Path]::GetFullPath($entry.FullName)]=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream));$stream.Position=0
            }
        }
        $before=Get-DevRestoreStableStamp
        & $Dotnet @restoreArguments --force-evaluate | Out-Host
        if($LASTEXITCODE -ne 0){throw "GAME_DEV_PACKAGE_RESTORE: exit $LASTEXITCODE; accepted process remains active."}
        $generated=Get-Content -LiteralPath $tempLock -Raw|ConvertFrom-Json
        foreach($item in $oldLock.dependencies.'net10.0'.PSObject.Properties){
            $next=$generated.dependencies.'net10.0'.PSObject.Properties[$item.Name]
            if(-not $next -or [string]$next.Value.resolved -ine [string]$item.Value.resolved -or [string]$next.Value.contentHash -cne [string]$item.Value.contentHash){throw "GAME_DEV_PACKAGE_EXISTING_LOCK_CHANGED: $($item.Name)"}
        }
        $objectDirectory=Join-Path (Join-Path $artifacts 'obj') ([string]$manifest.gameName)
        $roots=@(Get-DevRestoreRoots $objectDirectory)
        $serverDll=if($DevToolsDirectory){Join-Path $tools 'build-server/Engine.SkeletonBuildServer.dll'}else{Join-Path $sdk 'tools/skeleton-build-server/Engine.SkeletonBuildServer.dll'}
        if(-not [IO.File]::Exists($serverDll)){throw 'GAME_DEV_PACKAGE_PROOF_TOOL'}
        $assembly=[Reflection.Assembly]::LoadFrom($serverDll);$inventoryType=$assembly.GetType('Engine.SkeletonBuildServer.RestoreInventory',$true)
        $parameters=[object[]]::new(1);$parameters[0]=[string[]]$roots
        $inventory=$inventoryType.GetMethod('Acquire').Invoke($null,$parameters)
        if(-not $inventory.PSObject.Methods['ContainsFile']){throw 'GAME_DEV_PACKAGE_PROOF_TOOL'}
        if($inventory.Count+$localHashes.Count -gt 8192){throw 'GAME_DEV_RESTORE_PROOF_BOUNDS'}
        if($localHashes.Count -and (-not $inventory.PSObject.Properties['EntryCount'] -or $inventory.EntryCount+$localHashes.Count -gt 16384)){throw 'GAME_DEV_RESTORE_PROOF_BOUNDS'}
        & $Dotnet @restoreArguments --locked-mode | Out-Host
        if($LASTEXITCODE -ne 0){throw "GAME_DEV_PACKAGE_LOCKED_RESTORE: exit $LASTEXITCODE"}
        if(-not $inventory.Matches() -or (Get-DevRestoreStableStamp) -cne $before -or -not (Test-DevRestoreStandardProject)){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
        $assetsPath=Join-Path $objectDirectory 'project.assets.json';$cachePath=Join-Path $objectDirectory 'project.nuget.cache'
        foreach($path in @($tempLock,$assetsPath,$cachePath)){
            if(-not [IO.File]::Exists($path) -or (Get-Item -LiteralPath $path).Length -gt 16777216 -or (([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -ne 0)){throw 'GAME_DEV_PACKAGE_RESTORE_OUTPUT'}
            $handles.Add([IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
        }
        $assets=Get-Content -LiteralPath $assetsPath -Raw|ConvertFrom-Json;$locked=Get-Content -LiteralPath $tempLock -Raw|ConvertFrom-Json
        $folders=@($assets.packageFolders.PSObject.Properties.Name);if($folders.Count -ne 1){throw 'GAME_DEV_PACKAGE_FOLDERS'}
        $closure=Get-SkeletonVerifiedManagedClosure -Assets $assets -Lock $locked -Declarations $Declarations -PackageFolder $folders[0] -Feed (Join-Path $sdk 'packages') -Inventory $inventory -SharedVersions $SharedVersions -LocalFeed $localFeed -LocalArchiveHashes $localHashes
        $nativeLockBytes=$null
        if($UpdateNativeLock){$nativeLockBytes=New-DevManagedNativeLock -CoreLock $locked -Directory $directory}
        if(-not $inventory.Matches() -or (Get-DevRestoreStableStamp) -cne $before){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
        return @{inventory=$inventory;handles=$handles;closure=$closure;lockBytes=[IO.File]::ReadAllBytes($tempLock);nativeLockBytes=$nativeLockBytes;inputStamp=$before}
    }catch{foreach($handle in $handles){$handle.Dispose()};if($inventory){$inventory.Dispose()};throw}
}
function Close-DevManagedPackageEvidence($Evidence) {
    if(-not $Evidence){return};foreach($handle in $Evidence.handles){$handle.Dispose()};$Evidence.inventory.Dispose()
}
