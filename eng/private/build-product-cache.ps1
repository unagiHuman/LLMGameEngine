# MSBuild owns stable bin/obj. Callers receive immutable accepted product generations.
function Get-EngineBuildHash([string[]]$Lines) {
    [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Lines -join "`n")))
}
function Get-EngineBuildFileKey([string[]]$Files, [string]$Prefix, $Digests=$null) {
    $taskLines=[Collections.Generic.List[string]]::new(); $taskLines.Add($Prefix)
    foreach($taskFile in ($Files | Sort-Object -Unique -CaseSensitive)){
        if($null -ne $Digests -and $Digests.ContainsKey($taskFile)){$taskDigest=$Digests[$taskFile].Hash}
        else{
            $taskStream=[IO.File]::Open($taskFile,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            try{
                $taskDigest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream))
                if($null -ne $Digests){$Digests.Add($taskFile,[pscustomobject]@{Hash=$taskDigest;Stream=$taskStream});$taskStream=$null}
            }finally{if($null -ne $taskStream){$taskStream.Dispose()}}
        }
        $taskLines.Add($taskFile+':'+$taskDigest)
    }
    Get-EngineBuildHash $taskLines.ToArray()
}
function Test-EngineBuildCondition([string]$Condition,[string]$Runtime,[bool]$Development) {
    if(-not $Condition){return $true}
    # The cached engine/game profiles explicitly build with this separate
    # shader-development flag false. Do not approximate any other condition.
    if($Condition -ceq "'`$(EnableShaderDevelopmentWorker)' == 'true' and '`$(PublishAot)' != 'true'"){return $false}
    $taskText=$Condition.Replace('$(RuntimeIdentifier)','win-x64').Replace('$(PublishAot)',($Runtime -ceq 'NativeAOT').ToString().ToLowerInvariant()).Replace('$(EnableGameDevelopment)',$Development.ToString().ToLowerInvariant()).Replace('$(OS)','Windows_NT')
    # $(OS) is MSBuild's reserved OS name: these cached profiles build only on Windows (the macOS port selects its RID
    # and lock files with '$(OS)' != 'Windows_NT').
    # Never execute project text. Unknown conditions fall back to an ordinary full build.
    foreach($taskClause in ($taskText -split '\s+[Oo][Rr]\s+')){
        $taskAll=$true
        foreach($taskTerm in ($taskClause -split '\s+[Aa][Nn][Dd]\s+')){
            $taskMatch=[regex]::Match($taskTerm.Trim(),"^'([^']*)'\s*(==|!=)\s*'([^']*)'$")
            if(-not $taskMatch.Success -or $taskMatch.Groups[1].Value.Contains('$(') -or $taskMatch.Groups[3].Value.Contains('$(')){throw 'BUILD_CACHE_UNSUPPORTED: project condition needs MSBuild evaluation.'}
            $taskEqual=$taskMatch.Groups[1].Value -ieq $taskMatch.Groups[3].Value
            if(($taskMatch.Groups[2].Value -ceq '==' -and -not $taskEqual) -or ($taskMatch.Groups[2].Value -ceq '!=' -and $taskEqual)){$taskAll=$false}
        }
        if($taskAll){return $true}
    }
    return $false
}
function Test-EngineBuildDeclaration([xml]$Xml,[string]$Runtime='CoreCLR',[bool]$Development=$false){
    if($Xml.DocumentElement.NamespaceURI){throw 'BUILD_CACHE_UNSUPPORTED: XML namespace requires MSBuild evaluation.'}
    $taskProperties=@('_LockedWindowsSdkRoot','AllowUnsafeBlocks','DefineConstants','IsAotCompatible','IsTrimmable','JsonSerializerIsReflectionEnabledByDefault','NuGetLockFilePath','OutputType','ReloadCodeFactor','ResolveAssemblyReferencesFindRelatedSatellites','SatelliteResourceLanguages','TargetFramework','LangVersion','Nullable','ImplicitUsings','TreatWarningsAsErrors','Deterministic','RestorePackagesWithLockFile','WindowsSdkPackageVersion','NuGetAudit','GenerateDocumentationFile','NoWarn')
    $taskItems=@('ProjectReference','Compile','Content','None','EmbeddedResource','AdditionalFiles','Analyzer','Reference','PackageReference','AssemblyAttribute','AdditionalNativeLibraryDirectories')
    if(@($Xml.SelectNodes('/Project/*') | Where-Object {$_.LocalName -cnotin @('PropertyGroup','ItemGroup','Target')}).Count -or @($Xml.SelectNodes('/Project/PropertyGroup/*') | Where-Object {$_.LocalName -cnotin $taskProperties}).Count -or @($Xml.SelectNodes('/Project/ItemGroup/*') | Where-Object {$_.LocalName -cnotin $taskItems}).Count){throw 'BUILD_CACHE_UNSUPPORTED: declaration outside the supported repository profile.'}
    if(@($Xml.SelectNodes('/Project/*[not(self::Target)]') | Where-Object {$_.OuterXml.Contains('$([')}).Count){throw 'BUILD_CACHE_UNSUPPORTED: property function can read external inputs.'}
    foreach($taskConditionNode in $Xml.SelectNodes('//*[@Condition][not(ancestor-or-self::Target)]')){$null=Test-EngineBuildCondition ([string]$taskConditionNode.Condition) $Runtime $Development}
    foreach($taskLockNode in $Xml.SelectNodes('//NuGetLockFilePath')){if([string]$taskLockNode.InnerText -cnotmatch '^[A-Za-z0-9._-]+\.json$'){throw 'BUILD_CACHE_UNSUPPORTED: external or dynamic package lock.'}}
    foreach($taskItem in $Xml.SelectNodes('/Project/ItemGroup/*')){
        $taskAllowedMetadata=switch($taskItem.LocalName){
            'Reference'{@('HintPath','Private')}
            'Compile'{@('Link')}
            {$_ -cin @('Content','None','EmbeddedResource')}{@('Link','LogicalName','CopyToOutputDirectory','CopyToPublishDirectory')}
            'PackageReference'{@('Version','PrivateAssets','IncludeAssets','ExcludeAssets')}
            'AssemblyAttribute'{@('_Parameter1','_Parameter2','_Parameter1_IsLiteral','_Parameter2_IsLiteral')}
            default{@()}
        }
        if(@($taskItem.SelectNodes('*') | Where-Object {$_.LocalName -cnotin $taskAllowedMetadata}).Count){throw 'BUILD_CACHE_UNSUPPORTED: item metadata can change project inputs or configuration.'}
        if(@($taskItem.Attributes | Where-Object {$_.LocalName -cnotin (@('Include','Remove','Update','Condition')+@($taskAllowedMetadata))}).Count){throw 'BUILD_CACHE_UNSUPPORTED: item attributes can change project inputs or configuration.'}
    }
}
function Get-EngineCliInputGraph([string]$Root,[string]$Project,[string]$Dotnet,[string]$Runtime='CoreCLR',[bool]$Development=$false,[string]$NativeFingerprint='',[ValidateSet('Locked','PrivateOffline')][string]$RestoreMode='Locked',[bool]$CompactPaths=$false) {
    # Reuse bytes only within this graph observation, with read locks until its
    # completion. The independent post-build observation opens/hashes again.
    $taskDigests=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    try{
    $taskRoot=[IO.Path]::GetFullPath($Root)
    $taskGlobal=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskProjects=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $taskQueue=[Collections.Generic.Queue[string]]::new(); $taskQueue.Enqueue([IO.Path]::GetFullPath($Project))
    while($taskQueue.Count -gt 0){
        $taskPath=$taskQueue.Dequeue(); if($taskProjects.ContainsKey($taskPath)){continue}
        $taskDirectory=[IO.Path]::GetDirectoryName($taskPath); $taskName=[IO.Path]::GetFileNameWithoutExtension($taskPath)
        $taskSourceAncestor=$taskDirectory
        while($taskSourceAncestor){if((Get-Item -LiteralPath $taskSourceAncestor).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected source ancestor.'};$taskSourceAncestor=[IO.Path]::GetDirectoryName($taskSourceAncestor)}
        if($taskName -cnotmatch '^[A-Za-z][A-Za-z0-9._-]{0,127}$' -or -not $taskNames.Add($taskName)){throw 'BUILD_CACHE_UNSUPPORTED: duplicate or unsupported project name.'}
        $taskFiles=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach($taskSourceDirectory in Get-ChildItem -LiteralPath $taskDirectory -Directory -Recurse -Force){
            if([IO.Path]::GetRelativePath($taskDirectory,$taskSourceDirectory.FullName) -notmatch '(^|[\\/])(bin|obj)([\\/]|$)' -and ($taskSourceDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'BUILD_CACHE_UNSUPPORTED: redirected source directory.'}
        }
        foreach($taskFile in Get-ChildItem -LiteralPath $taskDirectory -File -Recurse -Force){
            if([IO.Path]::GetRelativePath($taskDirectory,$taskFile.FullName) -match '(^|[\\/])(bin|obj)([\\/]|$)'){continue}
            if($taskFile.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected source.'}
            $null=$taskFiles.Add($taskFile.FullName)
        }
        [xml]$taskXml=Get-Content -LiteralPath $taskPath -Raw
        Test-EngineBuildDeclaration $taskXml $Runtime $Development
        if([string]$taskXml.Project.Sdk -cne 'Microsoft.NET.Sdk' -or $taskXml.SelectNodes('//Import | //UsingTask | //Reference[not(HintPath)] | //AssemblyOriginatorKeyFile | //CodeAnalysisRuleSet | //ApplicationManifest | //ApplicationIcon | //Win32Resource | //TargetFrameworks | //OutputPath | //BaseOutputPath | //OutDir | //IntermediateOutputPath | //BaseIntermediateOutputPath | //ArtifactsProjectName | //EnableGameDevelopment | //RuntimeIdentifier | //PublishAot').Count){throw 'BUILD_CACHE_UNSUPPORTED: custom SDK/import/reference/output/build-profile defaults.'}
        if($Runtime -ceq 'NativeAOT'){
            foreach($taskNativeItem in $taskXml.SelectNodes('//AdditionalNativeLibrary | //AdditionalNativeLibraryDirectories')){
                if($taskNativeItem.LocalName -ceq 'AdditionalNativeLibrary' -or [string]$taskNativeItem.Include -cnotin @('$(_LockedWindowsSdkRoot)/um/x64','$(_LockedWindowsSdkRoot)/ucrt/x64') -or @($taskXml.SelectNodes('//_LockedWindowsSdkRoot')).Count -ne 1 -or [string]$taskXml.SelectSingleNode('//_LockedWindowsSdkRoot').InnerText -cne '$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c'){throw 'BUILD_CACHE_UNSUPPORTED: external Native library inputs.'}
            }
        }
        foreach($taskTarget in $taskXml.SelectNodes('//Target')){
            if($taskTarget.Condition -and -not(Test-EngineBuildCondition ([string]$taskTarget.Condition) $Runtime $Development)){continue}
            if($taskTarget.OuterXml.Contains('$([')){throw 'BUILD_CACHE_UNSUPPORTED: active target property function.'}
            $taskGuardErrors=@($taskTarget.SelectNodes('Error'))
            # This repository guard consumes only the explicit publish profile
            # and the pinned SDK. Both its project bytes and actual SDK tools are
            # already part of the graph key. Extra tasks, attributes or nodes are
            # rejected, including a copied guard in any other project.
            $taskKnownReloadGuard=$taskPath -ieq (Join-Path $taskRoot 'src/Engine.Reload.CoreClr/Engine.Reload.CoreClr.csproj') -and
                $taskTarget.Attributes.Count -eq 2 -and [string]$taskTarget.Name -ceq 'RejectUnsupportedBuild' -and
                [string]$taskTarget.BeforeTargets -ceq 'PrepareForBuild' -and $taskTarget.ChildNodes.Count -eq 2 -and
                $taskGuardErrors.Count -eq 2 -and $taskGuardErrors[0].Attributes.Count -eq 2 -and
                $taskGuardErrors[1].Attributes.Count -eq 2 -and $taskGuardErrors[0].ChildNodes.Count -eq 0 -and
                $taskGuardErrors[1].ChildNodes.Count -eq 0 -and
                [string]$taskGuardErrors[0].Condition -ceq "'`$(PublishAot)' == 'true'" -and
                [string]$taskGuardErrors[0].Text -ceq 'Engine.Reload.CoreClr requires CoreCLR. NativeAOT uses actual rebuilt Runner restart.' -and
                [string]$taskGuardErrors[1].Condition -ceq "'`$(NETCoreSdkVersion)' != '10.0.403'" -and
                [string]$taskGuardErrors[1].Text -ceq 'Use fixed SDK 10.0.403 with bundled Roslyn.'
            if($taskKnownReloadGuard){continue}
            $taskKnownSkeletonGuard=$taskPath -ieq (Join-Path $taskRoot 'src/Engine.SkeletonDevelopment/Engine.SkeletonDevelopment.csproj') -and
                $taskTarget.Attributes.Count -eq 2 -and [string]$taskTarget.Name -ceq 'RejectUnsupportedBuild' -and
                [string]$taskTarget.BeforeTargets -ceq 'PrepareForBuild' -and $taskTarget.ChildNodes.Count -eq 1 -and
                $taskGuardErrors.Count -eq 1 -and $taskGuardErrors[0].Attributes.Count -eq 2 -and $taskGuardErrors[0].ChildNodes.Count -eq 0 -and
                [string]$taskGuardErrors[0].Condition -ceq "'`$(PublishAot)' == 'true' or '`$(NETCoreSdkVersion)' != '10.0.403'" -and
                [string]$taskGuardErrors[0].Text -ceq 'Skeleton development requires CoreCLR and fixed SDK 10.0.403.'
            if($taskKnownSkeletonGuard){continue}
            $taskGuardConditions=@('!Exists(''$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib'')', '!Exists(''$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib'') or !Exists(''$(_LockedWindowsSdkRoot)/ucrt/x64/ucrt.lib'')')
            # Only the fixed Windows SDK prerequisite guard is known; even an Error
            # task can read an arbitrary external Exists() input and affect acceptance.
            $taskKnownSdkGuard=$Runtime -ceq 'NativeAOT' -and [string]$taskTarget.Name -ceq 'CheckLockedWindowsSdk' -and [string]$taskTarget.BeforeTargets -ceq 'LinkNative' -and $taskGuardErrors.Count -eq 1 -and $taskTarget.SelectNodes('*[not(self::Error)]').Count -eq 0 -and [string]$taskGuardErrors[0].Condition -cin $taskGuardConditions -and @($taskXml.SelectNodes('//_LockedWindowsSdkRoot') | Where-Object InnerText -CEQ '$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c').Count -eq 1
            if(-not $taskKnownSdkGuard){throw 'BUILD_CACHE_UNSUPPORTED: active custom target has untracked inputs.'}
        }
        $taskRefs=[Collections.Generic.List[string]]::new()
        foreach($taskItem in $taskXml.SelectNodes('//ProjectReference | //Compile[@Include] | //Content[@Include] | //None[@Include] | //EmbeddedResource[@Include] | //AdditionalFiles[@Include] | //Analyzer[@Include]')){
            if($taskItem.SelectSingleNode('ancestor::Target')){continue}
            $taskCompareRestore=$Runtime -ceq 'CoreCLR' -and -not $Development -and $taskItem.LocalName -ceq 'ProjectReference'
            $taskActive=$true;$taskRestoreActive=$true
            foreach($taskCondition in $taskItem.SelectNodes('ancestor-or-self::*[@Condition]')){
                if(-not(Test-EngineBuildCondition ([string]$taskCondition.Condition) $Runtime $Development)){$taskActive=$false}
                if($taskCompareRestore -and -not(Test-EngineBuildCondition ([string]$taskCondition.Condition) 'NativeAOT' $Development)){$taskRestoreActive=$false}
            }
            if($taskCompareRestore -and $taskActive -ne $taskRestoreActive){throw 'BUILD_CACHE_UNSUPPORTED: restore/build have different conditional project graphs.'}
            if(-not $taskActive){continue}
            $taskInclude=[string]$taskItem.Include
            if($taskInclude -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: input must be an explicit file path.'}
            $taskIncluded=[IO.Path]::GetFullPath((Join-Path $taskDirectory $taskInclude))
            if(-not(Test-Path -LiteralPath $taskIncluded -PathType Leaf)){throw ('CLI input is missing: '+$taskIncluded)}
            if((Get-Item -LiteralPath $taskIncluded).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected explicit input.'}
            $taskExplicitAncestor=[IO.Path]::GetDirectoryName($taskIncluded)
            while($taskExplicitAncestor){if((Get-Item -LiteralPath $taskExplicitAncestor).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected explicit input ancestor.'};$taskExplicitAncestor=[IO.Path]::GetDirectoryName($taskExplicitAncestor)}
            if($taskItem.LocalName -ceq 'ProjectReference'){$taskQueue.Enqueue($taskIncluded);$taskRefs.Add($taskIncluded)}else{$null=$taskFiles.Add($taskIncluded)}
        }
        foreach($taskHint in $taskXml.SelectNodes('//Reference/HintPath')){
            $taskHintPath=[string]$taskHint.InnerText
            if($taskHintPath -cin @('$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.dll','$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll')){continue}
            if($taskPath -ieq (Join-Path $taskRoot 'src/Engine.SkeletonBuildServer/Engine.SkeletonBuildServer.csproj') -and $taskHintPath -cin @('$(MSBuildSDKsPath)/../Microsoft.Build.dll','$(MSBuildSDKsPath)/../Microsoft.Build.Framework.dll','$(MSBuildSDKsPath)/../Microsoft.Build.Utilities.Core.dll')){
                # The development build server references only these explicit SDK files.
                # Hash each actual binary as an input rather than trusting the version name.
                $taskPinnedSdk=(Get-Content -LiteralPath (Join-Path $taskRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
                $taskResolvedSdkFile=Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) ('sdk/'+$taskPinnedSdk+'/'+[IO.Path]::GetFileName($taskHintPath))
                if(-not(Test-Path -LiteralPath $taskResolvedSdkFile -PathType Leaf)){throw 'BUILD_CACHE_UNSUPPORTED: pinned MSBuild reference missing.'}
                $null=$taskFiles.Add([IO.Path]::GetFullPath($taskResolvedSdkFile));continue
            }
            if($taskHintPath -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: unresolved reference input.'}
            $null=$taskFiles.Add([IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($taskHintPath)){$taskHintPath}else{Join-Path $taskDirectory $taskHintPath})))
        }
        if($taskPath -ieq (Join-Path $taskRoot 'src/Engine.SkeletonBuildServer/Engine.SkeletonBuildServer.csproj')){
            # ResolveAssemblyReference copies SDK dependencies and satellite resources
            # alongside this tool. Include their complete eligible SDK input set in the key.
            $taskPinnedSdk=(Get-Content -LiteralPath (Join-Path $taskRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
            $taskSdkDirectory=Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) ('sdk/'+$taskPinnedSdk)
            foreach($taskSdkBinary in Get-ChildItem -LiteralPath $taskSdkDirectory -File -Filter '*.dll'){
                if($taskSdkBinary.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected MSBuild binary.'}
                $null=$taskFiles.Add($taskSdkBinary.FullName)
            }
            foreach($taskSdkSubdirectory in Get-ChildItem -LiteralPath $taskSdkDirectory -Directory){
                if($taskSdkSubdirectory.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected MSBuild resource directory.'}
                foreach($taskSdkResource in Get-ChildItem -LiteralPath $taskSdkSubdirectory.FullName -File -Filter '*.resources.dll'){
                    if($taskSdkResource.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected MSBuild resource.'}
                    $null=$taskFiles.Add($taskSdkResource.FullName)
                }
            }
        }
        $taskParent=$taskDirectory
        while($taskParent){
            foreach($taskControlName in @('Directory.Build.props','Directory.Build.targets','Directory.Packages.props','NuGet.Config','nuget.config','global.json','.editorconfig')){
                $taskControlPath=Join-Path $taskParent $taskControlName
                if(Test-Path -LiteralPath $taskControlPath -PathType Leaf){
                    $null=$taskGlobal.Add($taskControlPath)
                    if([IO.Path]::GetExtension($taskControlPath) -cin @('.props','.targets')){
                        [xml]$taskControl=Get-Content -LiteralPath $taskControlPath -Raw
                        Test-EngineBuildDeclaration $taskControl $Runtime $Development
                        if($taskControl.SelectNodes('//Import | //ProjectReference | //Compile | //Content | //EmbeddedResource | //AdditionalFiles | //Analyzer | //Reference | //Target | //TargetFrameworks | //OutputPath | //BaseOutputPath | //OutDir | //IntermediateOutputPath | //BaseIntermediateOutputPath | //ArtifactsProjectName | //EnableGameDevelopment | //RuntimeIdentifier | //PublishAot').Count){throw 'BUILD_CACHE_UNSUPPORTED: inherited dynamic build inputs or profile.'}
                    }
                }
            }
            $taskParent=[IO.Path]::GetDirectoryName($taskParent)
        }
        $taskProjects.Add($taskPath,[pscustomobject]@{Path=$taskPath;Name=$taskName;Files=@($taskFiles);References=$taskRefs.ToArray();InputKey=(Get-EngineBuildFileKey @($taskFiles) 'project-source-v2' $taskDigests)})
    }
    foreach($taskNode in $taskProjects.Values){
        $taskClosure=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $taskClosureQueue=[Collections.Generic.Queue[string]]::new();$taskClosureQueue.Enqueue($taskNode.Path)
        while($taskClosureQueue.Count){$taskClosurePath=$taskClosureQueue.Dequeue();if(-not $taskClosure.Add($taskClosurePath)){continue};foreach($taskReference in $taskProjects[$taskClosurePath].References){$taskClosureQueue.Enqueue($taskReference)}}
        $taskClosureKey=Get-EngineBuildHash @($taskClosure | Sort-Object -CaseSensitive | ForEach-Object {$_+':'+$taskProjects[$_].InputKey})
        $taskNode | Add-Member -NotePropertyName ClosureKey -NotePropertyValue $taskClosureKey
    }
    $null=$taskGlobal.Add($Dotnet)
    foreach($taskHelper in @('cli-build-cache.ps1','build-product-cache.ps1','native-build-environment.ps1','development-build-cache.ps1','development-engine-bundle.ps1')){
        $taskHelperPath=Join-Path $taskRoot ('eng/private/'+$taskHelper); if(Test-Path -LiteralPath $taskHelperPath){$null=$taskGlobal.Add($taskHelperPath)}
    }
    $taskSdk=(Get-Content -LiteralPath (Join-Path $taskRoot 'global.json') -Raw | ConvertFrom-Json).sdk.version
    foreach($taskSdkFile in Get-ChildItem -LiteralPath (Join-Path ([IO.Path]::GetDirectoryName($Dotnet)) ('sdk/'+$taskSdk)) -File -Recurse){
        if($taskSdkFile.Extension -cin @('.props','.targets') -or $taskSdkFile.Name -cin @('MSBuild.dll','Microsoft.Build.dll','csc.dll','Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')){$null=$taskGlobal.Add($taskSdkFile.FullName)}
    }
    $taskEnvironmentItems=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    $taskWindowsEnvironment=[OperatingSystem]::IsWindows()
    foreach($taskEnvironmentItem in Get-ChildItem Env:){
        # Windows variable names are case-insensitive. A fresh child may expose
        # Path as PATH without changing any build input. Preserve every value,
        # while giving names their platform semantics and a stable ordinal order.
        $taskEnvironmentName=if($taskWindowsEnvironment){$taskEnvironmentItem.Name.ToUpperInvariant()}else{$taskEnvironmentItem.Name}
        $taskEnvironmentItems.Add($taskEnvironmentName,$taskEnvironmentItem.Value)
    }
    $taskEnvironmentKey=Get-EngineBuildHash @($taskEnvironmentItems.GetEnumerator() | ForEach-Object {$_.Key+'='+$_.Value})
    # Diagnostics disclose names and one-way digests only, never environment
    # values. Capture from the same observation that determines the build key.
    $taskEnvironmentEntries=@($taskEnvironmentItems.GetEnumerator() | ForEach-Object {[pscustomobject]@{name=$_.Key;sha256=(Get-EngineBuildHash @($_.Value))}})
    $taskEnvironmentNormalization=if($taskWindowsEnvironment){'windows-upper-ordinal-v1'}else{'case-sensitive-ordinal-v1'}
    $taskModeKey=if($RestoreMode -ceq 'Locked'){''}else{'|restore=PrivateOffline|source='+[IO.Path]::GetFullPath((Join-Path $taskRoot '.cache/nuget/packages'))}
    if($CompactPaths){$taskModeKey+='|compact-paths=v1'}
    $taskGlobalKey=Get-EngineBuildFileKey @($taskGlobal) ('engine-build-v2|Release|win-x64|'+$Runtime+'|development='+$Development+'|shader-dev=false-v1|audit-off|native='+$NativeFingerprint+'|environment-normalization='+$taskEnvironmentNormalization+'|environment='+$taskEnvironmentKey+$taskModeKey) $taskDigests
    $taskInputLines=@($taskGlobalKey)+@($taskProjects.Values | Sort-Object Path | ForEach-Object {$_.Path+':'+$_.InputKey})
    $taskRestoreFiles=@($taskGlobal)+@($taskProjects.Values | ForEach-Object {$_.Files | Where-Object {[IO.Path]::GetExtension($_) -cne '.cs'}})
    $taskRestoreKey=Get-EngineBuildFileKey $taskRestoreFiles ('restore-v2|'+$taskGlobalKey) $taskDigests
    $taskGlobalFiles=@($taskGlobal | Sort-Object -CaseSensitive | ForEach-Object {[pscustomobject]@{path=$_;sha256=$taskDigests[$_].Hash.ToLowerInvariant()}})
    [pscustomobject]@{Projects=@($taskProjects.Values);GlobalKey=$taskGlobalKey;InputKey=(Get-EngineBuildHash $taskInputLines);RestoreKey=$taskRestoreKey;EnvironmentEntries=$taskEnvironmentEntries;GlobalFiles=$taskGlobalFiles}
    }finally{foreach($taskDigest in $taskDigests.Values){$taskDigest.Stream.Dispose()}}
}
function Get-EngineCliInputKey([string]$Root,[string]$Project,[string]$Dotnet){(Get-EngineCliInputGraph $Root $Project $Dotnet).InputKey}

function Assert-EngineBuildDirectory([string]$Directory,[string]$Boundary,[switch]$SkipSubtree){
    $taskChecked=[IO.Path]::GetFullPath($Directory);$taskBoundary=[IO.Path]::GetFullPath($Boundary)
    if($taskChecked -ine $taskBoundary -and -not $taskChecked.StartsWith($taskBoundary+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Build cache path escaped its boundary.'}
    while($taskChecked){
        if((Test-Path -LiteralPath $taskChecked) -and ((Get-Item -LiteralPath $taskChecked).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Build cache path must not be redirected.'}
        $taskChecked=[IO.Path]::GetDirectoryName($taskChecked)
    }
    if(-not $SkipSubtree -and (Test-Path -LiteralPath $Directory -PathType Container)){
        foreach($taskSubdirectory in Get-ChildItem -LiteralPath $Directory -Directory -Recurse -Force){if($taskSubdirectory.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Build cache subtree must not be redirected.'}}
    }
}
function Get-EngineBuildParallelDigests([string[]]$Paths){
    # Parallel callers validate the complete layout and bytes in managed code.
    # Sequential warm callers still avoid loading the compiler for Add-Type.
    if(-not('EngineBuildPublicationScannerV2' -as [type])){
        Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
public static class EngineBuildPublicationScannerV2
{
    public sealed class Digest
    {
        public string Path { get; set; }
        public string Name { get; set; }
        public long Bytes { get; set; }
        public string Sha256 { get; set; }
    }
    private static void RejectLinkAncestors(string root)
    {
        for (string path = root; path != null; path = System.IO.Path.GetDirectoryName(path))
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Build cache path must not be redirected.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
    public static Digest[] Tree(string directory, bool topLevelOnly)
    {
        string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory));
        RejectLinkAncestors(root);
        if (!Directory.Exists(root)) return Array.Empty<Digest>();
        var pending = new System.Collections.Generic.Stack<DirectoryInfo>();
        var paths = new System.Collections.Generic.List<string>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count != 0)
        {
            var current = pending.Pop();
            foreach (var entry in current.EnumerateFileSystemInfos())
            {
                var attributes = entry.Attributes;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Build cache entry must not be redirected.");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push((DirectoryInfo)entry);
                else if (!topLevelOnly || current.FullName.Equals(root, StringComparison.Ordinal)) paths.Add(entry.FullName);
            }
        }
        paths.Sort(StringComparer.Ordinal);
        var digests = Scan(paths.ToArray());
        foreach (var digest in digests) digest.Name = System.IO.Path.GetRelativePath(root, digest.Path);
        return digests;
    }
    public static Digest[] Scan(string[] paths)
    {
        var digests = new Digest[paths.Length];
        Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, index =>
        {
            string path = paths[index];
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Build cache file must not be redirected.");
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long bytes = stream.Length;
            string hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            digests[index] = new Digest { Path = path, Bytes = bytes, Sha256 = hash };
        });
        return digests;
    }
}
'@
    }
    [EngineBuildPublicationScannerV2]::Scan($Paths)
}
function Get-EngineBuildTree([string]$Directory,[switch]$TopLevelOnly,[switch]$Parallel){
    if(-not(Test-Path -LiteralPath $Directory -PathType Container)){return @()}
    if($Parallel){
        # Load once; the complete managed scan uses one bounded worker pool.
        if(-not('EngineBuildPublicationScannerV2' -as [type])){$null=Get-EngineBuildParallelDigests @()}
        foreach($taskDigest in [EngineBuildPublicationScannerV2]::Tree($Directory,[bool]$TopLevelOnly)){
            [pscustomobject]@{name=$taskDigest.Name;bytes=$taskDigest.Bytes;sha256=$taskDigest.Sha256}
        }
        return
    }
    Assert-EngineBuildDirectory $Directory $Directory -SkipSubtree
    $taskTreeRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Directory))
    $taskDirectories=[Collections.Generic.Stack[IO.DirectoryInfo]]::new();$taskDirectories.Push([IO.DirectoryInfo]::new($taskTreeRoot))
    $taskPaths=[Collections.Generic.List[string]]::new()
    while($taskDirectories.Count){
        $taskDirectory=$taskDirectories.Pop()
        foreach($taskEntry in $taskDirectory.EnumerateFileSystemInfos()){
            # Check before traversing/opening, including hidden and system entries.
            if($taskEntry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Build cache entry must not be redirected.'}
            if($taskEntry.Attributes -band [IO.FileAttributes]::Directory){$taskDirectories.Push([IO.DirectoryInfo]$taskEntry)}
            elseif(-not $TopLevelOnly -or $taskDirectory.FullName -ceq $taskTreeRoot){$taskPaths.Add($taskEntry.FullName)}
        }
    }
    $taskPaths.Sort([StringComparer]::Ordinal)

    foreach($taskPath in $taskPaths){
        $taskStream=[IO.File]::Open($taskPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        try{[pscustomobject]@{name=[IO.Path]::GetRelativePath($taskTreeRoot,$taskPath);bytes=$taskStream.Length;sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskStream))}}
        finally{$taskStream.Dispose()}
    }
}
function Test-EngineBuildManifest($Actual,$Expected){
    $taskActual=@($Actual);$taskExpected=@($Expected)
    if(-not $taskExpected.Count -or $taskActual.Count -ne $taskExpected.Count){return $false}
    for($taskIndex=0;$taskIndex -lt $taskActual.Count;$taskIndex++){
        if($taskActual[$taskIndex].name -cne $taskExpected[$taskIndex].name -or $taskActual[$taskIndex].bytes -ne $taskExpected[$taskIndex].bytes -or $taskActual[$taskIndex].sha256 -cne $taskExpected[$taskIndex].sha256){return $false}
    }
    return $true
}
function Test-EngineBuildTree([string]$Directory,$Files){
    try{
        Test-EngineBuildManifest @(Get-EngineBuildTree $Directory) $Files
    }catch{return $false}
}
function Write-EngineBuildReceipt([string]$Path,$Receipt){
    $taskTemporary=$Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    try{[IO.File]::WriteAllText($taskTemporary,($Receipt | ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false));[IO.File]::Move($taskTemporary,$Path,$true)}
    finally{if(Test-Path -LiteralPath $taskTemporary){Remove-Item -LiteralPath $taskTemporary}}
}
function Invoke-EngineCliBuildStage([string]$Root,[string]$Dotnet,[string[]]$Arguments,$NativeEnvironment=$null,[string]$Log=$null){
    if($NativeEnvironment){
        $taskResult=Invoke-EngineNativeBuildCommand -Environment $NativeEnvironment -Executable $Dotnet -Arguments $Arguments -WorkingDirectory $Root
        $taskOutput=$taskResult.StandardOutput+$taskResult.StandardError;$taskExit=$taskResult.ExitCode
    }else{
        $taskInfo=[Diagnostics.ProcessStartInfo]::new($Dotnet);$taskInfo.WorkingDirectory=$Root;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
        $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
        foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
        $taskProcess=[Diagnostics.Process]::Start($taskInfo)
        try{$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskOutput=$taskOut.GetAwaiter().GetResult()+$taskError.GetAwaiter().GetResult();$taskExit=$taskProcess.ExitCode}finally{$taskProcess.Dispose()}
    }
    [Console]::Error.Write($taskOutput);if($Log){[IO.File]::WriteAllText($Log,$taskOutput)}
    if($taskExit -ne 0){throw ('CLI build failed (exit '+$taskExit+').')}
}

function Assert-EngineBuildCompilerPaths($Graph,[string]$Artifacts,[int]$MaximumLength){
    if($MaximumLength -le 0){return}
    foreach($taskNode in $Graph.Projects){
        # Bound the longest generated file in the fixed, single-framework SDK
        # profile before any MSBuild call, including a Native tool bootstrap.
        $taskGeneratedPath=Join-Path $Artifacts ('obj/'+$taskNode.Name+'/release_win-x64/'+$taskNode.Name+'.GeneratedMSBuildEditorConfig.editorconfig')
        if($taskGeneratedPath.Length -gt $MaximumLength){throw 'BUILD_CACHE_UNSUPPORTED: compiler output path exceeds the bounded Windows build profile.'}
    }
}
function Get-EngineBuildNativeSnapshotKey([string]$Root){
    $taskEntries=[Collections.Generic.List[string]]::new()
    foreach($taskVariable in [Environment]::GetEnvironmentVariables().GetEnumerator()){
        $taskName=[string]$taskVariable.Key;if($IsWindows){$taskName=$taskName.ToUpperInvariant()}
        $taskEntries.Add($taskName+':'+(Get-EngineBuildHash @([string]$taskVariable.Value)))
    }
    $taskOrdered=$taskEntries.ToArray();[Array]::Sort($taskOrdered,[StringComparer]::Ordinal)
    $taskLines=@('console-native-tools-v1',$Root)+$taskOrdered
    foreach($taskRelative in @('eng/private/native-build-environment.ps1','eng/dependencies.json','Directory.Build.props')){
        $taskPath=Join-Path $Root $taskRelative
        $taskLines+=($taskRelative+':'+(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash)
    }
    Get-EngineBuildHash $taskLines
}
function Get-EngineBuildNativeSnapshotHash($Snapshot){
    Get-EngineBuildHash @('console-native-tools-v1',[string]$Snapshot.inputKey,[string]$Snapshot.fingerprint,[string]$Snapshot.state)
}
function Get-EngineBuildNativeEnvironment([string]$Root,[string]$SnapshotPath,[string]$SnapshotKey){
    $taskSnapshot=$null
    if(Test-Path -LiteralPath $SnapshotPath){
        if((Get-Item -LiteralPath $SnapshotPath).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'BUILD_CACHE_UNSUPPORTED: redirected Native tool snapshot.'}
        try{
            $taskStream=[IO.File]::Open($SnapshotPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            try{
                if($taskStream.Length -gt 524288){throw 'Native tool snapshot exceeds its bound.'}
                $taskReader=[IO.StreamReader]::new($taskStream,[Text.Encoding]::UTF8,$true,1024,$true)
                try{$taskSnapshot=$taskReader.ReadToEnd() | ConvertFrom-Json}finally{$taskReader.Dispose()}
            }finally{$taskStream.Dispose()}
            if($taskSnapshot -isnot [pscustomobject] -or $taskSnapshot.state -isnot [string] -or
                $taskSnapshot.inputKey -isnot [string] -or $taskSnapshot.fingerprint -isnot [string] -or
                ($taskSnapshot.schema -isnot [int] -and $taskSnapshot.schema -isnot [long]) -or
                $taskSnapshot.sha256 -isnot [string] -or $taskSnapshot.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
                $taskSnapshot.schema -ne 1 -or $taskSnapshot.inputKey -cne $SnapshotKey -or
                $taskSnapshot.fingerprint -cnotmatch '^[0-9a-f]{64}$' -or
                $taskSnapshot.sha256 -cne (Get-EngineBuildNativeSnapshotHash $taskSnapshot)){$taskSnapshot=$null}
        }catch{$taskSnapshot=$null}
    }
    if($null -ne $taskSnapshot){
        $taskNames=@('ENGINE_NATIVE_BUILD_ENVIRONMENT_V1','PATH','LIB','IlcUseEnvironmentalTools')
        $taskOriginal=@{};foreach($taskName in $taskNames){$taskOriginal[$taskName]=[Environment]::GetEnvironmentVariable($taskName)}
        $taskResumed=$null
        try{
            $taskState=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([string]$taskSnapshot.state)) | ConvertFrom-Json
            [Environment]::SetEnvironmentVariable('ENGINE_NATIVE_BUILD_ENVIRONMENT_V1',[string]$taskSnapshot.state)
            [Environment]::SetEnvironmentVariable('PATH',([string]$taskState.ToolsDirectory+';'+$taskOriginal.PATH))
            [Environment]::SetEnvironmentVariable('LIB',[string]$taskState.LibraryPath)
            [Environment]::SetEnvironmentVariable('IlcUseEnvironmentalTools','true')
            # A rejected snapshot must never discover under temporary values.
            $taskResumed=Get-EngineNativeBuildEnvironment -Root $Root -PackagesRoot $env:NUGET_PACKAGES -RequireExistingState
            if($taskResumed.Fingerprint -cne $taskSnapshot.fingerprint){
                $null=$script:taskNativeBuildEnvironments.Remove($taskResumed.Key);$taskResumed=$null
            }
        }catch{$taskResumed=$null}
        finally{
            foreach($taskName in $taskNames){
                if($null -eq $taskOriginal[$taskName]){Remove-Item -LiteralPath ('Env:\'+$taskName) -ErrorAction SilentlyContinue}
                else{[Environment]::SetEnvironmentVariable($taskName,$taskOriginal[$taskName])}
            }
        }
        if($null -ne $taskResumed){$taskResumed.Origin='checked-snapshot';return $taskResumed}
    }
    Get-EngineNativeBuildEnvironment -Root $Root -PackagesRoot $env:NUGET_PACKAGES
}
function Save-EngineBuildNativeSnapshot([string]$Path,[string]$InputKey,$Native){
    if($Native.Origin -ceq 'checked-snapshot'){return}
    $taskState=$script:taskNativeBuildEnvironments[$Native.Key]
    if($null -eq $taskState){throw 'Native environment lost its checked state.'}
    $taskSnapshot=[pscustomobject]@{schema=1;inputKey=$InputKey;fingerprint=$Native.Fingerprint;
        state=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($taskState | ConvertTo-Json -Depth 8 -Compress)));sha256=''}
    $taskSnapshot.sha256=Get-EngineBuildNativeSnapshotHash $taskSnapshot
    Write-EngineBuildReceipt $Path $taskSnapshot
}
function Get-EngineCliProduct {
    param([string]$Root,[string]$Project,[string]$Identity,[string]$Assembly,
        [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[switch]$GameDevelopment,[string]$CacheDirectory,[string]$EvidenceDirectory,
        [ValidateSet('Locked','PrivateOffline')][string]$RestoreMode='Locked',[switch]$RequireSupported,[switch]$CompactPaths,[switch]$CacheNativeEnvironment,
        [ValidateRange(0,32767)][int]$MaximumCompilerPathLength=0,[string]$Dotnet,[switch]$SingleProcess,[ValidateRange(0,4)][int]$SdkWorkers=0,[string]$SdkSharedIL)
    if($Identity -cnotmatch '^[a-z][a-z0-9-]{0,63}$' -or $Assembly -cnotmatch '^[A-Za-z][A-Za-z0-9.]{0,127}$'){throw 'Invalid CLI cache identity.'}
    if($MaximumCompilerPathLength -gt 0 -and -not $RequireSupported){throw 'Compiler path bounds require the supported build profile.'}
    $taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskRoot=[IO.Path]::GetFullPath($Root)
    $taskDotnet=if($Dotnet){[IO.Path]::GetFullPath($Dotnet)}else{Join-Path $taskRoot '.tools/dotnet/dotnet.exe'};$taskProject=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Project)){$Project}else{Join-Path $taskRoot $Project}))
    $taskCacheRoot=if($CacheDirectory){[IO.Path]::GetFullPath($CacheDirectory)}else{Join-Path $taskRoot '.cache/cli-build'}
    Assert-EngineBuildDirectory $taskCacheRoot $taskRoot
    $null=New-Item -ItemType Directory -Path $taskCacheRoot -Force
    $taskProfile=$Runtime.ToLowerInvariant()+'-'+[bool]$GameDevelopment
    if($RestoreMode -ceq 'PrivateOffline'){$taskProfile+='-po'}
    $taskCompilerArtifacts=Join-Path $taskCacheRoot $(if($CompactPaths){'a'}else{'artifacts/'+$taskProfile})
    $taskLock=$null;$taskLockWatch=[Diagnostics.Stopwatch]::StartNew()
    while(-not $taskLock){
        try{$taskLock=[IO.File]::Open((Join-Path $taskCacheRoot 'build.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)}
        catch [IO.IOException]{if($taskLockWatch.Elapsed.TotalSeconds -ge 60){throw 'CLI build cache is busy.'};Start-Sleep -Milliseconds 100}
    }
    $taskPreflightMs=0.0;$taskNativePreparationMs=0.0;$taskInputGraphCount=0;$taskNativeEnvironmentOrigin=$null
    try{
        . (Join-Path $taskRoot 'eng/storage-guard.ps1')
        $taskNative=$null;$taskNativeFingerprint=''
        if($Runtime -ceq 'NativeAOT'){
            $taskNativePreparationWatch=[Diagnostics.Stopwatch]::StartNew()
            $taskNativeSnapshot=Join-Path $taskCacheRoot 'native-environment.json';$taskNativeSnapshotKey=$null
            try{
                . (Join-Path $taskRoot 'eng/private/native-build-environment.ps1')
                if($CacheNativeEnvironment){
                    $taskNativeSnapshotKey=Get-EngineBuildNativeSnapshotKey $taskRoot
                    $taskNative=Get-EngineBuildNativeEnvironment $taskRoot $taskNativeSnapshot $taskNativeSnapshotKey
                }else{$taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES}
            }
            catch{
                $taskNativeFailure=$_
                # Discovery is read-only. Only a possible tool bootstrap needs
                # an extra graph before MSBuild. Also preserve unsupported-first
                # diagnostics if discovery itself failed for another reason.
                if($RequireSupported){
                    $taskPreflightWatch=[Diagnostics.Stopwatch]::StartNew()
                    $taskNativePreflight=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet $Runtime ([bool]$GameDevelopment) '' $RestoreMode ([bool]$CompactPaths);$taskInputGraphCount++
                    Assert-EngineBuildCompilerPaths $taskNativePreflight $taskCompilerArtifacts $MaximumCompilerPathLength
                    $taskPreflightMs=$taskPreflightWatch.Elapsed.TotalMilliseconds
                }
                $taskMissingMessage=$taskNativeFailure.Exception.Message
                $taskMissingPath=if($taskMissingMessage.StartsWith('NativeAOT tool prerequisite missing: ')){$taskMissingMessage.Substring(37)}elseif($taskMissingMessage.StartsWith('NativeAOT directory disappeared: ')){$taskMissingMessage.Substring(33)}else{''}
                if(-not $taskMissingPath -or -not [IO.Path]::GetFullPath($taskMissingPath).StartsWith([IO.Path]::GetFullPath($env:NUGET_PACKAGES).TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw $taskNativeFailure}
                # A cold package cache cannot provide a checked Native fingerprint.
                # Restore pinned tools first, then discover and key the actual tools.
                $taskBootstrapArtifacts=Join-Path $taskCacheRoot ('bootstrap/'+$(if($CompactPaths){'a'}else{$taskProfile}))
                Assert-ProjectStorageSpace $taskRoot
                $taskBootstrapCommon=@('-p:NuGetAudit=false','--artifacts-path',$taskBootstrapArtifacts)
                $taskBootstrapRestore=@('--locked-mode')
                if($RestoreMode -ceq 'PrivateOffline'){
                    $taskBootstrapCommon+=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskBootstrapArtifacts 'unused-private.lock.json')))
                    $taskBootstrapRestore=@('--source',(Join-Path $taskRoot '.cache/nuget/packages'))
                }
                Invoke-EngineCliBuildStage $taskRoot $taskDotnet (@('restore',(Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'))+$taskBootstrapRestore+$taskBootstrapCommon)
                $taskBootstrapProject=@('restore',$taskProject,'-r','win-x64','-p:PublishAot=true')+$taskBootstrapRestore+$taskBootstrapCommon
                if($GameDevelopment){$taskBootstrapProject+='-p:EnableGameDevelopment=true'}
                Invoke-EngineCliBuildStage $taskRoot $taskDotnet $taskBootstrapProject
                $taskNative=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
            }
            $taskNativeFingerprint=$taskNative.Fingerprint
            $taskNativePreparationMs=$taskNativePreparationWatch.Elapsed.TotalMilliseconds-$taskPreflightMs
            $taskNativeEnvironmentOrigin=$taskNative.Origin
        }
        $taskUnsupported=$false
        try{$taskGraph=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet $Runtime ([bool]$GameDevelopment) $taskNativeFingerprint $RestoreMode ([bool]$CompactPaths);$taskInputGraphCount++}
        catch{if($RequireSupported -or -not $_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED:')){throw};$taskUnsupported=$true;$taskGraph=$null;[Console]::Error.WriteLine('[startup] '+$_.Exception.Message+' Full build; no reuse.')}
        if($taskGraph){Assert-EngineBuildCompilerPaths $taskGraph $taskCompilerArtifacts $MaximumCompilerPathLength}
        if($CacheNativeEnvironment -and $taskGraph -and $taskNative){Save-EngineBuildNativeSnapshot $taskNativeSnapshot $taskNativeSnapshotKey $taskNative}
        $taskInputMs=$taskWatch.Elapsed.TotalMilliseconds
        $taskInputDiagnostics=if($taskGraph){[pscustomobject]@{globalKey=$taskGraph.GlobalKey;environmentEntries=$taskGraph.EnvironmentEntries;globalFiles=$taskGraph.GlobalFiles}}else{$null}
        $taskScope=Get-EngineBuildHash @($taskProject)
        $taskReceiptPath=Join-Path $taskCacheRoot ($Identity+'-'+$taskProfile+'-'+$taskScope.Substring(0,12)+'.json')
        $taskSaved=$null
        if(Test-Path -LiteralPath $taskReceiptPath -PathType Leaf){try{if((Get-Item -LiteralPath $taskReceiptPath).Length -le 4194304){$taskSaved=Get-Content -LiteralPath $taskReceiptPath -Raw | ConvertFrom-Json}}catch{}}
        if(-not $taskUnsupported -and $taskSaved -and $taskSaved.schema -eq 2 -and $taskSaved.inputKey -ceq $taskGraph.InputKey -and $taskSaved.assembly -ceq $Assembly -and $taskSaved.products -cmatch '^products[\\/][a-z0-9-]+[\\/][a-f0-9]{32}$'){
            $taskAccepted=Join-Path $taskCacheRoot $taskSaved.products
            $taskRequiredNames=if($Runtime -ceq 'CoreCLR'){@(($Assembly+'.dll'),($Assembly+'.deps.json'),($Assembly+'.runtimeconfig.json'))}else{@($Assembly+'.exe')}
            if(@($taskRequiredNames | Where-Object {$_ -cnotin $taskSaved.files.name}).Count -eq 0 -and (Test-EngineBuildTree $taskAccepted $taskSaved.files)){
                [Console]::Error.WriteLine('[startup] products reused; restore/build skipped')
                return [pscustomobject]@{Products=$taskAccepted;Files=@($taskSaved.files);CacheHit=$true;InputKey=$taskGraph.InputKey;InputDiagnostics=$taskInputDiagnostics;TotalMs=$taskWatch.Elapsed.TotalMilliseconds;RestoreMs=0.0;BuildMs=0.0;InputMs=$taskInputMs;PreflightMs=$taskPreflightMs;NativePreparationMs=$taskNativePreparationMs;InputGraphCount=$taskInputGraphCount;NativeEnvironmentOrigin=$taskNativeEnvironmentOrigin;InvalidatedProjects=@();Runtime=$Runtime;ReuseSupported=$true}
            }
        }
        $taskStateWatch=[Diagnostics.Stopwatch]::StartNew()
        Assert-ProjectStorageSpace $taskRoot
        $taskArtifactScope=if($taskUnsupported){'fallback-'+[Guid]::NewGuid().ToString('N')}elseif($CompactPaths){'a'}else{$taskProfile}
        $taskKeepIntermediates=$env:ENGINE_BUILD_KEEP_INTERMEDIATES -ceq '1'
        if($taskKeepIntermediates){$taskArtifactScope='r'+[Guid]::NewGuid().ToString('N').Substring(0,8)}
        $taskArtifacts=Join-Path $taskCacheRoot $(if($taskKeepIntermediates){$taskArtifactScope}elseif($CompactPaths -and -not $taskUnsupported){'a'}else{'artifacts/'+$taskArtifactScope})
        if($taskGraph){Assert-EngineBuildCompilerPaths $taskGraph $taskArtifacts $MaximumCompilerPathLength}
        $taskStateRoot=Join-Path $taskCacheRoot ('states/'+$taskArtifactScope);$null=New-Item -ItemType Directory -Path $taskStateRoot -Force
        $taskRestorePath=Join-Path $taskStateRoot ('restore-'+$taskScope+'.json');$taskRestoreSaved=$null
        if(Test-Path -LiteralPath $taskRestorePath){try{$taskRestoreSaved=Get-Content -LiteralPath $taskRestorePath -Raw | ConvertFrom-Json}catch{}}
        $taskNeedRestore=$taskUnsupported -or -not $taskRestoreSaved -or $taskRestoreSaved.key -cne $taskGraph.RestoreKey
        if(-not $taskNeedRestore){
            $taskExpectedNames=@($taskGraph.Projects.Name | Sort-Object -CaseSensitive)
            $taskSavedNames=@($taskRestoreSaved.projects.name | Sort-Object -CaseSensitive)
            if(($taskExpectedNames -join "`n") -cne ($taskSavedNames -join "`n")){$taskNeedRestore=$true}
        }
        if(-not $taskNeedRestore){
            foreach($taskRestoreProject in $taskRestoreSaved.projects){
                $taskActualRestore=@(Get-EngineBuildTree (Join-Path $taskArtifacts ('obj/'+$taskRestoreProject.name)) -TopLevelOnly)
                if('project.assets.json' -cnotin $taskActualRestore.name -or ($taskActualRestore | ConvertTo-Json -Depth 4 -Compress) -cne ($taskRestoreProject.files | ConvertTo-Json -Depth 4 -Compress)){$taskNeedRestore=$true;break}
            }
        }
        $taskCommon=@('-r','win-x64','-p:NuGetAudit=false','-p:EnableShaderDevelopmentWorker=false','--artifacts-path',$taskArtifacts)
        if($SingleProcess){$taskCommon+=@('-m:1','-nr:false','-p:UseSharedCompilation=false')}
        if($SdkWorkers){
            $taskCommon+=@("-m:$SdkWorkers",'-nr:false',('-p:CustomAfterMicrosoftCommonTargets='+(Join-Path $taskRoot 'eng/private/sdk-compile.targets')))
        }
        if($SdkSharedIL){$taskCommon+="-p:SdkSharedIL=$SdkSharedIL"}
        $taskRestoreArguments=@('--locked-mode')
        if($RestoreMode -ceq 'PrivateOffline'){
            $taskCommon+=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifacts 'unused-private.lock.json')))
            $taskRestoreArguments=@('--source',(Join-Path $taskRoot '.cache/nuget/packages'))
        }
        if(-not $taskUnsupported -or $GameDevelopment){$taskCommon+=('-p:EnableGameDevelopment='+([bool]$GameDevelopment).ToString().ToLowerInvariant())}
        $taskRestoreAot=$Runtime -ceq 'NativeAOT' -or -not $GameDevelopment
        $taskRestoreMs=0.0;$taskBuildMs=0.0
        if($taskNeedRestore){
            $taskStage=[Diagnostics.Stopwatch]::StartNew()
            Invoke-EngineCliBuildStage $taskRoot $taskDotnet (@('restore',$taskProject,('-p:PublishAot='+$taskRestoreAot.ToString().ToLowerInvariant()))+$taskRestoreArguments+$taskCommon)
            $taskRestoreMs=$taskStage.Elapsed.TotalMilliseconds
            if(-not $taskUnsupported){
                $taskRestoreProjects=@($taskGraph.Projects | ForEach-Object {[pscustomobject]@{name=$_.Name;files=@(Get-EngineBuildTree (Join-Path $taskArtifacts ('obj/'+$_.Name)) -TopLevelOnly)}})
                Write-EngineBuildReceipt $taskRestorePath ([pscustomobject]@{key=$taskGraph.RestoreKey;projects=$taskRestoreProjects})
            }
        }
        $taskDirty=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $verifiedSdkObj=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        if(-not $taskUnsupported){
            foreach($taskNode in $taskGraph.Projects){
                $taskStatePath=Join-Path $taskStateRoot ($taskNode.Name+'.json');$taskState=$null
                if(Test-Path -LiteralPath $taskStatePath){try{$taskState=Get-Content -LiteralPath $taskStatePath -Raw | ConvertFrom-Json}catch{}}
                $taskStateBin=Join-Path $taskArtifacts ('bin/'+$taskNode.Name)
                if($taskState -and $taskState.binGeneration){
                    if($taskState.binGeneration -cmatch '^products[\\/][a-z0-9-]+[\\/][a-f0-9]{32}$'){$taskStateBin=Join-Path $taskCacheRoot $taskState.binGeneration}else{$taskState=$null}
                }
                $trusted=$taskState -and $taskState.project -ceq $taskNode.Path -and $taskState.globalKey -ceq $taskGraph.GlobalKey -and
                    (Test-EngineBuildTree (Join-Path $taskArtifacts ('obj/'+$taskNode.Name)) $taskState.obj) -and
                    (Test-EngineBuildTree $taskStateBin $taskState.bin)
                # SDK graphs hash evaluated references, generated files and source
                # before CoreCompile. Keep verified ref/obj on source-only edits.
                if($SdkWorkers -and $trusted -and !$taskNeedRestore){$null=$verifiedSdkObj.Add($taskNode.Path)}
                if(!$trusted -or $taskState.inputKey -cne $taskNode.InputKey -or $taskState.closureKey -cne $taskNode.ClosureKey){
                    $null=$taskDirty.Add($taskNode.Path)
                }
            }
            do{
                $taskAdded=$false
                foreach($taskNode in $taskGraph.Projects){if(-not $taskDirty.Contains($taskNode.Path) -and @($taskNode.References | Where-Object {$taskDirty.Contains($_)}).Count){$null=$taskDirty.Add($taskNode.Path);$taskAdded=$true}}
            }while($taskAdded)
            foreach($taskNode in $taskGraph.Projects | Where-Object {$taskDirty.Contains($_.Path)}){
                foreach($taskKind in @('obj','bin')){
                    if($taskKind -eq 'obj' -and $verifiedSdkObj.Contains($taskNode.Path)){continue}
                    $taskPath=[IO.Path]::GetFullPath((Join-Path $taskArtifacts ($taskKind+'/'+$taskNode.Name)))
                    Assert-EngineBuildDirectory $taskPath $taskArtifacts
                    if(Test-Path -LiteralPath $taskPath){
                        if((Get-Item -LiteralPath $taskPath).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Build artifacts must not be redirected.'}
                        # Restore files live at obj root; configuration directories are compiler-owned.
                        foreach($taskChild in Get-ChildItem -LiteralPath $taskPath -Directory){
                            if($taskChild.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Build artifacts must not be redirected.'}
                            Remove-Item -LiteralPath $taskChild.FullName -Recurse -Force
                        }
                    }
                }
            }
        }
        $taskBin=Join-Path $taskArtifacts ('bin/'+[IO.Path]::GetFileNameWithoutExtension($taskProject)+'/release_win-x64')
        $taskStageProducts=if($Runtime -ceq 'NativeAOT'){Join-Path $taskCacheRoot ('staging/'+$Identity+'/'+[Guid]::NewGuid().ToString('N'))}else{$taskBin}
        $taskBuildArguments=@($(if($Runtime -ceq 'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','--no-restore',('-p:PublishAot='+($Runtime -ceq 'NativeAOT').ToString().ToLowerInvariant()))+$taskCommon
        if($Runtime -ceq 'NativeAOT'){$taskBuildArguments+=@('-o',$taskStageProducts)}
        if($SdkWorkers -and !$taskUnsupported){$taskBuildArguments+='-p:SdkVerifiedObj=true'}
        if($taskUnsupported){$taskBuildArguments+='--no-incremental'}
        if($EvidenceDirectory){$null=New-Item -ItemType Directory -Path $EvidenceDirectory -Force;$taskBuildArguments+=@('-clp:PerformanceSummary',('-bl:'+(Join-Path $EvidenceDirectory 'build.binlog')))}
        $taskStateMs=$taskStateWatch.Elapsed.TotalMilliseconds-$taskRestoreMs
        $taskStage=[Diagnostics.Stopwatch]::StartNew();$taskLog=if($EvidenceDirectory){Join-Path $EvidenceDirectory 'build.log'}else{$null}
        Invoke-EngineCliBuildStage $taskRoot $taskDotnet $taskBuildArguments $taskNative $taskLog
        $taskBuildMs=$taskStage.Elapsed.TotalMilliseconds
        $taskPublicationWatch=[Diagnostics.Stopwatch]::StartNew()
        if(-not $taskUnsupported -and (Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet $Runtime ([bool]$GameDevelopment) $taskNativeFingerprint $RestoreMode ([bool]$CompactPaths)).InputKey -cne $taskGraph.InputKey){throw 'CLI source changed during build; retry with stable inputs.'}
        $taskPublicationSourceMs=$taskPublicationWatch.Elapsed.TotalMilliseconds
        $taskPublicationStage=[Diagnostics.Stopwatch]::StartNew()
        $taskRequired=$Assembly+$(if($Runtime -ceq 'NativeAOT'){'.exe'}else{'.dll'})
        if(-not(Test-Path -LiteralPath (Join-Path $taskStageProducts $taskRequired) -PathType Leaf)){throw 'Build product is missing.'}
        if($Runtime -ceq 'CoreCLR'){foreach($taskSuffix in @('.deps.json','.runtimeconfig.json')){if(-not(Test-Path -LiteralPath (Join-Path $taskStageProducts ($Assembly+$taskSuffix)) -PathType Leaf)){throw 'Required executable metadata is missing.'}}}
        $taskFiles=@(Get-EngineBuildTree $taskStageProducts -Parallel)
        if(-not $taskFiles.Count -or $taskFiles.Count -gt 4096){throw 'Build product manifest is out of bounds.'}
        $taskProductScanMs=$taskPublicationStage.Elapsed.TotalMilliseconds
        $taskPublicationStage.Restart()
        $taskRelative='products/'+$Identity+'/'+[Guid]::NewGuid().ToString('N');$taskAccepted=Join-Path $taskCacheRoot $taskRelative
        $null=New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($taskAccepted)) -Force
        Assert-EngineBuildDirectory $taskStageProducts $taskCacheRoot
        # Rename the owned output tree instead of copying/rechecking a second set
        # of fresh binaries. Dependencies retain stable bin/obj; the root's bin
        # proof follows this immutable generation. MSBuild recreates its root bin
        # on the next miss from checked obj/dependency outputs.
        [IO.Directory]::Move($taskStageProducts,$taskAccepted)
        $taskAcceptedFiles=@(Get-EngineBuildTree $taskAccepted -Parallel)
        if(-not(Test-EngineBuildManifest $taskAcceptedFiles $taskFiles)){throw 'Build candidate changed during publication.'}
        $taskMoveCheckMs=$taskPublicationStage.Elapsed.TotalMilliseconds
        $taskPublicationStage.Restart()
        if(-not $taskUnsupported){
            foreach($taskNode in $taskGraph.Projects){
                $taskRootGeneration=if($Runtime -ceq 'CoreCLR' -and $taskNode.Path -ceq $taskProject){$taskRelative}else{$null}
                $taskNodeBin=if($taskRootGeneration){$taskAccepted}else{Join-Path $taskArtifacts ('bin/'+$taskNode.Name)}
                # The destination was checked above. Reuse only that observation,
                # never a pre-build artifact tree or a previous transaction.
                $taskNodeBinFiles=if($taskRootGeneration){$taskAcceptedFiles}else{@(Get-EngineBuildTree $taskNodeBin -Parallel)}
                Write-EngineBuildReceipt (Join-Path $taskStateRoot ($taskNode.Name+'.json')) ([pscustomobject]@{project=$taskNode.Path;globalKey=$taskGraph.GlobalKey;inputKey=$taskNode.InputKey;closureKey=$taskNode.ClosureKey;obj=@(Get-EngineBuildTree (Join-Path $taskArtifacts ('obj/'+$taskNode.Name)) -Parallel);binGeneration=$taskRootGeneration;bin=@($taskNodeBinFiles)})
            }
        }
        $taskProjectStateMs=$taskPublicationStage.Elapsed.TotalMilliseconds
        $taskPublicationStage.Restart()
        if(-not $taskUnsupported){Write-EngineBuildReceipt $taskReceiptPath ([pscustomobject]@{schema=2;inputKey=$taskGraph.InputKey;assembly=$Assembly;products=$taskRelative;files=$taskAcceptedFiles})}
        $taskReceiptMs=$taskPublicationStage.Elapsed.TotalMilliseconds
        [pscustomobject]@{Products=$taskAccepted;Files=@($taskAcceptedFiles);CacheHit=$false;InputKey=$(if($taskGraph){$taskGraph.InputKey}else{$null});InputDiagnostics=$taskInputDiagnostics;TotalMs=$taskWatch.Elapsed.TotalMilliseconds;RestoreMs=$taskRestoreMs;BuildMs=$taskBuildMs;InputMs=$taskInputMs;PreflightMs=$taskPreflightMs;NativePreparationMs=$taskNativePreparationMs;InputGraphCount=$taskInputGraphCount;NativeEnvironmentOrigin=$taskNativeEnvironmentOrigin;StateMs=$taskStateMs;PublicationMs=$taskPublicationWatch.Elapsed.TotalMilliseconds;PublicationSourceMs=$taskPublicationSourceMs;ProductScanMs=$taskProductScanMs;MoveCheckMs=$taskMoveCheckMs;ProjectStateMs=$taskProjectStateMs;ReceiptMs=$taskReceiptMs;InvalidatedProjects=$(if($taskGraph){@($taskGraph.Projects | Where-Object {$taskDirty.Contains($_.Path)} | ForEach-Object {$_.Name})}else{@()});Runtime=$Runtime;ReuseSupported=(-not $taskUnsupported)}
    }finally{$taskLock.Dispose()}
}
