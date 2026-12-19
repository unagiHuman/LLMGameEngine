# Fixed Console Sample/SDK profile only. Dot-source after the existing cache
# helper and adapter function definitions. This file performs no work on import.
# Engine IL is compiled in CoreCLR; Native game publication still owns ILC/link.
$script:DevelopmentEngineBundleHelperPath=$PSCommandPath

function Test-DevelopmentBundleActive([Xml.XmlNode]$Node,[string]$Runtime){
    foreach($taskCondition in $Node.SelectNodes('ancestor-or-self::*[@Condition]')){
        if(-not(Test-EngineBuildCondition ([string]$taskCondition.Condition) $Runtime $true)){return $false}
    }
    return $true
}
function Get-DevelopmentBundlePinnedVersion([string]$Version){
    if($Version -cmatch '^\[(\d+\.\d+\.\d+)\]$'){return $Matches[1]}
    if($Version -cmatch '^\[(\d+\.\d+\.\d+),\s*(\d+\.\d+\.\d+)\]$' -and $Matches[1] -ceq $Matches[2]){return $Matches[1]}
    throw 'BUILD_CACHE_UNSUPPORTED: engine package must use an exact inclusive version.'
}
function Get-DevelopmentBundlePackage([Xml.XmlElement]$Node){
    if([string]$Node.Include -cne 'Silk.NET.Vulkan' -or $Node.HasAttribute('Update') -or $Node.HasAttribute('Remove')){throw 'BUILD_CACHE_UNSUPPORTED: engine package outside the fixed profile.'}
    $taskVersionNodes=@($Node.SelectNodes('Version'))
    if(($Node.HasAttribute('Version') -and $taskVersionNodes.Count) -or $taskVersionNodes.Count -gt 1){throw 'BUILD_CACHE_UNSUPPORTED: ambiguous engine package version.'}
    $taskVersion=if($Node.HasAttribute('Version')){[string]$Node.GetAttribute('Version')}elseif($taskVersionNodes.Count){[string]$taskVersionNodes[0].InnerText}else{''}
    $taskPinned=Get-DevelopmentBundlePinnedVersion $taskVersion
    if($taskPinned -cne '2.23.0'){throw 'BUILD_CACHE_UNSUPPORTED: engine package version outside the fixed profile.'}
    $taskMetadata=[ordered]@{}
    foreach($taskName in @('PrivateAssets','IncludeAssets','ExcludeAssets')){
        $taskNodes=@($Node.SelectNodes($taskName))
        # Moving ownership from an engine project to the game changes the
        # meaning of asset propagation metadata. The current fixed declaration
        # has none; refuse a future variant rather than approximate its graph.
        if($Node.HasAttribute($taskName) -or $taskNodes.Count){throw 'BUILD_CACHE_UNSUPPORTED: engine package propagation metadata requires the original project graph.'}
    }
    foreach($taskChild in $Node.SelectNodes('*')){if($taskChild.Attributes.Count -or $taskChild.SelectNodes('*').Count){throw 'BUILD_CACHE_UNSUPPORTED: conditional engine package metadata.'}}
    [pscustomobject]@{Name=[string]$Node.Include;Version=$taskPinned;Requested=('['+$taskPinned+','+$taskPinned+']');Metadata=$taskMetadata}
}
function Assert-DevelopmentBundleEngineControls([string]$Directory){
    $taskParent=$Directory
    while($taskParent){
        foreach($taskName in @('Directory.Build.props','Directory.Build.targets','Directory.Packages.props')){
            $taskPath=Join-Path $taskParent $taskName
            if(-not(Test-Path -LiteralPath $taskPath -PathType Leaf)){continue}
            [xml]$taskControl=Get-Content -LiteralPath $taskPath -Raw
            Test-EngineBuildDeclaration $taskControl 'CoreCLR' $true
            # Remove only the exact inactive shader-development group from this
            # analysis. Cached bundle builds force that flag false explicitly.
            foreach($taskShaderGroup in @($taskControl.SelectNodes('/Project/PropertyGroup[DefineConstants]'))){
                $taskDefine=$taskShaderGroup.SelectSingleNode('DefineConstants')
                if($taskShaderGroup.Attributes.Count -ne 1 -or [string]$taskShaderGroup.Condition -cne "'`$(EnableShaderDevelopmentWorker)' == 'true' and '`$(PublishAot)' != 'true'" -or $taskShaderGroup.ChildNodes.Count -ne 1 -or $taskDefine.Attributes.Count -ne 0 -or [string]$taskDefine.InnerText -cne '$(DefineConstants);SHADER_DEVELOPMENT_WORKER'){throw 'BUILD_CACHE_UNSUPPORTED: inherited engine compilation constants or assets.'}
                $null=$taskShaderGroup.ParentNode.RemoveChild($taskShaderGroup)
            }
            if($taskControl.SelectNodes('//DefineConstants | //None').Count){throw 'BUILD_CACHE_UNSUPPORTED: inherited engine compilation constants or assets.'}
            foreach($taskNode in $taskControl.SelectNodes('//*')){
                # The one intentional profile difference chooses the committed
                # development lock. It does not alter engine compilation bytes.
                if($taskNode.LocalName -ceq 'NuGetLockFilePath'){
                    $taskKnownCore=[string]$taskNode.InnerText -ceq 'packages.development-coreclr.lock.json' -and [string]$taskNode.Condition -ceq "'`$(EnableGameDevelopment)' == 'true' and '`$(PublishAot)' != 'true'"
                    $taskKnownNative=[string]$taskNode.InnerText -ceq 'packages.development-native.lock.json' -and [string]$taskNode.Condition -ceq "'`$(EnableGameDevelopment)' == 'true' and '`$(PublishAot)' == 'true'"
                    # The macOS port's lock: inactive on Windows, where these cached profiles build.
                    $taskKnownMac=[string]$taskNode.InnerText -ceq 'packages.osx-arm64.lock.json' -and [string]$taskNode.Condition -ceq "'`$(OS)' != 'Windows_NT'"
                    if($taskNode.Attributes.Count -ne 1 -or -not($taskKnownCore -or $taskKnownNative -or $taskKnownMac) -or $taskNode.SelectNodes('ancestor::*[@Condition]').Count){throw 'BUILD_CACHE_UNSUPPORTED: inherited engine lock profile differs from the fixed template.'}
                    continue
                }
                # Inspect only a node's own attributes/text, not descendant XML;
                # otherwise the two allowed lock children taint their parents.
                foreach($taskAttribute in $taskNode.Attributes){if($taskAttribute.Value -imatch '\$\((PublishAot|RuntimeIdentifier)\)'){throw 'BUILD_CACHE_UNSUPPORTED: inherited engine profile-dependent compilation.'}}
                foreach($taskText in $taskNode.ChildNodes | Where-Object { $_.NodeType -in @([Xml.XmlNodeType]::Text,[Xml.XmlNodeType]::CDATA) }){
                    if($taskText.Value -imatch '\$\((PublishAot|RuntimeIdentifier)\)'){throw 'BUILD_CACHE_UNSUPPORTED: inherited engine profile-dependent compilation.'}
                }
            }
        }
        $taskParent=[IO.Path]::GetDirectoryName($taskParent)
    }
}
function Get-DevelopmentBundleDefinition([string]$Root,[xml]$Xml,[string]$MirrorDirectory,[string]$Runtime){
    $taskAllRefs=@($Xml.SelectNodes('/Project/ItemGroup/ProjectReference'))
    $taskGravityNames=@('Engine.Gameplay','Engine.Gameplay.Windows','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Gameplay.Development','Engine.Reload.CoreClr')
    $taskPhysicsNames=@('Engine.Physics.Session','Engine.Rendering.Vulkan','Engine.Development','Engine.Reload.CoreClr')
    $taskSceneNames=@('Engine.Gameplay.Scene','Engine.Rendering.Vulkan')
    $taskWindowNames=@('Engine.Gameplay.Scene','Engine.Platform.Windows','Engine.Rendering.Vulkan')
    $taskScene=$taskAllRefs.Count -eq 2
    $taskWindow=$taskAllRefs.Count -eq 3
    $taskExpected=if($taskAllRefs.Count -eq 6){$taskGravityNames}elseif($taskAllRefs.Count -eq 4){$taskPhysicsNames}elseif($taskScene){$taskSceneNames}elseif($taskWindow){$taskWindowNames}else{throw 'BUILD_CACHE_UNSUPPORTED: unknown direct engine graph.'}
    $taskAllNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $taskActive=[Collections.Generic.List[string]]::new()
    foreach($taskRef in $taskAllRefs){
        if($taskRef.SelectNodes('*').Count -or @($taskRef.Attributes | Where-Object Name -CNotIn @('Include','Condition')).Count){throw 'BUILD_CACHE_UNSUPPORTED: engine reference metadata.'}
        $taskInclude=[string]$taskRef.Include
        if($taskInclude -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: dynamic engine reference.'}
        $taskPath=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($taskInclude)){$taskInclude}else{Join-Path $MirrorDirectory $taskInclude}))
        $taskName=[IO.Path]::GetFileNameWithoutExtension($taskPath)
        if($taskName -cnotin $taskExpected -or $taskPath -ine (Join-Path $Root ('src/'+$taskName+'/'+$taskName+'.csproj')) -or -not $taskAllNames.Add($taskName)){throw 'BUILD_CACHE_UNSUPPORTED: unknown fixed engine reference.'}
        if(Test-DevelopmentBundleActive $taskRef $Runtime){$taskActive.Add($taskPath)}
    }
    if($taskAllNames.Count -ne $taskExpected.Count){throw 'BUILD_CACHE_UNSUPPORTED: incomplete fixed engine references.'}
    $taskExpectedActive=if($Runtime -ceq 'CoreCLR'){$taskExpected}else{@($taskExpected | Where-Object {$_ -cne 'Engine.Reload.CoreClr'})}
    if($taskActive.Count -ne $taskExpectedActive.Count -or @($taskActive | Where-Object {[IO.Path]::GetFileNameWithoutExtension($_) -cnotin $taskExpectedActive}).Count){throw 'BUILD_CACHE_UNSUPPORTED: altered development engine reference conditions.'}
    $taskActive.Sort([StringComparer]::Ordinal)
    $taskAllowed=@('Engine.Core','Engine.Contracts','Engine.Gameplay','Engine.Gameplay.Windows','Engine.Gameplay.Development','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Physics','Engine.Physics.Session','Engine.Simulation','Engine.Development','Engine.Reload','Engine.Reload.CoreClr')
    if($taskScene -or $taskWindow){$taskAllowed+=@('Engine.Assets','Engine.Gameplay.Scene')}
    if($taskWindow){$taskAllowed+=@('Engine.Platform.Windows')}
    $taskSeen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskQueue=[Collections.Generic.Queue[string]]::new();foreach($taskPath in $taskActive){$taskQueue.Enqueue($taskPath)}
    $taskProjects=[Collections.Generic.List[object]]::new();$taskPackages=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    while($taskQueue.Count){
        $taskPath=$taskQueue.Dequeue();if(-not $taskSeen.Add($taskPath)){continue}
        $taskName=[IO.Path]::GetFileNameWithoutExtension($taskPath);$taskDirectory=[IO.Path]::GetDirectoryName($taskPath)
        if($taskName -cnotin $taskAllowed -or $taskPath -ine (Join-Path $Root ('src/'+$taskName+'/'+$taskName+'.csproj'))){throw 'BUILD_CACHE_UNSUPPORTED: engine closure escaped its fixed projects.'}
        if($Runtime -ceq 'NativeAOT' -and $taskName -ceq 'Engine.Reload.CoreClr'){throw 'BUILD_CACHE_UNSUPPORTED: CoreCLR reload cannot enter a Native bundle.'}
        Assert-EngineBuildDirectory $taskDirectory $Root
        Assert-DevelopmentBundleEngineControls $taskDirectory
        [xml]$taskEngineXml=Get-Content -LiteralPath $taskPath -Raw
        Test-EngineBuildDeclaration $taskEngineXml 'CoreCLR' $true
        if($taskEngineXml.SelectNodes('/Project/ItemGroup/Content | /Project/ItemGroup/None').Count){throw 'BUILD_CACHE_UNSUPPORTED: engine distribution assets require explicit bundle propagation.'}
        # Core-built IL is shared only where the engine has no Native conditional
        # compilation or project graph. Reload.CoreClr is a separate Core-only exe.
        # lock選択だけのRuntime条件はCompileを変えない。その他の条件は従来どおり拒否する。
        $taskCompilationXml=$taskEngineXml.Clone()
        foreach($taskLockNode in @($taskCompilationXml.SelectNodes('//NuGetLockFilePath'))){
            if([string]$taskLockNode.InnerText -ceq 'packages.source-coreclr.lock.json' -and [string]$taskLockNode.Condition -ceq "'`$(EnableGameDevelopment)' != 'true' and '`$(PublishAot)' != 'true'" -and $taskLockNode.Attributes.Count -eq 1 -and -not $taskLockNode.SelectNodes('ancestor::*[@Condition]').Count){$null=$taskLockNode.ParentNode.RemoveChild($taskLockNode)}
        }
        if($taskName -cne 'Engine.Reload.CoreClr' -and ($taskCompilationXml.OuterXml -imatch '\$\((PublishAot|RuntimeIdentifier)\)' -or @($taskEngineXml.SelectNodes('//DefineConstants')).Count)){throw 'BUILD_CACHE_UNSUPPORTED: engine IL depends on the publication profile.'}
        foreach($taskAssemblyName in $taskEngineXml.SelectNodes('//AssemblyName | //TargetName')){throw 'BUILD_CACHE_UNSUPPORTED: custom engine assembly name.'}
        foreach($taskRef in $taskEngineXml.SelectNodes('/Project/ItemGroup/ProjectReference')){
            if(-not(Test-DevelopmentBundleActive $taskRef 'CoreCLR')){continue}
            if($taskRef.SelectNodes('*').Count -or @($taskRef.Attributes | Where-Object Name -CNotIn @('Include','Condition')).Count -or [string]$taskRef.Include -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: engine closure reference metadata.'}
            $taskRefPath=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted([string]$taskRef.Include)){[string]$taskRef.Include}else{Join-Path $taskDirectory ([string]$taskRef.Include)}));$taskQueue.Enqueue($taskRefPath)
        }
        foreach($taskPackageNode in $taskEngineXml.SelectNodes('/Project/ItemGroup/PackageReference')){
            if(-not(Test-DevelopmentBundleActive $taskPackageNode 'CoreCLR')){continue}
            $taskPackage=Get-DevelopmentBundlePackage $taskPackageNode
            if($taskPackages.ContainsKey($taskPackage.Name)){
                if(($taskPackages[$taskPackage.Name] | ConvertTo-Json -Depth 20 -Compress) -cne ($taskPackage | ConvertTo-Json -Depth 20 -Compress)){throw 'BUILD_CACHE_UNSUPPORTED: conflicting engine package declarations.'}
            }else{$taskPackages.Add($taskPackage.Name,$taskPackage)}
        }
        $taskLock=Join-Path $taskDirectory 'packages.development-coreclr.lock.json'
        if(-not(Test-Path -LiteralPath $taskLock -PathType Leaf)){throw 'BUILD_CACHE_UNSUPPORTED: engine development lock is missing.'}
        $taskProjects.Add([pscustomobject]@{Name=$taskName;Path=$taskPath;Lock=$taskLock})
    }
    if($taskSeen.Contains((Join-Path $Root 'src/Engine.Reload.CoreClr/Engine.Reload.CoreClr.csproj'))){
        $taskSdk=Get-Content -LiteralPath (Join-Path $Root 'global.json') -Raw | ConvertFrom-Json
        if($taskSdk.sdk.version -isnot [string] -or $taskSdk.sdk.version -cne '10.0.403' -or $taskSdk.sdk.rollForward -cne 'disable'){throw 'BUILD_CACHE_UNSUPPORTED: CoreCLR bundle requires fixed SDK 10.0.403 Roslyn.'}
    }
    $taskLockProjects=if($taskAllRefs.Count -eq 6){@('Engine.Gameplay','Engine.Gameplay.Windows','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Gameplay.Development','Engine.Reload.CoreClr','Engine.Core','Engine.Reload')}else{@('Engine.Physics.Session','Engine.Rendering.Vulkan','Engine.Development','Engine.Gameplay','Engine.Reload.CoreClr','Engine.Physics','Engine.Contracts','Engine.Simulation','Engine.Core','Engine.Rendering','Engine.Reload')}
    if($taskScene){$taskLockProjects=@('Engine.Gameplay.Scene','Engine.Assets','Engine.Gameplay','Engine.Rendering.Vulkan','Engine.Core','Engine.Contracts','Engine.Simulation','Engine.Physics','Engine.Physics.Session','Engine.Rendering')}
    if($taskWindow){$taskLockProjects=@('Engine.Gameplay.Scene','Engine.Platform.Windows','Engine.Assets','Engine.Gameplay','Engine.Rendering.Vulkan','Engine.Core','Engine.Contracts','Engine.Simulation','Engine.Physics','Engine.Physics.Session','Engine.Rendering')}
    [pscustomobject]@{Direct=$taskActive.ToArray();AllDirect=@($taskAllRefs | ForEach-Object {[IO.Path]::GetFileNameWithoutExtension([string]$_.Include)});Projects=@($taskProjects | Sort-Object Path -CaseSensitive);Packages=@($taskPackages.Values | Sort-Object Name -CaseSensitive);LockProjects=$taskLockProjects}
}
function Get-DevelopmentBundlePackageRoot([string]$Root){
    $taskLogical=[IO.Path]::GetFullPath((Join-Path $Root '.cache/nuget/packages'))
    if(-not $env:NUGET_PACKAGES -or [IO.Path]::GetFullPath($env:NUGET_PACKAGES) -ine $taskLogical){throw 'BUILD_CACHE_UNSUPPORTED: engine bundle requires the fixed private global package root.'}
    $taskNuget=Get-Item -LiteralPath (Join-Path $Root '.cache/nuget') -Force
    # The repository's already configured cache junction is the only redirect
    # accepted here. Its physical tree receives the ordinary strict link checks.
    if($taskNuget.Attributes -band [IO.FileAttributes]::ReparsePoint){
        if($taskNuget.LinkType -cne 'Junction'){throw 'BUILD_CACHE_UNSUPPORTED: package cache redirect is not the configured junction.'}
        $taskTarget=$taskNuget.ResolveLinkTarget($true)
        if($null -eq $taskTarget -or -not($taskTarget -is [IO.DirectoryInfo])){throw 'BUILD_CACHE_UNSUPPORTED: package cache junction cannot be resolved.'}
        $taskPhysical=[IO.Path]::GetFullPath((Join-Path $taskTarget.FullName 'packages'))
    }else{$taskPhysical=$taskLogical}
    Assert-EngineBuildDirectory $taskPhysical $taskPhysical -SkipSubtree
    [pscustomobject]@{Logical=$taskLogical;Physical=$taskPhysical;EnvironmentKey=(Get-EngineBuildHash @('nuget-root-v1',$taskLogical,$taskPhysical,$env:NUGET_PACKAGES))}
}
function Get-DevelopmentBundleLockedPackages($EngineProjects){
    $taskPackages=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($taskProject in $EngineProjects){
        $taskLock=Get-Content -LiteralPath $taskProject.Lock -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        if($taskLock -isnot [Collections.IDictionary] -or $taskLock.version -isnot [long] -and $taskLock.version -isnot [int] -or $taskLock.version -ne 1 -or $taskLock.dependencies -isnot [Collections.IDictionary]){throw 'BUILD_CACHE_UNSUPPORTED: malformed engine package lock.'}
        foreach($taskGroup in $taskLock.dependencies.GetEnumerator()){
            if($taskGroup.Key -cnotin @('net10.0','net10.0/win-x64') -or $taskGroup.Value -isnot [Collections.IDictionary]){throw 'BUILD_CACHE_UNSUPPORTED: unknown engine package lock target.'}
            foreach($taskEntry in $taskGroup.Value.GetEnumerator()){
                $taskValue=$taskEntry.Value
                if($taskValue -isnot [Collections.IDictionary] -or $taskValue.type -isnot [string]){throw 'BUILD_CACHE_UNSUPPORTED: malformed engine lock entry.'}
                if($taskValue.type -ceq 'Project'){continue}
                if($taskValue.type -cnotin @('Direct','Transitive') -or $taskValue.resolved -isnot [string] -or $taskValue.resolved -cnotmatch '^\d+\.\d+\.\d+([.-][A-Za-z0-9.-]+)?$' -or $taskValue.contentHash -isnot [string] -or [string]::IsNullOrWhiteSpace($taskValue.contentHash) -or [string]$taskEntry.Key -cnotmatch '^[A-Za-z0-9_.-]+$'){throw 'BUILD_CACHE_UNSUPPORTED: unbounded engine package lock entry.'}
                if([string]$taskEntry.Key -ieq 'Microsoft.DotNet.ILCompiler' -or [string]$taskEntry.Key -imatch '^runtime\..+\.Microsoft\.DotNet\.ILCompiler$' -or [string]$taskEntry.Key -imatch '^runtime\..+\.ILCompiler$'){continue}
                $taskIdentity=([string]$taskEntry.Key).ToLowerInvariant()+'/'+$taskValue.resolved.ToLowerInvariant()
                $taskPackage=[pscustomobject]@{Id=([string]$taskEntry.Key).ToLowerInvariant();Version=$taskValue.resolved.ToLowerInvariant();ContentHash=$taskValue.contentHash;Identity=$taskIdentity}
                if($taskPackages.ContainsKey($taskIdentity)){
                    if($taskPackages[$taskIdentity].ContentHash -cne $taskValue.contentHash){throw 'BUILD_CACHE_UNSUPPORTED: inconsistent locked engine package hash.'}
                }else{$taskPackages.Add($taskIdentity,$taskPackage)}
            }
        }
    }
    return @($taskPackages.Values | Sort-Object Identity -CaseSensitive)
}
function Get-DevelopmentBundlePackageProof([string]$Root,$EngineProjects,[Collections.Generic.Dictionary[string,IO.FileStream]]$HeldStreams=$null){
    $taskRoot=Get-DevelopmentBundlePackageRoot $Root
    $taskPackages=Get-DevelopmentBundleLockedPackages $EngineProjects
    $taskProof=[Collections.Generic.List[object]]::new()
    foreach($taskPackage in $taskPackages){
        $taskDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot.Physical ($taskPackage.Id+'/'+$taskPackage.Version)))
        if(-not(Test-Path -LiteralPath $taskDirectory -PathType Container)){throw ('BUILD_CACHE_UNSUPPORTED: locked engine package payload is absent: '+$taskPackage.Identity)}
        Assert-EngineBuildDirectory $taskDirectory $taskRoot.Physical -SkipSubtree
        $taskPaths=@(Get-DevelopmentTreePaths $taskDirectory)
        if($taskPaths.Count -eq 0){throw 'BUILD_CACHE_UNSUPPORTED: engine package payload is empty.'}
        $taskFiles=[Collections.Generic.List[object]]::new()
        foreach($taskPath in $taskPaths){
            $taskOwned=$false;$taskStream=$null
            try{
                if($null -ne $HeldStreams -and $HeldStreams.ContainsKey($taskPath)){$taskStream=$HeldStreams[$taskPath]}
                else{
                    $taskStream=[IO.File]::Open($taskPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
                    if($null -ne $HeldStreams){$HeldStreams.Add($taskPath,$taskStream)}else{$taskOwned=$true}
                }
                $taskStream.Position=0
                $taskFiles.Add([pscustomobject]@{name=[IO.Path]::GetRelativePath($taskDirectory,$taskPath);bytes=$taskStream.Length;sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskStream))})
            }finally{if($taskOwned -and $null -ne $taskStream){$taskStream.Dispose()}}
        }
        # Keep .nupkg, .nuspec, .sha512 and .nupkg.metadata as well as every
        # compile/runtime/build/analyzer/asset file; no mutable-file exemption.
        $taskProof.Add([ordered]@{id=$taskPackage.Id;version=$taskPackage.Version;contentHash=$taskPackage.ContentHash;directory=$taskDirectory;files=$taskFiles.ToArray()})
    }
    $taskValue=[ordered]@{schema=1;contract='fixed-engine-coreclr-lock-whole-package-v1';logicalRoot=$taskRoot.Logical;physicalRoot=$taskRoot.Physical;environmentKey=$taskRoot.EnvironmentKey;packages=$taskProof.ToArray()}
    $taskJson=$taskValue | ConvertTo-Json -Depth 40 -Compress
    [pscustomobject]@{Key=(Get-EngineBuildHash @($taskJson));Value=$taskValue;Json=$taskJson;Directories=@($taskProof | ForEach-Object {$_.directory})}
}
# Metadata-only companion for the first whole-package proof. Call after the
# generic bundle product is obtained, while its original FileShare.Read handles
# remain held. The independent game-post full-byte proof still decides success.
function Assert-DevelopmentBundlePackageInventory {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)]$EngineProjects,
        [Parameter(Mandatory)]$PackageProof
    )
    $taskExpected=$PackageProof.Value
    if($null -eq $taskExpected -or $taskExpected.schema -ne 1 -or $taskExpected.contract -cne 'fixed-engine-coreclr-lock-whole-package-v1'){
        throw 'Engine package inventory lacks its original retained byte proof.'
    }
    # Re-resolve the single configured cache junction. A changed logical root,
    # physical destination or environment binding cannot borrow the old proof.
    $taskRoot=Get-DevelopmentBundlePackageRoot $Root
    if($taskRoot.Logical -cne $taskExpected.logicalRoot -or $taskRoot.Physical -cne $taskExpected.physicalRoot -or $taskRoot.EnvironmentKey -cne $taskExpected.environmentKey){
        throw 'Engine package root changed while preparing bundle.'
    }
    # Read the small committed locks again; do not reuse their old package list.
    # Include the declared content hash as well as every ID and resolved version.
    $taskCurrentPackages=@(Get-DevelopmentBundleLockedPackages $EngineProjects)
    $taskExpectedPackages=@($taskExpected.packages)
    if($taskCurrentPackages.Count -ne $taskExpectedPackages.Count){throw 'Engine locked package set changed while preparing bundle.'}
    for($taskIndex=0;$taskIndex -lt $taskCurrentPackages.Count;$taskIndex++){
        $taskCurrent=$taskCurrentPackages[$taskIndex];$taskPackage=$taskExpectedPackages[$taskIndex]
        if($taskCurrent.Id -cne $taskPackage.id -or $taskCurrent.Version -cne $taskPackage.version -or $taskCurrent.ContentHash -cne $taskPackage.contentHash){
            throw 'Engine locked package identity changed while preparing bundle.'
        }
        $taskDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot.Physical ($taskCurrent.Id+'/'+$taskCurrent.Version)))
        if($taskDirectory -cne $taskPackage.directory -or -not(Test-Path -LiteralPath $taskDirectory -PathType Container)){
            throw 'Engine package directory changed while preparing bundle.'
        }
        Assert-EngineBuildDirectory $taskDirectory $taskRoot.Physical -SkipSubtree
        # The metadata walker includes hidden/nested entries and rejects root,
        # ancestor, file and nested reparse points before traversing them.
        $taskCurrentPaths=@(Get-DevelopmentTreePaths $taskDirectory)
        $taskExpectedFiles=@($taskPackage.files)
        if($taskCurrentPaths.Count -ne $taskExpectedFiles.Count){throw 'Engine package file set changed while preparing bundle.'}
        for($taskFileIndex=0;$taskFileIndex -lt $taskCurrentPaths.Count;$taskFileIndex++){
            if([IO.Path]::GetRelativePath($taskDirectory,$taskCurrentPaths[$taskFileIndex]) -cne $taskExpectedFiles[$taskFileIndex].name){
                throw 'Engine package file names changed while preparing bundle.'
            }
        }
    }
}

function Get-DevelopmentBundleCurrentProof([string]$Root,[string]$Project,$EngineProjects,[Collections.Generic.Dictionary[string,IO.FileStream]]$HeldStreams=$null){
    $taskGraph=Get-EngineCliInputGraph -Root $Root -Project $Project -Dotnet (Join-Path $Root '.tools/dotnet/dotnet.exe') -Runtime CoreCLR -Development $true -RestoreMode PrivateOffline -CompactPaths $true
    $taskExpected=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);foreach($taskEngine in $EngineProjects){$null=$taskExpected.Add($taskEngine.Path)}
    $taskSources=@($taskGraph.Projects | Where-Object {$_.Path -ine $Project} | Sort-Object Path -CaseSensitive | ForEach-Object {
        if(-not $taskExpected.Remove($_.Path)){throw 'BUILD_CACHE_UNSUPPORTED: aggregate engine closure changed.'}
        [pscustomobject]@{name=$_.Name;path=$_.Path;inputKey=$_.InputKey;closureKey=$_.ClosureKey}
    })
    if($taskExpected.Count){throw 'BUILD_CACHE_UNSUPPORTED: aggregate engine closure is incomplete.'}
    $taskPackages=Get-DevelopmentBundlePackageProof $Root $EngineProjects $HeldStreams
    $taskKey=Get-EngineBuildHash @('engine-bundle-current-v1',$taskGraph.InputKey,$taskGraph.GlobalKey,$taskPackages.Key)
    [pscustomobject]@{Key=$taskKey;Graph=$taskGraph;EngineSources=$taskSources;PackageProof=$taskPackages}
}
function Get-DevelopmentBundleLockPlans([string]$MirrorDirectory,$Packages,[string[]]$AllowedProjects,[bool]$RequireLocks=$true){
    $taskPlans=[Collections.Generic.List[object]]::new()
    $taskLocks=@(Get-ChildItem -LiteralPath $MirrorDirectory -File -Filter 'packages*.lock.json' -Force)
    if($taskLocks.Count -eq 0){if($RequireLocks){throw 'BUILD_CACHE_UNSUPPORTED: copied game package locks are absent.'};return}
    foreach($taskFile in $taskLocks){
        if($taskFile.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected game package lock.'}
        $taskLock=Get-Content -LiteralPath $taskFile.FullName -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        if($taskLock -isnot [Collections.IDictionary] -or $taskLock.version -isnot [long] -and $taskLock.version -isnot [int] -or $taskLock.version -ne 1 -or $taskLock.dependencies -isnot [Collections.IDictionary]){throw 'BUILD_CACHE_UNSUPPORTED: malformed copied game lock.'}
        $taskPromoted=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach($taskGroup in $taskLock.dependencies.GetEnumerator()){
            if($taskGroup.Key -cnotin @('net10.0','net10.0/win-x64') -or $taskGroup.Value -isnot [Collections.IDictionary]){throw 'BUILD_CACHE_UNSUPPORTED: unknown copied lock target.'}
            foreach($taskName in @($taskGroup.Value.Keys)){
                $taskEntry=$taskGroup.Value[$taskName]
                if($taskEntry -isnot [Collections.IDictionary] -or $taskEntry.type -isnot [string]){throw 'BUILD_CACHE_UNSUPPORTED: malformed copied lock entry.'}
                if($taskEntry.type -ceq 'Project'){
                    if($taskName -inotin $AllowedProjects){throw 'BUILD_CACHE_UNSUPPORTED: copied lock contains a project outside the fixed engine profile.'}
                    $null=$taskGroup.Value.Remove($taskName);continue
                }
                foreach($taskPackage in $Packages){
                    if($taskName -ine $taskPackage.Name){continue}
                    if($taskEntry.type -cnotin @('Direct','Transitive') -or $taskEntry.resolved -isnot [string] -or $taskEntry.resolved -cne $taskPackage.Version -or $taskEntry.contentHash -isnot [string]){throw 'BUILD_CACHE_UNSUPPORTED: inherited package lock differs from its exact engine declaration.'}
                    # Preserve every field (including resolved/contentHash/dependencies).
                    # Only dependency ownership and the equivalent pin change.
                    $taskEntry['type']='Direct';$taskEntry['requested']=$taskPackage.Requested
                    if($taskGroup.Key -ceq 'net10.0'){$null=$taskPromoted.Add($taskPackage.Name)}
                }
            }
        }
        if($taskPromoted.Count -ne @($Packages).Count){throw 'BUILD_CACHE_UNSUPPORTED: copied lock lacks an inherited engine package.'}
        $taskPlans.Add([pscustomobject]@{Path=$taskFile.FullName;Bytes=[Text.Encoding]::UTF8.GetBytes(($taskLock | ConvertTo-Json -Depth 40)+"`n")})
    }
    return $taskPlans.ToArray()
}
function Assert-DevelopmentBundleGamePackages([xml]$Xml,$Packages){
    foreach($taskNode in $Xml.SelectNodes('/Project/ItemGroup/PackageReference')){
        $taskDeclared=Get-DevelopmentBundlePackage $taskNode
        $taskExpected=@($Packages | Where-Object Name -CEQ $taskDeclared.Name)
        if($taskExpected.Count -ne 1 -or ($taskExpected[0] | ConvertTo-Json -Depth 20 -Compress) -cne ($taskDeclared | ConvertTo-Json -Depth 20 -Compress) -or @($taskNode.SelectNodes('ancestor-or-self::*[@Condition]')).Count){throw 'BUILD_CACHE_UNSUPPORTED: conflicting game package declaration.'}
    }
}
function Get-DevelopmentEngineBundle {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][xml]$Xml,[Parameter(Mandatory)][string]$MirrorDirectory,[Parameter(Mandatory)][ValidateSet('CoreCLR','NativeAOT')][string]$Runtime,[ValidateSet('Locked','PrivateOffline')][string]$RestoreMode='Locked',[Parameter(Mandatory)][string]$EvidenceDirectory)
    $taskRoot=[IO.Path]::GetFullPath($Root);$taskMirror=[IO.Path]::GetFullPath($MirrorDirectory)
    $taskDefinition=Get-DevelopmentBundleDefinition $taskRoot $Xml $taskMirror $Runtime
    Assert-DevelopmentBundleGamePackages $Xml $taskDefinition.Packages
    # Validate all copied lock transforms before the first possible engine build.
    $null=Get-DevelopmentBundleLockPlans $taskMirror $taskDefinition.Packages $taskDefinition.LockProjects ($RestoreMode -ceq 'Locked')
    Get-DevelopmentEngineProduct $taskRoot $taskDefinition $Runtime $RestoreMode $EvidenceDirectory
}
function Get-DevelopmentEngineProduct([string]$taskRoot,$taskDefinition,[string]$Runtime,[string]$RestoreMode,[string]$EvidenceDirectory,[int]$SdkWorkers=0){
    $taskScope=(Get-EngineBuildHash (@('engine-bundle-source-v1')+$taskDefinition.Direct)).Substring(0,32)
    $taskEngineRoot=Join-Path $taskRoot '.cache/eb';$taskSource=Join-Path $taskEngineRoot ('sources/'+$taskScope)
    Assert-EngineBuildDirectory $taskEngineRoot $taskRoot
    Assert-DevelopmentInheritedControls $taskSource $taskRoot
    $null=New-Item -ItemType Directory -Path $taskSource -Force
    $taskProject=Join-Path $taskSource 'Engine.GameBundle.csproj'
    $taskStreams=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskLock=$null;$taskSuccess=$false;$taskLockWatch=[Diagnostics.Stopwatch]::StartNew()
    try{
        while(-not $taskLock){
            try{$taskLock=[IO.File]::Open((Join-Path $taskEngineRoot 'transaction.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)}
            catch [IO.IOException]{if($taskLockWatch.Elapsed.TotalSeconds -ge 60){throw 'Engine bundle cache is busy.'};Start-Sleep -Milliseconds 100}
        }
        # Stable source has only these three owned inputs. Unrecognized files can
        # affect default Compile/items and are refused, never silently removed.
        foreach($taskPath in Get-DevelopmentTreePaths $taskSource){if([IO.Path]::GetRelativePath($taskSource,$taskPath) -cnotin @('Engine.GameBundle.csproj','Program.cs','engine-package-proof.json')){throw 'BUILD_CACHE_UNSUPPORTED: unexpected aggregate engine source.'}}
        [xml]$taskAggregate='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup /></Project>'
        $taskGroup=$taskAggregate.SelectSingleNode('/Project/ItemGroup')
        foreach($taskPath in $taskDefinition.Direct){$taskNode=$taskAggregate.CreateElement('ProjectReference');$taskNode.SetAttribute('Include',[IO.Path]::GetRelativePath($taskSource,$taskPath));$null=$taskGroup.AppendChild($taskNode)}
        $taskPackageProof=Get-DevelopmentBundlePackageProof $taskRoot $taskDefinition.Projects $taskStreams
        # A payload change must invalidate every engine's compiler artifacts,
        # not merely the aggregate root that contains the proof JSON. Separate
        # the complete state/artifact namespace without lengthening its paths.
        $taskCacheScope=(Get-EngineBuildHash @('engine-bundle-packages-v1',$taskScope,$taskPackageProof.Key)).Substring(0,32)
        $taskCache=Join-Path $taskEngineRoot ('c/'+$taskCacheScope)
        Write-DevelopmentBytes $taskProject ([Text.Encoding]::UTF8.GetBytes($taskAggregate.OuterXml)) $taskSource
        Write-DevelopmentBytes (Join-Path $taskSource 'Program.cs') ([Text.Encoding]::UTF8.GetBytes("// Managed engine bundle host; never used as a game Runner.`ninternal static class Program { private static void Main() { } }`n")) $taskSource
        Write-DevelopmentBytes (Join-Path $taskSource 'engine-package-proof.json') ([Text.Encoding]::UTF8.GetBytes($taskPackageProof.Json+"`n")) $taskSource
        $taskProduct=Get-EngineCliProduct -Root $taskRoot -Project $taskProject -Identity 'engine' -Assembly 'Engine.GameBundle' -Runtime CoreCLR -GameDevelopment -RestoreMode PrivateOffline -RequireSupported -CompactPaths -MaximumCompilerPathLength 260 -CacheDirectory $taskCache -EvidenceDirectory $EvidenceDirectory -SdkWorkers $SdkWorkers
        if(-not $taskProduct.ReuseSupported){throw 'BUILD_CACHE_UNSUPPORTED: engine bundle profile was not accepted.'}
        try{Assert-DevelopmentBundlePackageInventory -Root $taskRoot -EngineProjects $taskDefinition.Projects -PackageProof $taskPackageProof}
        catch{throw ('Engine package inputs changed or became unreadable after bundle preparation; previous products remain available. '+$_.Exception.Message)}
        # Reuse the source/tool observation accepted by the generic cache.
        # Package payload streams remain read-locked; after the game build we
        # independently re-enumerate and rehash the complete engine inputs.
        $taskProof=[pscustomobject]@{Key=(Get-EngineBuildHash @('engine-bundle-current-v1',$taskProduct.InputKey,$taskProduct.InputDiagnostics.globalKey,$taskPackageProof.Key))}
        $taskReferences=[Collections.Generic.List[object]]::new()
        $taskSidecars=[Collections.Generic.List[object]]::new()
        foreach($taskEngine in $taskDefinition.Projects){
            $taskName=$taskEngine.Name+'.dll';$taskFiles=@($taskProduct.Files | Where-Object name -CEQ $taskName)
            if($taskFiles.Count -ne 1){throw ('Engine bundle lacks its accepted closure assembly: '+$taskName)}
            $taskReferences.Add([pscustomobject]@{Name=$taskEngine.Name;Path=(Join-Path $taskProduct.Products $taskName);Bytes=$taskFiles[0].bytes;Sha256=$taskFiles[0].sha256})
        }
        if(@($taskDefinition.Projects | Where-Object Name -CEQ 'Engine.Reload.CoreClr').Count){
            foreach($taskRoslyn in @('Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')){if(@($taskProduct.Files | Where-Object name -CEQ $taskRoslyn).Count -ne 1){throw ('Engine bundle lacks genuine bundled Roslyn: '+$taskRoslyn)}}
            foreach($taskName in @('Engine.Reload.CoreClr.exe','Engine.Reload.CoreClr.deps.json','Engine.Reload.CoreClr.runtimeconfig.json')){
                $taskFiles=@($taskProduct.Files | Where-Object name -CEQ $taskName)
                if($taskFiles.Count -ne 1){throw ('CoreCLR engine bundle lacks its original executable sidecar: '+$taskName)}
                $taskSidecars.Add([pscustomobject]@{Name=$taskName;Path=(Join-Path $taskProduct.Products $taskName);Bytes=$taskFiles[0].bytes;Sha256=$taskFiles[0].sha256})
            }
        }
        $taskSuccess=$true
        [pscustomobject]@{Project=$taskProject;CacheRoot=$taskCache;InputKey=$taskProduct.InputKey;Products=$taskProduct.Products;Files=$taskProduct.Files;CacheHit=$taskProduct.CacheHit;Streams=@($taskStreams.Values);PackageProof=$taskPackageProof;EngineProjects=$taskDefinition.Projects;References=$taskReferences.ToArray();Sidecars=$taskSidecars.ToArray();Packages=$taskDefinition.Packages;DirectReferences=$taskDefinition.Direct;OriginalDirectNames=$taskDefinition.AllDirect;AllowedLockProjects=$taskDefinition.LockProjects;Proof=$taskProof;Runtime=$Runtime;RestoreMode=$RestoreMode;Product=$taskProduct;Contract='fixed-profile-CoreCLR-IL-whole-locked-engine-packages-selected-SDK-tools-v1'}
    }finally{
        if($null -ne $taskLock){$taskLock.Dispose()}
        if(-not $taskSuccess){foreach($taskStream in $taskStreams.Values){$taskStream.Dispose()}}
    }
}
function Apply-DevelopmentEngineReferences {
    [CmdletBinding()]
    param([Parameter(Mandatory)][xml]$Xml,[Parameter(Mandatory)]$Bundle,[Parameter(Mandatory)][string]$MirrorDirectory)
    Assert-DevelopmentBundleGamePackages $Xml $Bundle.Packages
    $taskPlans=@(Get-DevelopmentBundleLockPlans $MirrorDirectory $Bundle.Packages $Bundle.AllowedLockProjects ($Bundle.RestoreMode -ceq 'Locked'))
    $taskNodes=@($Xml.SelectNodes('/Project/ItemGroup/ProjectReference'))
    $taskNames=@($taskNodes | ForEach-Object {[IO.Path]::GetFileNameWithoutExtension([string]$_.Include)} | Sort-Object -CaseSensitive)
    if(($taskNames | ConvertTo-Json -Compress) -cne (@($Bundle.OriginalDirectNames | Sort-Object -CaseSensitive) | ConvertTo-Json -Compress)){throw 'BUILD_CACHE_UNSUPPORTED: game engine references changed before transformation.'}
    foreach($taskNode in $taskNodes){$null=$taskNode.ParentNode.RemoveChild($taskNode)}
    $taskGroup=$Xml.CreateElement('ItemGroup');$null=$Xml.Project.AppendChild($taskGroup)
    foreach($taskReference in $Bundle.References){
        $taskNode=$Xml.CreateElement('Reference');$taskNode.SetAttribute('Include',$taskReference.Name)
        $taskHint=$Xml.CreateElement('HintPath');$taskHint.InnerText=[IO.Path]::GetFullPath($taskReference.Path);$null=$taskNode.AppendChild($taskHint)
        $taskPrivate=$Xml.CreateElement('Private');$taskPrivate.InnerText='true';$null=$taskNode.AppendChild($taskPrivate);$null=$taskGroup.AppendChild($taskNode)
    }
    if($Bundle.Runtime -ceq 'CoreCLR'){
        foreach($taskSidecar in $Bundle.Sidecars){
            $taskNode=$Xml.CreateElement('Content');$taskNode.SetAttribute('Include',[IO.Path]::GetRelativePath($MirrorDirectory,$taskSidecar.Path))
            foreach($taskMetadata in @(@('Link',$taskSidecar.Name),@('CopyToOutputDirectory','PreserveNewest'),@('CopyToPublishDirectory','PreserveNewest'))){
                $taskChild=$Xml.CreateElement($taskMetadata[0]);$taskChild.InnerText=$taskMetadata[1];$null=$taskNode.AppendChild($taskChild)
            }
            $null=$taskGroup.AppendChild($taskNode)
        }
    }elseif(@($Bundle.Sidecars).Count){throw 'BUILD_CACHE_UNSUPPORTED: CoreCLR sidecars cannot enter Native game publication.'}
    foreach($taskPackage in $Bundle.Packages){
        if(@($Xml.SelectNodes('/Project/ItemGroup/PackageReference') | Where-Object Include -CEQ $taskPackage.Name).Count){continue}
        $taskNode=$Xml.CreateElement('PackageReference');$taskNode.SetAttribute('Include',$taskPackage.Name);$taskNode.SetAttribute('Version',$taskPackage.Requested)
        foreach($taskEntry in $taskPackage.Metadata.GetEnumerator()){$taskNode.SetAttribute($taskEntry.Key,$taskEntry.Value)}
        $null=$taskGroup.AppendChild($taskNode)
    }
    foreach($taskPlan in $taskPlans){Write-DevelopmentBytes $taskPlan.Path $taskPlan.Bytes $MirrorDirectory}
}
function Test-DevelopmentEngineBundleCurrent {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)]$Bundle)
    # Re-enumerate and rehash independently: additions/deletions, timestamps
    # preserved changes, new engine graph edges and changed tools all fail.
    try{$taskCurrent=Get-DevelopmentBundleCurrentProof $Root $Bundle.Project $Bundle.EngineProjects}
    catch{throw ('Engine inputs changed or became unreadable during game build; previous products remain available. '+$_.Exception.Message)}
    if($taskCurrent.Key -cne $Bundle.Proof.Key -or $taskCurrent.Graph.InputKey -cne $Bundle.InputKey){throw 'Engine source/tool/package inputs changed during game build; previous products remain available.'}
}
