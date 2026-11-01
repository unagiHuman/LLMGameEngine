# Only the fixed Sample/SDK source identity targets are normalized here. Unknown
# MSBuild stays with the caller's existing build path, before any build is run.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$CandidateProject,
    [Parameter(Mandatory)][string]$OriginalProject,
    [Parameter(Mandatory)][ValidateSet('CoreCLR','NativeAOT')][string]$Runtime,
    [ValidateSet('Locked','PrivateOffline')][string]$RestoreMode='Locked',
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'build-product-cache.ps1')
. (Join-Path $PSScriptRoot 'development-engine-bundle.ps1')

function Get-DevelopmentXmlKey([Xml.XmlNode]$Node){
    if($Node.NodeType -eq [Xml.XmlNodeType]::Element){
        if($Node.NamespaceURI){throw 'BUILD_CACHE_UNSUPPORTED: development XML namespace.'}
        $taskParts=[Collections.Generic.List[string]]::new();$taskParts.Add('<'+$Node.Name)
        foreach($taskAttribute in $Node.Attributes | Sort-Object Name -CaseSensitive){$taskParts.Add($taskAttribute.Name+'='+$taskAttribute.Value)}
        $taskParts.Add('>')
        foreach($taskChild in $Node.ChildNodes){
            if($taskChild.NodeType -cin @([Xml.XmlNodeType]::Whitespace,[Xml.XmlNodeType]::SignificantWhitespace)){continue}
            if($taskChild.NodeType -eq [Xml.XmlNodeType]::Text -and [string]::IsNullOrWhiteSpace($taskChild.Value)){continue}
            $taskParts.Add((Get-DevelopmentXmlKey $taskChild))
        }
        $taskParts.Add('</'+$Node.Name+'>');return ($taskParts | ConvertTo-Json -Compress)
    }
    if($Node.NodeType -eq [Xml.XmlNodeType]::Text){return ('text:'+($Node.Value | ConvertTo-Json -Compress))}
    throw 'BUILD_CACHE_UNSUPPORTED: extra development target XML node.'
}
function Get-DevelopmentIdentityProfile([xml]$Xml,[string]$Original){
    $taskTargets=@($Xml.SelectNodes('/Project/Target[@Name="BindDevelopmentCompiledSource" or @Name="BindPhysicsCompiledSource"]'))
    if($taskTargets.Count -ne 1){throw 'BUILD_CACHE_UNSUPPORTED: no unique known compiled-source target.'}
    $taskTarget=$taskTargets[0];$taskHashes=@($taskTarget.SelectNodes('GetFileHash'))
    $taskGravity=[string]$taskTarget.Name -ceq 'BindDevelopmentCompiledSource'
    if($taskGravity){$taskSources=@('GravityGateGoalRule.cs','GravityGateModule.cs');$taskSampleNamespace='Samples.GravityGate'}
    else{
        if($taskHashes.Count -ne 1){throw 'BUILD_CACHE_UNSUPPORTED: unknown physics source binding.'}
        $taskLogic=[string]$taskHashes[0].Files
        $taskSampleNamespace=switch -CaseSensitive ($taskLogic){
            'PhysicsWalkLogic.cs'{'Samples.PhysicsWalk'}
            'PhysicsMutableLogic.cs'{'Samples.PhysicsMutable'}
            'PhysicsMutableControllerLogic.cs'{'Samples.PhysicsMutableController'}
            default{throw 'BUILD_CACHE_UNSUPPORTED: unknown physics source binding.'}
        }
        $taskSources=@($taskLogic)
    }
    $taskWriter=$taskTarget.SelectSingleNode('WriteLinesToFile')
    if(-not $taskWriter){throw 'BUILD_CACHE_UNSUPPORTED: identity source writer is missing.'}
    $taskLines=[string]$taskWriter.GetAttribute('Lines')
    $taskNamespaceMatch=[regex]::Match($taskLines,'^namespace ([A-Za-z][A-Za-z0-9_.]*)%3B ')
    if(-not $taskNamespaceMatch.Success){throw 'BUILD_CACHE_UNSUPPORTED: unknown compiled identity namespace.'}
    $taskNamespace=$taskNamespaceMatch.Groups[1].Value;$taskOriginalName=[IO.Path]::GetFileNameWithoutExtension($Original)
    $taskGenerated=$taskNamespace -ceq ('Generated.'+$taskOriginalName) -and $taskOriginalName -cmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$'
    if($taskNamespace -cne $taskSampleNamespace -and -not $taskGenerated){throw 'BUILD_CACHE_UNSUPPORTED: identity namespace does not match Sample/SDK project.'}
    if(-not $taskGenerated -and $taskOriginalName -cne $taskSampleNamespace){throw 'BUILD_CACHE_UNSUPPORTED: Sample project name does not match its identity.'}
    $taskExpectedGravity=@'
<Target Name="BindDevelopmentCompiledSource" BeforeTargets="CoreCompile" Condition="'$(EnableGameDevelopment)' == 'true'">
<GetFileHash Files="GravityGateGoalRule.cs" Algorithm="SHA256"><Output TaskParameter="Items" ItemName="_DevGoalHash" /></GetFileHash><GetFileHash Files="GravityGateModule.cs" Algorithm="SHA256"><Output TaskParameter="Items" ItemName="_DevModuleHash" /></GetFileHash>
<PropertyGroup><_DevIdentityPath>$(IntermediateOutputPath)DevelopmentCompiledIdentity.g.cs</_DevIdentityPath><_DevGoalSha>@(_DevGoalHash->'%(FileHash)')</_DevGoalSha><_DevModuleSha>@(_DevModuleHash->'%(FileHash)')</_DevModuleSha></PropertyGroup>
<WriteLinesToFile File="$(_DevIdentityPath)" Lines="namespace __NAMESPACE__%3B public static class DevelopmentCompiledIdentity { public const string GoalSourceSha256 = &quot;$([System.String]::Copy('$(_DevGoalSha)').ToLowerInvariant())&quot;%3B public const string ModuleSourceSha256 = &quot;$([System.String]::Copy('$(_DevModuleSha)').ToLowerInvariant())&quot;%3B }" Overwrite="true" WriteOnlyWhenDifferent="true" />
<ItemGroup><Compile Include="$(_DevIdentityPath)" /></ItemGroup></Target>
'@
    $taskExpectedPhysics=@'
<Target Name="BindPhysicsCompiledSource" BeforeTargets="CoreCompile" Condition="'$(EnableGameDevelopment)' == 'true'">
<GetFileHash Files="__LOGIC__" Algorithm="SHA256"><Output TaskParameter="Items" ItemName="_LogicHash" /></GetFileHash>
<PropertyGroup><_LogicIdentityPath>$(IntermediateOutputPath)DevelopmentCompiledIdentity.g.cs</_LogicIdentityPath><_LogicSha>@(_LogicHash->'%(FileHash)')</_LogicSha></PropertyGroup>
<WriteLinesToFile File="$(_LogicIdentityPath)" Lines="namespace __NAMESPACE__%3B public static class DevelopmentCompiledIdentity { public const string LogicSha256 = &quot;$([System.String]::Copy('$(_LogicSha)').ToLowerInvariant())&quot;%3B }" Overwrite="true" WriteOnlyWhenDifferent="true" />
<ItemGroup><Compile Include="$(_LogicIdentityPath)" /></ItemGroup></Target>
'@
    [xml]$taskExpected=if($taskGravity){$taskExpectedGravity.Replace('__NAMESPACE__',$taskNamespace)}else{$taskExpectedPhysics.Replace('__NAMESPACE__',$taskNamespace).Replace('__LOGIC__',$taskLogic)}
    if((Get-DevelopmentXmlKey $taskTarget) -cne (Get-DevelopmentXmlKey $taskExpected.DocumentElement)){throw 'BUILD_CACHE_UNSUPPORTED: compiled-source target differs from its fixed template.'}
    foreach($taskOther in $Xml.SelectNodes('/Project/Target')){
        if($taskOther -eq $taskTarget){continue}
        if([string]$taskOther.Name -cne 'CheckLockedWindowsSdk' -or [string]$taskOther.BeforeTargets -cne 'LinkNative' -or [string]$taskOther.Condition -cne "'`$(RuntimeIdentifier)' == 'win-x64' and '`$(PublishAot)' == 'true'" -or $taskOther.SelectNodes('*').Count -ne 1 -or $taskOther.SelectNodes('Error').Count -ne 1 -or $taskOther.Attributes.Count -ne 3){throw 'BUILD_CACHE_UNSUPPORTED: additional development target.'}
        $taskError=$taskOther.SelectSingleNode('Error')
        if($taskError.Attributes.Count -ne 2 -or $taskError.SelectNodes('*').Count -or [string]$taskError.Condition -cnotin @('!Exists(''$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib'')','!Exists(''$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib'') or !Exists(''$(_LockedWindowsSdkRoot)/ucrt/x64/ucrt.lib'')') -or [string]$taskError.Text -cnotin @('Restore eng/WindowsSdk/WindowsSdk.csproj before NativeAOT publish.','Restore eng/WindowsSdk/WindowsSdk.csproj before NativeAOT publishing.')){throw 'BUILD_CACHE_UNSUPPORTED: unknown native prerequisite guard.'}
    }
    [pscustomobject]@{Target=$taskTarget;Namespace=$taskNamespace;Sources=$taskSources;Gravity=$taskGravity;Generated=$taskGenerated}
}
function Assert-DevelopmentReferences([xml]$Xml,[string]$RootPath,[string]$CandidateDirectory,[string]$MirrorDirectory,[bool]$Gravity){
    $taskExpected=if($Gravity){@('Engine.Gameplay','Engine.Gameplay.Windows','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Gameplay.Development','Engine.Reload.CoreClr')}else{@('Engine.Physics.Session','Engine.Rendering.Vulkan','Engine.Development','Engine.Reload.CoreClr')}
    $taskNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($taskReference in $Xml.SelectNodes('/Project/ItemGroup/ProjectReference')){
        $taskInclude=[string]$taskReference.Include
        if($taskInclude -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: dynamic development reference.'}
        $taskReferencePath=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($taskInclude)){$taskInclude}else{Join-Path $CandidateDirectory $taskInclude}));$taskName=[IO.Path]::GetFileNameWithoutExtension($taskReferencePath)
        $taskExpectedPath=Join-Path $RootPath ('src/'+$taskName+'/'+$taskName+'.csproj')
        if($taskName -cnotin $taskExpected -or $taskReferencePath -ine $taskExpectedPath -or -not $taskNames.Add($taskName)){throw 'BUILD_CACHE_UNSUPPORTED: reference outside the fixed Sample/SDK graph.'}
        $taskReference.SetAttribute('Include',[IO.Path]::GetRelativePath($MirrorDirectory,$taskExpectedPath))
    }
    if($taskNames.Count -ne $taskExpected.Count){throw 'BUILD_CACHE_UNSUPPORTED: incomplete fixed Sample/SDK graph.'}
}
function Remove-DevelopmentDefaults([xml]$Xml){
    $taskDefaults=@($Xml.SelectNodes('//EnableGameDevelopment'))
    if($taskDefaults.Count -gt 1){throw 'BUILD_CACHE_UNSUPPORTED: multiple development defaults.'}
    foreach($taskDefault in $taskDefaults){
        if($taskDefault.ParentNode.Name -cne 'PropertyGroup' -or $taskDefault.ParentNode.ParentNode.Name -cne 'Project' -or $taskDefault.ParentNode.Attributes.Count -or $taskDefault.SelectNodes('*').Count -or $taskDefault.InnerText -cne 'true' -or $taskDefault.Attributes.Count -gt 1 -or ($taskDefault.Attributes.Count -eq 1 -and ($taskDefault.Attributes[0].Name -cne 'Condition' -or [string]$taskDefault.Condition -cne "'`$(EnableGameDevelopment)' == ''"))){throw 'BUILD_CACHE_UNSUPPORTED: unknown development default.'}
        $null=$taskDefault.ParentNode.RemoveChild($taskDefault)
    }
}
function Expand-DevelopmentContent([xml]$Xml,[string]$CandidateDirectory,[string]$MirrorDirectory,[string]$RootPath,
    [Collections.Generic.List[object]]$WildcardRoots,[Collections.Generic.Dictionary[string,IO.FileStream]]$ReadStreams){
    $taskProof=[Collections.Generic.List[object]]::new()
    foreach($taskContent in @($Xml.SelectNodes('/Project/ItemGroup/Content[@Include]'))){
        $taskInclude=[string]$taskContent.Include
        if($taskInclude -notmatch '[?*;]'){continue}
        $taskSource=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($taskInclude)){$taskInclude}else{Join-Path $CandidateDirectory $taskInclude}))
        $taskContentRoot=[IO.Path]::GetDirectoryName($taskSource)
        if([IO.Path]::GetFileName($taskSource) -cne '*' -or ($taskContentRoot -ine (Join-Path $CandidateDirectory 'Content') -and $taskContentRoot -ine (Join-Path $RootPath 'assets/gameplay'))){throw 'BUILD_CACHE_UNSUPPORTED: content wildcard outside the fixed one-level inputs.'}
        if($taskContent.Attributes.Count -ne 1 -or @($taskContent.SelectNodes('*') | Where-Object {$_.Name -cnotin @('Link','CopyToOutputDirectory','CopyToPublishDirectory')}).Count){throw 'BUILD_CACHE_UNSUPPORTED: wildcard content has unknown metadata.'}
        $taskLink=$taskContent.SelectSingleNode('Link')
        if($taskLink -and $taskLink.InnerText -cne 'Content/%(Filename)%(Extension)'){throw 'BUILD_CACHE_UNSUPPORTED: wildcard Link is outside the filename template.'}
        if($taskContent.SelectNodes('Link').Count -gt 1){throw 'BUILD_CACHE_UNSUPPORTED: repeated wildcard Link.'}
        Assert-EngineBuildDirectory $taskContentRoot $taskContentRoot
        # Enumerate once, before expanding. These exact names and bytes describe
        # the wildcard's input, including files added beside the known assets.
        # Retain read locks through the final inventory, as for candidate files.
        $taskWildcardFiles=@(Get-EngineBuildTree $taskContentRoot -TopLevelOnly)
        $WildcardRoots.Add([pscustomobject]@{root=$taskContentRoot;before=$taskWildcardFiles;after=$null;stable=$false})
        foreach($taskFile in $taskWildcardFiles){
            $taskFilePath=Join-Path $taskContentRoot $taskFile.name
            if(-not $ReadStreams.ContainsKey($taskFilePath)){$ReadStreams.Add($taskFilePath,[IO.File]::Open($taskFilePath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))}
            $taskContentStream=$ReadStreams[$taskFilePath];$taskContentStream.Position=0
            if($taskContentStream.Length -ne $taskFile.bytes -or [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskContentStream)) -cne $taskFile.sha256){throw 'Wildcard content changed before mirror expansion.'}
            $taskClone=$taskContent.CloneNode($true)
            if($taskContentRoot -ieq (Join-Path $CandidateDirectory 'Content')){$taskClone.SetAttribute('Include',('Content/'+$taskFile.name))}else{$taskClone.SetAttribute('Include',[IO.Path]::GetRelativePath($MirrorDirectory,$taskFilePath))}
            if($taskLink){$taskClone.SelectSingleNode('Link').InnerText='Content/'+$taskFile.name}
            $null=$taskContent.ParentNode.InsertBefore($taskClone,$taskContent)
            $taskProof.Add([pscustomobject]@{source=$taskFilePath;sourceSha256=$taskFile.sha256;include=[string]$taskClone.Include;link=$(if($taskLink){'Content/'+$taskFile.name}else{$null})})
        }
        $null=$taskContent.ParentNode.RemoveChild($taskContent)
    }
    return $taskProof.ToArray()
}
function Convert-DevelopmentExplicitContent([xml]$Xml,[string]$CandidateDirectory,[string]$MirrorDirectory,[string]$RootPath){
    foreach($taskItem in $Xml.SelectNodes('/Project/ItemGroup/Content[@Include] | /Project/ItemGroup/None[@Include]')){
        $taskInclude=[string]$taskItem.Include
        if(-not [IO.Path]::IsPathRooted($taskInclude)){continue}
        if($taskInclude -match '\$\(|[?*;]'){throw 'BUILD_CACHE_UNSUPPORTED: dynamic explicit content.'}
        $taskIncluded=[IO.Path]::GetFullPath($taskInclude)
        if($taskIncluded.StartsWith($CandidateDirectory+'\',[StringComparison]::OrdinalIgnoreCase)){
            $taskItem.SetAttribute('Include',[IO.Path]::GetRelativePath($CandidateDirectory,$taskIncluded))
        }elseif($taskIncluded.StartsWith((Join-Path $RootPath 'assets/gameplay')+'\',[StringComparison]::OrdinalIgnoreCase)){
            $taskItem.SetAttribute('Include',[IO.Path]::GetRelativePath($MirrorDirectory,$taskIncluded))
        }else{throw 'BUILD_CACHE_UNSUPPORTED: explicit content is outside the fixed Sample/SDK inputs.'}
    }
}
function Write-DevelopmentBytes([string]$Path,[byte[]]$Bytes,[string]$Boundary){
    Assert-EngineBuildDirectory $Path $Boundary
    if(Test-Path -LiteralPath $Path -PathType Leaf){
        $taskPrevious=[IO.File]::ReadAllBytes($Path)
        if([Linq.Enumerable]::SequenceEqual[byte]($taskPrevious,$Bytes)){return}
    }
    $null=New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($Path)) -Force
    $taskTemporary=$Path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    try{[IO.File]::WriteAllBytes($taskTemporary,$Bytes);[IO.File]::Move($taskTemporary,$Path,$true)}finally{if(Test-Path -LiteralPath $taskTemporary){Remove-Item -LiteralPath $taskTemporary}}
}
function Assert-DevelopmentInheritedControls([string]$OriginalDirectory,[string]$RootPath){
    $taskAllowed=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$taskParent=$RootPath
    while($taskParent){
        foreach($taskName in @('Directory.Build.props','Directory.Build.targets','Directory.Packages.props','NuGet.Config','nuget.config','global.json','.editorconfig')){$null=$taskAllowed.Add((Join-Path $taskParent $taskName))}
        $taskParent=[IO.Path]::GetDirectoryName($taskParent)
    }
    $taskParent=$OriginalDirectory
    while($taskParent){
        foreach($taskName in @('Directory.Build.props','Directory.Build.targets','Directory.Packages.props','NuGet.Config','nuget.config','global.json','.editorconfig')){
            $taskControl=Join-Path $taskParent $taskName
            if((Test-Path -LiteralPath $taskControl -PathType Leaf) -and -not $taskAllowed.Contains($taskControl)){throw 'BUILD_CACHE_UNSUPPORTED: original game has additional inherited configuration.'}
        }
        $taskParent=[IO.Path]::GetDirectoryName($taskParent)
    }
}
function Get-DevelopmentTreePaths([string]$Directory){
    if(-not(Test-Path -LiteralPath $Directory -PathType Container)){return @()}
    Assert-EngineBuildDirectory $Directory $Directory -SkipSubtree
    $taskTreeRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Directory))
    $taskDirectories=[Collections.Generic.Stack[IO.DirectoryInfo]]::new();$taskDirectories.Push([IO.DirectoryInfo]::new($taskTreeRoot))
    $taskPaths=[Collections.Generic.List[string]]::new()
    while($taskDirectories.Count){
        $taskDirectory=$taskDirectories.Pop()
        foreach($taskEntry in $taskDirectory.EnumerateFileSystemInfos()){
            # Include hidden/system entries and reject redirects before traversal.
            if($taskEntry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Build cache entry must not be redirected.'}
            if($taskEntry.Attributes -band [IO.FileAttributes]::Directory){$taskDirectories.Push([IO.DirectoryInfo]$taskEntry)}
            else{$taskPaths.Add($taskEntry.FullName)}
        }
    }
    $taskPaths.Sort([StringComparer]::Ordinal)
    return $taskPaths.ToArray()
}

$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskLock=$null;$taskOutputReady=$false;$taskEngineBundle=$null
$taskEngineStreams=[Collections.Generic.List[IDisposable]]::new()
$taskStreams=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
$taskWildcardRoots=[Collections.Generic.List[object]]::new()
$taskAdapterTiming=[ordered]@{validationMs=0.0;lockWaitMs=0.0;mirrorPrepareMs=0.0;candidateObservationMs=0.0;transformationMs=0.0;mirrorUpdateMs=0.0;productMs=0.0;postSourceVerificationMs=0.0;receiptPreparationMs=0.0;finalizationMs=0.0}
# Mirror preparation includes its candidate, transformation and update stages.
# Retain every watch so a failure also records the interrupted stage's time.
$taskAdapterWatches=[ordered]@{validationMs=[Diagnostics.Stopwatch]::StartNew();lockWaitMs=$null;mirrorPrepareMs=$null;candidateObservationMs=$null;transformationMs=$null;mirrorUpdateMs=$null;productMs=$null;postSourceVerificationMs=$null;receiptPreparationMs=$null;finalizationMs=$null}
$taskProductTiming=[ordered]@{inputMs=$null;stateMs=$null;publicationMs=$null;publicationSourceMs=$null;productScanMs=$null;moveCheckMs=$null;projectStateMs=$null;receiptMs=$null;nativePreparationMs=$null;preflightMs=$null;inputGraphCount=$null;nativeEnvironmentOrigin=$null}
$taskReceipt=[ordered]@{schema=1;status='failed';products=$null;files=@();cacheHit=$false;inputKey=$null;inputDiagnostics=$null;totalMs=0.0;restoreMs=0.0;buildMs=0.0;productTiming=$taskProductTiming;adapterTiming=$taskAdapterTiming;engineBundle=$null;runtime=$Runtime;restoreMode=$RestoreMode;reuseSupported=$false;actualBuildProject=$null;transformation=$null;diagnostic=$null}
$taskExit=1
try{
    $taskRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
    $taskCandidate=[IO.Path]::GetFullPath($CandidateProject);$taskOriginal=[IO.Path]::GetFullPath($OriginalProject)
    $taskOutput=[IO.Path]::GetFullPath($OutputDirectory);$taskCandidateDirectory=[IO.Path]::GetDirectoryName($taskCandidate)
    $taskCacheRoot=Join-Path $taskRoot '.cache/console-build'
    Assert-EngineBuildDirectory $taskCacheRoot $taskRoot;Assert-EngineBuildDirectory $taskOutput $taskRoot
    Assert-EngineBuildDirectory $taskCandidateDirectory $taskRoot
    if($taskOutput -ieq $taskCandidateDirectory -or $taskOutput.StartsWith($taskCandidateDirectory+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'BUILD_CACHE_UNSUPPORTED: evidence directory overlaps candidate source.'}
    $null=New-Item -ItemType Directory -Path $taskOutput -Force;$taskOutputReady=$true
    if([IO.Path]::GetFileName($taskCandidate) -cne [IO.Path]::GetFileName($taskOriginal)){throw 'BUILD_CACHE_UNSUPPORTED: staged project name differs from original.'}
    $taskAssembly=[IO.Path]::GetFileNameWithoutExtension($taskCandidate)
    if($taskAssembly -cnotmatch '^[A-Za-z][A-Za-z0-9.]{0,127}$'){throw 'BUILD_CACHE_UNSUPPORTED: assembly name is outside the product cache profile.'}
    Assert-DevelopmentInheritedControls ([IO.Path]::GetDirectoryName($taskOriginal)) $taskRoot
    Assert-DevelopmentInheritedControls $taskCandidateDirectory $taskRoot
    $null=New-Item -ItemType Directory -Path $taskCacheRoot,$taskOutput -Force
    $taskAdapterWatches.validationMs.Stop()
    $taskLockWatch=[Diagnostics.Stopwatch]::StartNew()
    $taskAdapterWatches.lockWaitMs=$taskLockWatch
    while(-not $taskLock){
        try{$taskLock=[IO.File]::Open((Join-Path $taskCacheRoot 'transaction.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)}
        catch [IO.IOException]{if($taskLockWatch.Elapsed.TotalSeconds -ge 60){throw 'Console build cache is busy.'};Start-Sleep -Milliseconds 100}
    }
    $taskAdapterWatches.lockWaitMs.Stop()
    $taskAdapterWatches.mirrorPrepareMs=[Diagnostics.Stopwatch]::StartNew()
    $taskAdapterWatches.candidateObservationMs=[Diagnostics.Stopwatch]::StartNew()
    $taskCandidatePaths=@(Get-DevelopmentTreePaths $taskCandidateDirectory)
    if($taskCandidatePaths.Count -eq 0 -or $taskCandidatePaths.Count -gt 4096 -or @($taskCandidatePaths | Where-Object {[IO.Path]::GetRelativePath($taskCandidateDirectory,$_) -match '(^|[\\/])(bin|obj)([\\/]|$)' -or [IO.Path]::GetFileName($_) -iin @('DevelopmentCompiledIdentity.g.cs','_DevelopmentEngineBundle.json')}).Count){throw 'BUILD_CACHE_UNSUPPORTED: candidate snapshot contains generated outputs.'}
    $taskCandidateManifest=[Collections.Generic.List[object]]::new()
    foreach($taskPath in $taskCandidatePaths){
        Assert-EngineBuildDirectory $taskPath $taskCandidateDirectory -SkipSubtree
        $taskStream=[IO.File]::Open($taskPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read);$taskStreams.Add($taskPath,$taskStream)
        # The first digest is taken under the same retained handle used to copy.
        # Later source inventories still verify this complete names/bytes proof.
        $taskCandidateManifest.Add([pscustomobject]@{name=[IO.Path]::GetRelativePath($taskCandidateDirectory,$taskPath);bytes=$taskStream.Length;sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskStream))})
    }
    $taskBefore=$taskCandidateManifest.ToArray()
    $taskAdapterWatches.candidateObservationMs.Stop()
    $taskAdapterWatches.transformationMs=[Diagnostics.Stopwatch]::StartNew()
    [xml]$taskXml=Get-Content -LiteralPath $taskCandidate -Raw
    $taskProfile=Get-DevelopmentIdentityProfile $taskXml $taskOriginal
    $taskScope=Get-EngineBuildHash @('console-source-v1',$taskOriginal,$Runtime,$RestoreMode)
    $taskScopeDirectory=$taskScope.Substring(0,32)
    $taskProductCache=Join-Path $taskCacheRoot ('cache/'+$taskScopeDirectory)
    $taskMirror=Join-Path $taskCacheRoot ('sources/'+$taskScopeDirectory+'/project');Assert-EngineBuildDirectory $taskMirror $taskCacheRoot
    Assert-DevelopmentInheritedControls $taskMirror $taskRoot
    Assert-DevelopmentReferences $taskXml $taskRoot $taskCandidateDirectory $taskMirror $taskProfile.Gravity
    Remove-DevelopmentDefaults $taskXml
    $null=New-Item -ItemType Directory -Path $taskMirror -Force
    $taskExpanded=@(Expand-DevelopmentContent $taskXml $taskCandidateDirectory $taskMirror $taskRoot $taskWildcardRoots $taskStreams)
    Convert-DevelopmentExplicitContent $taskXml $taskCandidateDirectory $taskMirror $taskRoot
    $taskSourceHashes=[ordered]@{}
    foreach($taskSource in $taskProfile.Sources){
        $taskEntry=@($taskBefore | Where-Object name -CEQ $taskSource)
        if($taskEntry.Count -ne 1){throw 'BUILD_CACHE_UNSUPPORTED: bound source is missing from candidate snapshot.'}
        $taskSourceHashes[$taskSource]=$taskEntry[0].sha256
    }
    $taskIdentity=if($taskProfile.Gravity){'namespace '+$taskProfile.Namespace+'; public static class DevelopmentCompiledIdentity { public const string GoalSourceSha256 = "'+$taskSourceHashes['GravityGateGoalRule.cs']+'"; public const string ModuleSourceSha256 = "'+$taskSourceHashes['GravityGateModule.cs']+'"; }'}else{'namespace '+$taskProfile.Namespace+'; public static class DevelopmentCompiledIdentity { public const string LogicSha256 = "'+$taskSourceHashes[$taskProfile.Sources[0]]+'"; }'}
    $null=$taskProfile.Target.ParentNode.RemoveChild($taskProfile.Target)
    $taskAdapterWatches.transformationMs.Stop()
    $taskAdapterWatches.mirrorUpdateMs=[Diagnostics.Stopwatch]::StartNew()
    $taskExpectedFiles=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($taskFile in $taskBefore){
        $null=$taskExpectedFiles.Add($taskFile.name)
        if((Join-Path $taskMirror $taskFile.name).Length -gt 260){throw 'BUILD_CACHE_UNSUPPORTED: source mirror path exceeds the bounded Windows build profile.'}
        if($taskFile.name -ceq [IO.Path]::GetFileName($taskCandidate)){continue}
        $taskStream=$taskStreams[(Join-Path $taskCandidateDirectory $taskFile.name)];$taskStream.Position=0
        $taskBytes=[byte[]]::new($taskStream.Length);$taskStream.ReadExactly($taskBytes)
        Write-DevelopmentBytes (Join-Path $taskMirror $taskFile.name) $taskBytes $taskMirror
    }
    $null=$taskExpectedFiles.Add('DevelopmentCompiledIdentity.g.cs')
    foreach($taskOldPath in @(Get-DevelopmentTreePaths $taskMirror)){
        $taskOldName=[IO.Path]::GetRelativePath($taskMirror,$taskOldPath)
        if(-not $taskExpectedFiles.Contains($taskOldName)){Assert-EngineBuildDirectory $taskOldPath $taskMirror;Remove-Item -LiteralPath $taskOldPath -Force}
    }
    Write-DevelopmentBytes (Join-Path $taskMirror 'DevelopmentCompiledIdentity.g.cs') ([Text.Encoding]::UTF8.GetBytes($taskIdentity+"`n")) $taskMirror
    $taskMirrorProject=Join-Path $taskMirror ([IO.Path]::GetFileName($taskCandidate))
    Write-DevelopmentBytes $taskMirrorProject ([Text.Encoding]::UTF8.GetBytes($taskXml.OuterXml)) $taskMirror
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    # Refuse unknown declarations and long compiler paths before preparing any engine product.
    $taskPreflightGraph=Get-EngineCliInputGraph $taskRoot $taskMirrorProject (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $Runtime $true '' $RestoreMode $true
    Assert-EngineBuildCompilerPaths $taskPreflightGraph (Join-Path $taskProductCache 'a') 260
    $taskEngineWatch=[Diagnostics.Stopwatch]::StartNew()
    $taskEngineBundle=Get-DevelopmentEngineBundle -Root $taskRoot -Xml $taskXml -MirrorDirectory $taskMirror -Runtime $Runtime -RestoreMode $RestoreMode -EvidenceDirectory (Join-Path $taskOutput 'engine-build')
    foreach($taskStream in $taskEngineBundle.Streams){$taskEngineStreams.Add($taskStream)}
    foreach($taskFile in $taskEngineBundle.Files){
        $taskEngineStreams.Add([IO.File]::Open((Join-Path $taskEngineBundle.Products $taskFile.name),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
    }
    if(-not(Test-EngineBuildTree $taskEngineBundle.Products $taskEngineBundle.Files)){throw 'Engine bundle changed before game build.'}
    Apply-DevelopmentEngineReferences -Xml $taskXml -Bundle $taskEngineBundle -MirrorDirectory $taskMirror
    Write-DevelopmentBytes $taskMirrorProject ([Text.Encoding]::UTF8.GetBytes($taskXml.OuterXml)) $taskMirror
    $taskEngineStamp=[ordered]@{schema=1;inputKey=$taskEngineBundle.InputKey;engineProjects=$taskEngineBundle.EngineProjects;runtime=$Runtime}
    Write-DevelopmentBytes (Join-Path $taskMirror '_DevelopmentEngineBundle.json') ([Text.Encoding]::UTF8.GetBytes(($taskEngineStamp | ConvertTo-Json -Depth 8 -Compress))) $taskMirror
    $taskReceipt.engineBundle=[ordered]@{schema=1;inputKey=$taskEngineBundle.InputKey;products=$taskEngineBundle.Products;cacheHit=$taskEngineBundle.CacheHit;engineProjects=$taskEngineBundle.EngineProjects;files=$taskEngineBundle.Files;prepareMs=$taskEngineWatch.Elapsed.TotalMilliseconds;compileProfile='CoreCLR development IL';nativeWholeProgram=($Runtime -ceq 'NativeAOT')}
    $taskMirrorBefore=@(Get-EngineBuildTree $taskMirror)
    $taskAdapterWatches.mirrorUpdateMs.Stop()
    $taskReceipt.actualBuildProject=$taskMirrorProject
    $taskReceipt.transformation=[ordered]@{schema=1;scopeKey=$taskScope;compactPaths=$true;originalProject=$taskOriginal;candidateProject=$taskCandidate;namespace=$taskProfile.Namespace;boundSourceSha256=$taskSourceHashes;identitySourceSha256=(Get-EngineBuildHash @($taskIdentity+"`n"));expandedContent=$taskExpanded;wildcardRoots=$taskWildcardRoots.ToArray();candidateBefore=$taskBefore;candidateAfter=$null;mirrorBefore=$taskMirrorBefore;mirrorAfter=$null;sourceStable=$false}
    # The helper rejects unknown declarations and checks compiler path bounds
    # before its first possible MSBuild call. Reuse its actual graph diagnostics
    # instead of hashing the same complete graph a third time in this adapter.
    $taskAdapterWatches.mirrorPrepareMs.Stop()
    $taskAdapterWatches.productMs=[Diagnostics.Stopwatch]::StartNew()
    $taskProduct=Get-EngineCliProduct -Root $taskRoot -Project $taskMirrorProject -Identity 'game' -Assembly $taskAssembly -Runtime $Runtime -GameDevelopment -RestoreMode $RestoreMode -RequireSupported -CompactPaths -CacheNativeEnvironment:($Runtime -ceq 'NativeAOT') -MaximumCompilerPathLength 260 -CacheDirectory $taskProductCache -EvidenceDirectory (Join-Path $taskOutput 'cache-build')
    $taskAdapterWatches.productMs.Stop()
    foreach($taskTimingName in @($taskProductTiming.Keys)){
        $taskTimingProperty=$taskProduct.PSObject.Properties[$taskTimingName]
        if($null -ne $taskTimingProperty){$taskProductTiming[$taskTimingName]=$taskTimingProperty.Value}
    }
    $taskAdapterWatches.postSourceVerificationMs=[Diagnostics.Stopwatch]::StartNew()
    $taskAfter=@(Get-EngineBuildTree $taskCandidateDirectory);$taskMirrorAfter=@(Get-EngineBuildTree $taskMirror)
    Test-DevelopmentEngineBundleCurrent -Root $taskRoot -Bundle $taskEngineBundle
    if(-not(Test-EngineBuildTree $taskEngineBundle.Products $taskEngineBundle.Files)){throw 'Engine bundle changed during game build.'}
    $taskReceipt.transformation.candidateAfter=$taskAfter;$taskReceipt.transformation.mirrorAfter=$taskMirrorAfter
    if(-not(Test-EngineBuildManifest $taskAfter $taskBefore) -or -not(Test-EngineBuildManifest $taskMirrorAfter $taskMirrorBefore)){throw 'Development source changed during cached build; previous products remain available.'}
    foreach($taskWildcardRoot in $taskWildcardRoots){
        $taskWildcardRoot.after=@(Get-EngineBuildTree $taskWildcardRoot.root -TopLevelOnly)
        $taskWildcardRoot.stable=($taskWildcardRoot.before.Count -eq 0 -and $taskWildcardRoot.after.Count -eq 0) -or (Test-EngineBuildManifest $taskWildcardRoot.after $taskWildcardRoot.before)
        if(-not $taskWildcardRoot.stable){throw 'Wildcard content list or bytes changed during cached build; previous products remain available.'}
    }
    if(-not $taskProduct.ReuseSupported){throw 'BUILD_CACHE_UNSUPPORTED: product profile changed after preflight.'}
    $taskAdapterWatches.postSourceVerificationMs.Stop()
    $taskAdapterWatches.receiptPreparationMs=[Diagnostics.Stopwatch]::StartNew()
    $taskReceipt.transformation.sourceStable=$true
    $taskReceipt.status='passed';$taskReceipt.products=$taskProduct.Products;$taskReceipt.cacheHit=$taskProduct.CacheHit;$taskReceipt.inputKey=$taskProduct.InputKey
    $taskReceipt.inputDiagnostics=$taskProduct.InputDiagnostics
    # The generic helper returns the manifest it accepted, never a fresh scan of
    # mutable products. Callers compare their copied bytes to this fixed proof.
    $taskReceipt.files=@($taskProduct.Files | ForEach-Object {[pscustomobject]@{path=$_.name;bytes=$_.bytes;sha256=$_.sha256}})
    $taskReceipt.restoreMs=$taskProduct.RestoreMs;$taskReceipt.buildMs=$taskProduct.BuildMs;$taskReceipt.reuseSupported=$true;$taskExit=0
    $taskAdapterWatches.receiptPreparationMs.Stop()
}catch{
    $taskReceipt.diagnostic=$_.Exception.Message
    if($_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED:')){$taskReceipt.status='unsupported';$taskExit=3}
    [Console]::Error.WriteLine($_.Exception.Message)
}finally{
    # Stop interrupted stages before timing final wildcard evidence and release.
    foreach($taskTimingWatch in $taskAdapterWatches.Values){if($null -ne $taskTimingWatch -and $taskTimingWatch.IsRunning){$taskTimingWatch.Stop()}}
    $taskAdapterWatches.finalizationMs=[Diagnostics.Stopwatch]::StartNew()
    foreach($taskWildcardRoot in $taskWildcardRoots){
        if($null -eq $taskWildcardRoot.after){
            try{
                $taskWildcardRoot.after=@(Get-EngineBuildTree $taskWildcardRoot.root -TopLevelOnly)
                $taskWildcardRoot.stable=($taskWildcardRoot.before.Count -eq 0 -and $taskWildcardRoot.after.Count -eq 0) -or (Test-EngineBuildManifest $taskWildcardRoot.after $taskWildcardRoot.before)
            }catch{$taskWildcardRoot.stable=$false}
        }
    }
    foreach($taskStream in $taskStreams.Values){$taskStream.Dispose()}
    foreach($taskStream in $taskEngineStreams){$taskStream.Dispose()}
    if($taskLock){$taskLock.Dispose()}
    $taskAdapterWatches.finalizationMs.Stop()
    foreach($taskTimingName in $taskAdapterWatches.Keys){
        if($null -ne $taskAdapterWatches[$taskTimingName]){$taskAdapterTiming[$taskTimingName]=$taskAdapterWatches[$taskTimingName].Elapsed.TotalMilliseconds}
    }
    $taskReceipt.totalMs=$taskWatch.Elapsed.TotalMilliseconds
    if($taskOutputReady){Write-EngineBuildReceipt (Join-Path $taskOutput 'build-cache.json') ([pscustomobject]$taskReceipt)}
}
exit $taskExit
