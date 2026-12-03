#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Root=(Split-Path $PSScriptRoot -Parent),
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$Root=[IO.Path]::GetFullPath($Root)
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$Root)
$taskResults=[Collections.Generic.List[object]]::new()
$script:HarnessStageCalls=0
$script:HarnessProductMode='Forbidden'
$script:HarnessMutateEngineLockOnReturn=$false
$taskHelperBefore=@('build-product-cache.ps1','development-build-cache.ps1','development-engine-bundle.ps1') | ForEach-Object {[ordered]@{name=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $Root ('eng/private/'+$_)) -Algorithm SHA256).Hash.ToLowerInvariant()}}

# Import declarations only. The adapter's command body is never executed.
foreach($taskHelper in @('build-product-cache.ps1','development-build-cache.ps1','development-engine-bundle.ps1')){
    $taskTokens=$null;$taskErrors=$null
    $taskAst=[Management.Automation.Language.Parser]::ParseFile((Join-Path $Root ('eng/private/'+$taskHelper)),[ref]$taskTokens,[ref]$taskErrors)
    if($taskErrors.Count){throw ('Helper parse failed: '+$taskHelper)}
    foreach($taskFunction in $taskAst.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)){
        . ([scriptblock]::Create($taskFunction.Extent.Text))
    }
}
Assert-EngineBuildDirectory $OutputDirectory $Root
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh verifier output directory.'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
function Get-EngineCliProduct {
    param([string]$Root,[string]$Project,[string]$Identity,[string]$Assembly,[string]$Runtime,[switch]$GameDevelopment,[string]$RestoreMode,[switch]$RequireSupported,[switch]$CompactPaths,[int]$MaximumCompilerPathLength,[string]$CacheDirectory,[string]$EvidenceDirectory)
    $script:HarnessStageCalls++
    if($script:HarnessProductMode -cne 'AcceptedSyntheticProduct'){throw 'HARNESS_FORBIDS_MSBUILD'}
    $taskGraph=Get-EngineCliInputGraph $Root $Project (Join-Path $Root '.tools/dotnet/dotnet.exe') CoreCLR $true '' PrivateOffline $true
    $taskProducts=Join-Path $Root ('accepted/synthetic-'+[Guid]::NewGuid().ToString('N'))
    $null=New-Item -ItemType Directory -Path $taskProducts -Force
    foreach($taskEngine in $taskGraph.Projects){[IO.File]::WriteAllText((Join-Path $taskProducts ($taskEngine.Name+'.dll')),('Synthetic bytes for cache-boundary verification: '+$taskEngine.Name))}
    if(@($taskGraph.Projects | Where-Object Name -CEQ 'Engine.Reload.CoreClr').Count){
        foreach($taskName in @('Engine.Reload.CoreClr.exe','Engine.Reload.CoreClr.deps.json','Engine.Reload.CoreClr.runtimeconfig.json','Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')){[IO.File]::WriteAllText((Join-Path $taskProducts $taskName),('Synthetic bytes: '+$taskName))}
    }
    if($script:HarnessMutateEngineLockOnReturn){[IO.File]::WriteAllText((Join-Path $Root 'src/Engine.Core/packages.development-coreclr.lock.json'),'{"version":"1","dependencies":{}}')}
    [pscustomobject]@{ReuseSupported=$true;InputKey=$taskGraph.InputKey;InputDiagnostics=[pscustomobject]@{globalKey=$taskGraph.GlobalKey;environmentEntries=$taskGraph.EnvironmentEntries;globalFiles=$taskGraph.GlobalFiles};Projects=$taskGraph.Projects;Products=$taskProducts;Files=@(Get-EngineBuildTree $taskProducts);CacheHit=$false}
}
function New-BundleFixture([string]$Name,[string]$Family='Gravity',[bool]$SkipGameLocks=$false){
    $taskFixture=Join-Path $OutputDirectory $Name
    $null=New-Item -ItemType Directory -Path $taskFixture
    foreach($taskControl in @('Directory.Build.props','global.json')){
        Copy-Item -LiteralPath (Join-Path $Root $taskControl) -Destination (Join-Path $taskFixture $taskControl)
    }
    foreach($taskEngine in @('Engine.Core','Engine.Contracts','Engine.Gameplay','Engine.Gameplay.Windows','Engine.Gameplay.Development','Engine.Rendering','Engine.Rendering.Vulkan','Engine.Physics','Engine.Physics.Session','Engine.Simulation','Engine.Development','Engine.Reload','Engine.Reload.CoreClr')){
        $taskEngineDirectory=Join-Path $taskFixture ('src/'+$taskEngine)
        $null=New-Item -ItemType Directory -Path $taskEngineDirectory -Force
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $Root ('src/'+$taskEngine)) -File | Where-Object {$_.Extension -ceq '.csproj' -or $_.Name -cmatch '^packages.*\.lock\.json$'}){
            Copy-Item -LiteralPath $taskFile.FullName -Destination (Join-Path $taskEngineDirectory $taskFile.Name)
        }
    }
    # The real rendering project fingerprints its embedded resources, including shared shaders.
    $rendering=Join-Path $Root 'src/Engine.Rendering'
    [xml]$renderingProject=Get-Content -LiteralPath (Join-Path $rendering 'Engine.Rendering.csproj') -Raw
    foreach($resource in $renderingProject.SelectNodes('//EmbeddedResource[@Include]')){
        $source=[IO.Path]::GetFullPath((Join-Path $rendering ([string]$resource.Include)))
        $relative=[IO.Path]::GetRelativePath($Root,$source)
        if($relative -match '^\.\.(?:[\\/]|$)' -or [IO.Path]::IsPathRooted($relative)){throw 'Fixture resource escaped the engine root.'}
        $destination=Join-Path $taskFixture $relative
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
        [IO.File]::Copy($source,$destination)
    }
    $taskSample=if($Family -ceq 'Gravity'){'Samples.GravityGate'}else{'Samples.PhysicsWalk'}
    $taskMirror=Join-Path $taskFixture 'game'
    $null=New-Item -ItemType Directory -Path $taskMirror
    [xml]$taskXml=Get-Content -LiteralPath (Join-Path $Root ('src/'+$taskSample+'/'+$taskSample+'.csproj')) -Raw
    foreach($taskReference in $taskXml.SelectNodes('/Project/ItemGroup/ProjectReference')){
        $taskEngine=[IO.Path]::GetFileNameWithoutExtension([string]$taskReference.Include)
        $taskReference.SetAttribute('Include',(Join-Path $taskFixture ('src/'+$taskEngine+'/'+$taskEngine+'.csproj')))
    }
    if(-not $SkipGameLocks){
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $Root ('src/'+$taskSample)) -File -Filter 'packages*.lock.json'){
            Copy-Item -LiteralPath $taskFile.FullName -Destination (Join-Path $taskMirror $taskFile.Name)
        }
    }
    [pscustomobject]@{Root=$taskFixture;Mirror=$taskMirror;Xml=$taskXml;Family=$Family}
}
function Invoke-BundleCase([string]$Name,[scriptblock]$Body){
    $script:HarnessStageCalls=0
    $script:HarnessProductMode='Forbidden'
    $script:HarnessMutateEngineLockOnReturn=$false
    try{& $Body;$taskResults.Add([ordered]@{name=$Name;passed=$true;mockedEngineProductCalls=$script:HarnessStageCalls})}
    catch{$taskResults.Add([ordered]@{name=$Name;passed=$false;mockedEngineProductCalls=$script:HarnessStageCalls;diagnostic=$_.Exception.Message})}
}
function Assert-Bundle([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function Assert-BundleRejection([scriptblock]$Body,[string]$Expected){
    $taskError=$null
    try{& $Body | Out-Null}catch{$taskError=$_.Exception.Message}
    Assert-Bundle ($null -ne $taskError) 'Expected rejection was accepted.'
    Assert-Bundle ($taskError.Contains($Expected)) ('Unexpected rejection: '+$taskError)
    Assert-Bundle ($script:HarnessStageCalls -eq 0) 'MSBuild was reached before rejection.'
}
function Write-BundleXml([string]$Path,[xml]$Xml){[IO.File]::WriteAllText($Path,$Xml.OuterXml,[Text.UTF8Encoding]::new($false))}

foreach($taskFamily in @('Gravity','Physics')){
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskCaseName=$taskFamily+'-'+$taskRuntime+'-closure-and-lock'
        Invoke-BundleCase $taskCaseName {
            $taskFixture=New-BundleFixture $taskCaseName $taskFamily
            $taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror $taskRuntime
            $taskExpectedDlls=if($taskFamily -ceq 'Gravity'){
                @('Engine.Core.dll','Engine.Gameplay.dll','Engine.Gameplay.Windows.dll','Engine.Gameplay.Development.dll','Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Engine.Reload.dll')
            }else{
                @('Engine.Contracts.dll','Engine.Core.dll','Engine.Development.dll','Engine.Gameplay.dll','Engine.Physics.dll','Engine.Physics.Session.dll','Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Engine.Simulation.dll')
            }
            if($taskRuntime -ceq 'CoreCLR'){
                $taskExpectedDlls+=@('Engine.Reload.CoreClr.dll')
                if($taskFamily -ceq 'Physics'){$taskExpectedDlls+=@('Engine.Reload.dll')}
            }
            $taskExpectedDllNames=($taskExpectedDlls | Sort-Object -CaseSensitive) -join '|'
            $taskActualDllNames=(@($taskDefinition.Projects | ForEach-Object {$_.Name+'.dll'}) | Sort-Object -CaseSensitive) -join '|'
            Assert-Bundle ($taskActualDllNames -ceq $taskExpectedDllNames) ('Unexpected engine DLL closure. Expected: '+$taskExpectedDllNames+'; actual: '+$taskActualDllNames)
            Assert-Bundle ((@($taskDefinition.Projects | Where-Object Name -CEQ 'Engine.Reload.CoreClr').Count -eq 1) -eq ($taskRuntime -ceq 'CoreCLR')) 'Reload runtime isolation failed.'
            $taskOriginalLocks=@{}
            foreach($taskFile in Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json'){
                $taskOriginalLocks[$taskFile.FullName]=Get-Content -LiteralPath $taskFile.FullName -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
            }
            $taskReferences=@($taskDefinition.Projects | ForEach-Object {[pscustomobject]@{Name=$_.Name;Path=(Join-Path $taskFixture.Root ('accepted/'+$_.Name+'.dll'))}})
            $taskSidecars=@()
            if($taskRuntime -ceq 'CoreCLR'){$taskSidecars=@(@('Engine.Reload.CoreClr.exe','Engine.Reload.CoreClr.deps.json','Engine.Reload.CoreClr.runtimeconfig.json') | ForEach-Object {[pscustomobject]@{Name=$_;Path=(Join-Path $taskFixture.Root ('accepted/'+$_))}})}
            $taskBundle=[pscustomobject]@{References=$taskReferences;Sidecars=@($taskSidecars);Runtime=$taskRuntime;RestoreMode='Locked';Packages=$taskDefinition.Packages;OriginalDirectNames=$taskDefinition.AllDirect;AllowedLockProjects=$taskDefinition.LockProjects}
            Apply-DevelopmentEngineReferences $taskFixture.Xml $taskBundle $taskFixture.Mirror
            Assert-Bundle ($taskFixture.Xml.SelectNodes('//ProjectReference').Count -eq 0) 'ProjectReference survived the game transform.'
            $taskReferenceDllNames=(@($taskFixture.Xml.SelectNodes('//Reference[starts-with(@Include,"Engine.")]') | ForEach-Object {$_.Include+'.dll'}) | Sort-Object -CaseSensitive) -join '|'
            Assert-Bundle ($taskReferenceDllNames -ceq $taskExpectedDllNames) 'Binary reference closure does not match the exact expected DLL names.'
            Assert-Bundle ($taskFixture.Xml.SelectNodes('//Content[starts-with(Link,"Engine.Reload.CoreClr")]').Count -eq $(if($taskRuntime -ceq 'CoreCLR'){3}else{0})) 'Executable sidecar isolation failed.'
            foreach($taskFile in Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json'){
                $taskBefore=$taskOriginalLocks[$taskFile.FullName]
                $taskAfter=Get-Content -LiteralPath $taskFile.FullName -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
                foreach($taskGroup in $taskBefore.dependencies.GetEnumerator()){
                    foreach($taskEntry in $taskGroup.Value.GetEnumerator()){
                        if($taskEntry.Value.type -ceq 'Project'){Assert-Bundle (-not $taskAfter.dependencies[$taskGroup.Key].Contains($taskEntry.Key)) 'Project lock entry was retained.';continue}
                        $taskExpected=$taskEntry.Value
                        if($taskEntry.Key -ieq 'Silk.NET.Vulkan'){$taskExpected.type='Direct';$taskExpected.requested='[2.23.0,2.23.0]'}
                        Assert-Bundle (($taskExpected | ConvertTo-Json -Depth 40 -Compress) -ceq ($taskAfter.dependencies[$taskGroup.Key][$taskEntry.Key] | ConvertTo-Json -Depth 40 -Compress)) ('Resolved/hash/dependencies changed: '+$taskEntry.Key)
                    }
                }
            }
            Assert-Bundle ($script:HarnessStageCalls -eq 0) 'Positive transformation invoked a build.'
        }
    }
}
Invoke-BundleCase 'source-lock-unknown-runtime-condition-rejected' {
    $taskFixture=New-BundleFixture 'source-lock-unknown-runtime-condition-rejected'
    $taskPath=Join-Path $taskFixture.Root 'src/Engine.Core/Engine.Core.csproj'
    [xml]$taskXml=Get-Content -LiteralPath $taskPath -Raw
    $taskXml.SelectSingleNode('//NuGetLockFilePath').SetAttribute('Condition', "'`$(PublishAot)' == 'true'")
    Write-BundleXml $taskPath $taskXml
    Assert-BundleRejection {Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR} 'engine IL depends on the publication profile'
}
Invoke-BundleCase 'ancestor-native-constants-rejected' {
    $taskFixture=New-BundleFixture 'ancestor-native-constants-rejected'
    [xml]$taskControl=Get-Content -LiteralPath (Join-Path $taskFixture.Root 'Directory.Build.props') -Raw
    $taskGroup=$taskControl.CreateElement('PropertyGroup');$taskGroup.SetAttribute('Condition',"'`$(PublishAot)' == 'true'")
    $taskConstant=$taskControl.CreateElement('DefineConstants');$taskConstant.InnerText='NATIVE_ENGINE_VARIANT';$null=$taskGroup.AppendChild($taskConstant);$null=$taskControl.Project.AppendChild($taskGroup)
    Write-BundleXml (Join-Path $taskFixture.Root 'Directory.Build.props') $taskControl
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime NativeAOT -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'inherited engine compilation constants'
}
Invoke-BundleCase 'ancestor-native-nullable-rejected' {
    $taskFixture=New-BundleFixture 'ancestor-native-nullable-rejected'
    [xml]$taskControl=Get-Content -LiteralPath (Join-Path $taskFixture.Root 'Directory.Build.props') -Raw
    $taskGroup=$taskControl.CreateElement('PropertyGroup');$taskGroup.SetAttribute('Condition',"'`$(PublishAot)' == 'true'")
    $taskNullable=$taskControl.CreateElement('Nullable');$taskNullable.InnerText='disable';$null=$taskGroup.AppendChild($taskNullable);$null=$taskControl.Project.AppendChild($taskGroup)
    Write-BundleXml (Join-Path $taskFixture.Root 'Directory.Build.props') $taskControl
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime NativeAOT -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'inherited engine profile-dependent compilation'
}
Invoke-BundleCase 'package-propagation-metadata-rejected' {
    $taskFixture=New-BundleFixture 'package-propagation-metadata-rejected'
    $taskPath=Join-Path $taskFixture.Root 'src/Engine.Rendering.Vulkan/Engine.Rendering.Vulkan.csproj'
    [xml]$taskEngine=Get-Content -LiteralPath $taskPath -Raw;$taskEngine.SelectSingleNode('//PackageReference').SetAttribute('PrivateAssets','buildtransitive');Write-BundleXml $taskPath $taskEngine
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'propagation metadata'
}
Invoke-BundleCase 'unknown-project-lock-rejected' {
    $taskFixture=New-BundleFixture 'unknown-project-lock-rejected'
    $taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR
    $taskPath=Join-Path $taskFixture.Mirror 'packages.development-coreclr.lock.json'
    $taskLock=Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate;$taskLock.dependencies['net10.0']['unknown.external.project']=@{type='Project'}
    [IO.File]::WriteAllText($taskPath,($taskLock | ConvertTo-Json -Depth 40))
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'outside the fixed engine profile'
}
Invoke-BundleCase 'engine-content-rejected' {
    $taskFixture=New-BundleFixture 'engine-content-rejected'
    $taskPath=Join-Path $taskFixture.Root 'src/Engine.Rendering/Engine.Rendering.csproj'
    [xml]$taskEngine=Get-Content -LiteralPath $taskPath -Raw;$taskGroup=$taskEngine.CreateElement('ItemGroup');$taskContent=$taskEngine.CreateElement('Content');$taskContent.SetAttribute('Include','EngineDefaults.json');$taskCopy=$taskEngine.CreateElement('CopyToOutputDirectory');$taskCopy.InnerText='Always';$null=$taskContent.AppendChild($taskCopy);$null=$taskGroup.AppendChild($taskContent);$null=$taskEngine.Project.AppendChild($taskGroup);Write-BundleXml $taskPath $taskEngine
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'engine distribution assets'
}
Invoke-BundleCase 'inherited-none-rejected' {
    $taskFixture=New-BundleFixture 'inherited-none-rejected';$taskPath=Join-Path $taskFixture.Root 'Directory.Build.props';[xml]$taskControl=Get-Content -LiteralPath $taskPath -Raw
    $taskGroup=$taskControl.CreateElement('ItemGroup');$taskNone=$taskControl.CreateElement('None');$taskNone.SetAttribute('Include','EngineDefaults.json');$null=$taskGroup.AppendChild($taskNone);$null=$taskControl.Project.AppendChild($taskGroup);Write-BundleXml $taskPath $taskControl
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'inherited engine compilation constants or assets'
}
foreach($taskReferenceText in @('$(PublishAot)','$(publishaot)')){
    $taskCaseName=if($taskReferenceText -ceq '$(PublishAot)'){'ancestor-cdata-publish-rejected'}else{'ancestor-cdata-lowercase-publish-rejected'}
    Invoke-BundleCase $taskCaseName {
        $taskFixture=New-BundleFixture $taskCaseName;$taskPath=Join-Path $taskFixture.Root 'Directory.Build.props';[xml]$taskControl=Get-Content -LiteralPath $taskPath -Raw
        $taskProperty=$taskControl.SelectSingleNode('//TreatWarningsAsErrors');$taskProperty.InnerXml='<![CDATA['+$taskReferenceText+']]>';Write-BundleXml $taskPath $taskControl
        Assert-BundleRejection {Assert-DevelopmentBundleEngineControls $taskFixture.Root} 'inherited engine profile-dependent compilation'
    }
}
Invoke-BundleCase 'coreclr-sdk-guard-rejected' {
    $taskFixture=New-BundleFixture 'coreclr-sdk-guard-rejected';$taskSdk=Get-Content -LiteralPath (Join-Path $taskFixture.Root 'global.json') -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate;$taskSdk.sdk.version='10.0.402';[IO.File]::WriteAllText((Join-Path $taskFixture.Root 'global.json'),($taskSdk | ConvertTo-Json -Depth 10))
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'SDK 10.0.403'
}
Invoke-BundleCase 'coreclr-sdk-rollforward-rejected' {
    $taskFixture=New-BundleFixture 'coreclr-sdk-rollforward-rejected';$taskSdk=Get-Content -LiteralPath (Join-Path $taskFixture.Root 'global.json') -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate;$taskSdk.sdk.rollForward='latestFeature';[IO.File]::WriteAllText((Join-Path $taskFixture.Root 'global.json'),($taskSdk | ConvertTo-Json -Depth 10))
    Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'SDK 10.0.403'
}
foreach($taskShape in @('array-envelope','string-version','array-dependencies')){
    Invoke-BundleCase ('game-lock-'+$taskShape+'-rejected') {
        $taskFixture=New-BundleFixture ('game-lock-'+$taskShape+'-rejected')
        $taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR
        $taskPath=Join-Path $taskFixture.Mirror 'packages.development-coreclr.lock.json'
        $taskText=Get-Content -LiteralPath $taskPath -Raw
        if($taskShape -ceq 'array-envelope'){$taskText='['+$taskText+']'}else{$taskLock=$taskText | ConvertFrom-Json -AsHashtable -NoEnumerate;if($taskShape -ceq 'string-version'){$taskLock.version='1'}else{$taskLock.dependencies=@($taskLock.dependencies)};$taskText=ConvertTo-Json -InputObject $taskLock -Depth 40}
        [IO.File]::WriteAllText($taskPath,$taskText)
        Assert-BundleRejection {Get-DevelopmentBundleLockPlans $taskFixture.Mirror $taskDefinition.Packages $taskDefinition.LockProjects} 'malformed copied game lock'
    }
}
Invoke-BundleCase 'engine-lock-array-envelope-rejected' {
    $taskFixture=New-BundleFixture 'engine-lock-array-envelope-rejected';$taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR
    $taskPath=$taskDefinition.Projects[0].Lock;$taskText=Get-Content -LiteralPath $taskPath -Raw;[IO.File]::WriteAllText($taskPath,('['+$taskText+']'))
    Assert-BundleRejection {Get-DevelopmentBundleLockedPackages $taskDefinition.Projects} 'malformed engine package lock'
}
function Initialize-BundleProofFixture($Fixture){
    $taskDefinition=Get-DevelopmentBundleDefinition $Fixture.Root $Fixture.Xml $Fixture.Mirror CoreCLR
    foreach($taskPackage in Get-DevelopmentBundleLockedPackages $taskDefinition.Projects){
        $taskDirectory=Join-Path $Fixture.Root ('.cache/nuget/packages/'+$taskPackage.Identity)
        $null=New-Item -ItemType Directory -Path (Join-Path $taskDirectory 'lib/net10.0') -Force
        [IO.File]::WriteAllText((Join-Path $taskDirectory '.nupkg.metadata'),'Synthetic package metadata for file-content proof only.')
        [IO.File]::WriteAllText((Join-Path $taskDirectory 'lib/net10.0/probe.dll'),('Synthetic package asset '+$taskPackage.Identity))
    }
    $taskTools=Join-Path $Fixture.Root '.tools/dotnet/sdk/10.0.403';$null=New-Item -ItemType Directory -Path $taskTools -Force
    [IO.File]::WriteAllText((Join-Path $Fixture.Root '.tools/dotnet/dotnet.exe'),'Synthetic tool bytes; never executed.')
    [IO.File]::WriteAllText((Join-Path $taskTools 'synthetic.props'),'<Project />')
    foreach($taskEngine in $taskDefinition.Projects){[IO.File]::WriteAllText((Join-Path ([IO.Path]::GetDirectoryName($taskEngine.Path)) 'Probe.cs'),'internal static class Probe { const int Value = 1; }')}
    return $taskDefinition
}
function Invoke-WithBundlePackageRoot($Fixture,[scriptblock]$Body){
    $taskPrevious=[Environment]::GetEnvironmentVariable('NUGET_PACKAGES')
    try{$env:NUGET_PACKAGES=Join-Path $Fixture.Root '.cache/nuget/packages';& $Body}
    finally{if($null -eq $taskPrevious){Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue}else{$env:NUGET_PACKAGES=$taskPrevious}}
}
Invoke-BundleCase 'package-payload-missing-preflight-rejected' {
    $taskFixture=New-BundleFixture 'package-payload-missing-preflight-rejected';$taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR
    $null=New-Item -ItemType Directory -Path (Join-Path $taskFixture.Root '.cache/nuget/packages') -Force
    Invoke-WithBundlePackageRoot $taskFixture {Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'locked engine package payload is absent'}
}
Invoke-BundleCase 'package-content-and-hidden-addition-invalidate-proof' {
    $taskFixture=New-BundleFixture 'package-content-and-hidden-addition-invalidate-proof';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $taskBefore=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects
        $taskDirectory=$taskBefore.Directories[0];$taskPath=Join-Path $taskDirectory 'lib/net10.0/probe.dll';$taskTime=[IO.File]::GetLastWriteTimeUtc($taskPath);$taskOriginal=[IO.File]::ReadAllText($taskPath)
        [IO.File]::WriteAllText($taskPath,($taskOriginal.Substring(0,$taskOriginal.Length-1)+'X'));[IO.File]::SetLastWriteTimeUtc($taskPath,$taskTime)
        $taskChanged=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects
        Assert-Bundle ($taskChanged.Key -cne $taskBefore.Key) 'Same-mtime package corruption retained its proof.'
        $taskHidden=Join-Path $taskDirectory 'hidden-extra.bin';[IO.File]::WriteAllText($taskHidden,'hidden fixture asset');[IO.File]::SetAttributes($taskHidden,[IO.FileAttributes]::Hidden)
        $taskAdded=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects
        Assert-Bundle ($taskAdded.Key -cne $taskChanged.Key) 'Hidden package addition was ignored.'
    }
}
Invoke-BundleCase 'package-retained-handles-and-failure-release' {
    $taskFixture=New-BundleFixture 'package-retained-handles-and-failure-release';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $taskHeld=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
        $taskProbe=$null
        try{
            $taskProof=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects $taskHeld;$taskProbe=@($taskHeld.Keys)[0]
            $taskWriteRejected=$false;try{$taskWriter=[IO.File]::Open($taskProbe,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite);$taskWriter.Dispose()}catch [IO.IOException]{$taskWriteRejected=$true}
            Assert-Bundle $taskWriteRejected 'Package writes were not blocked while proof handles were retained.'
        }finally{foreach($taskStream in $taskHeld.Values){$taskStream.Dispose()}}
        $taskWriter=[IO.File]::Open($taskProbe,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite);$taskWriter.Dispose()
        # Mock product failure follows successful full-package observation. The
        # helper must release every handle in its failed transaction.
        $taskError=$null;try{Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence') | Out-Null}catch{$taskError=$_.Exception.Message}
        Assert-Bundle ($taskError -ceq 'HARNESS_FORBIDS_MSBUILD') ('Failure did not reach the mocked product boundary: '+$taskError)
        $taskWriter=[IO.File]::Open($taskProbe,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite);$taskWriter.Dispose()
    }
}
Invoke-BundleCase 'engine-source-same-mtime-invalidates-accepted-proof' {
    $taskFixture=New-BundleFixture 'engine-source-same-mtime-invalidates-accepted-proof';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $script:HarnessProductMode='AcceptedSyntheticProduct';$taskBundle=$null
        try{
            $taskBundle=Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')
            Test-DevelopmentEngineBundleCurrent $taskFixture.Root $taskBundle
            $taskPath=Join-Path $taskFixture.Root 'src/Engine.Core/Probe.cs';$taskTime=[IO.File]::GetLastWriteTimeUtc($taskPath);$taskText=[IO.File]::ReadAllText($taskPath);[IO.File]::WriteAllText($taskPath,$taskText.Replace('Value = 1','Value = 2'));[IO.File]::SetLastWriteTimeUtc($taskPath,$taskTime)
            $taskError=$null;try{Test-DevelopmentEngineBundleCurrent $taskFixture.Root $taskBundle}catch{$taskError=$_.Exception.Message}
            Assert-Bundle ($null -ne $taskError -and $taskError.Contains('Engine source/tool/package inputs changed')) 'Same-mtime engine source update retained its accepted proof.'
        }finally{if($null -ne $taskBundle){foreach($taskStream in $taskBundle.Streams){$taskStream.Dispose()}}}
    }
}
Invoke-BundleCase 'changed-references-do-not-partially-transform-or-write-locks' {
    $taskFixture=New-BundleFixture 'changed-references-do-not-partially-transform-or-write-locks';$taskDefinition=Get-DevelopmentBundleDefinition $taskFixture.Root $taskFixture.Xml $taskFixture.Mirror CoreCLR
    $taskBeforeLocks=@(Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json' | ForEach-Object {$_.Name+':'+(Get-FileHash -LiteralPath $_.FullName).Hash})
    $taskBundle=[pscustomobject]@{References=@();Sidecars=@();Runtime='CoreCLR';RestoreMode='Locked';Packages=$taskDefinition.Packages;OriginalDirectNames=$taskDefinition.AllDirect;AllowedLockProjects=$taskDefinition.LockProjects}
    $taskReference=$taskFixture.Xml.SelectSingleNode('//ProjectReference');$taskReference.SetAttribute('Include',(Join-Path $taskFixture.Root 'src/Unknown/Unknown.csproj'));$taskBeforeXml=$taskFixture.Xml.OuterXml
    Assert-BundleRejection {Apply-DevelopmentEngineReferences $taskFixture.Xml $taskBundle $taskFixture.Mirror} 'references changed before transformation'
    Assert-Bundle ($taskFixture.Xml.OuterXml -ceq $taskBeforeXml) 'Rejected transform modified project XML.'
    $taskAfterLocks=@(Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json' | ForEach-Object {$_.Name+':'+(Get-FileHash -LiteralPath $_.FullName).Hash})
    Assert-Bundle (($taskBeforeLocks -join ';') -ceq ($taskAfterLocks -join ';')) 'Rejected transform modified locks.'
}
Invoke-BundleCase 'absolute-game-hints-hash-dll-bytes-without-project-prefix' {
    $taskFixture=New-BundleFixture 'absolute-game-hints-hash-dll-bytes-without-project-prefix';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $script:HarnessProductMode='AcceptedSyntheticProduct';$taskBundle=$null
        try{
            $taskBundle=Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')
            # Keep actual direct-reference groups/conditions, while omitting the
            # Sample content/identity normalization tested by the real adapter.
            [xml]$taskGame='<Project Sdk="Microsoft.NET.Sdk" />'
            foreach($taskOriginalGroup in $taskFixture.Xml.SelectNodes('/Project/ItemGroup[ProjectReference]')){
                $taskGroup=$taskGame.CreateElement('ItemGroup')
                if($taskOriginalGroup.HasAttribute('Condition')){$taskGroup.SetAttribute('Condition',[string]$taskOriginalGroup.Condition)}
                foreach($taskReference in $taskOriginalGroup.SelectNodes('ProjectReference')){$null=$taskGroup.AppendChild($taskGame.ImportNode($taskReference,$true))}
                $null=$taskGame.Project.AppendChild($taskGroup)
            }
            Apply-DevelopmentEngineReferences $taskGame $taskBundle $taskFixture.Mirror
            $taskProject=Join-Path $taskFixture.Mirror 'SyntheticGame.csproj';Write-BundleXml $taskProject $taskGame
            $taskBefore=Get-EngineCliInputGraph $taskFixture.Root $taskProject (Join-Path $taskFixture.Root '.tools/dotnet/dotnet.exe') CoreCLR $true '' PrivateOffline $true
            Assert-Bundle ($taskBefore.Projects.Count -eq 1) 'Binary-only game graph still contains engine projects.'
            foreach($taskReference in $taskBundle.References){
                $taskHint=$taskGame.SelectSingleNode(('//Reference[@Include="'+$taskReference.Name+'"]/HintPath')).InnerText
                Assert-Bundle ([IO.Path]::IsPathRooted($taskHint)) 'Engine HintPath is not absolute.'
                Assert-Bundle ($taskBefore.Projects[0].Files -icontains [IO.Path]::GetFullPath($taskReference.Path)) 'Absolute engine path was omitted or prefixed by the project directory.'
            }
            $taskPath=@($taskBundle.References | Where-Object Name -CEQ 'Engine.Core')[0].Path;$taskTime=[IO.File]::GetLastWriteTimeUtc($taskPath);$taskBytes=[IO.File]::ReadAllBytes($taskPath);$taskBytes[0]=$taskBytes[0] -bxor 1;[IO.File]::WriteAllBytes($taskPath,$taskBytes);[IO.File]::SetLastWriteTimeUtc($taskPath,$taskTime)
            $taskAfter=Get-EngineCliInputGraph $taskFixture.Root $taskProject (Join-Path $taskFixture.Root '.tools/dotnet/dotnet.exe') CoreCLR $true '' PrivateOffline $true
            Assert-Bundle ($taskBefore.InputKey -cne $taskAfter.InputKey) 'Same-mtime engine DLL change did not invalidate game InputKey.'
        }finally{if($null -ne $taskBundle){foreach($taskStream in $taskBundle.Streams){$taskStream.Dispose()}}}
    }
}
Invoke-BundleCase 'post-build-engine-graph-change-is-failure-not-fallback' {
    $taskFixture=New-BundleFixture 'post-build-engine-graph-change-is-failure-not-fallback';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $script:HarnessProductMode='AcceptedSyntheticProduct';$taskBundle=$null
        try{
            $taskBundle=Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')
            $taskPath=Join-Path $taskFixture.Root 'src/Engine.Core/Engine.Core.csproj';[xml]$taskEngine=Get-Content -LiteralPath $taskPath -Raw;$taskGroup=$taskEngine.CreateElement('ItemGroup');$taskReference=$taskEngine.CreateElement('ProjectReference');$taskReference.SetAttribute('Include','../Engine.Contracts/Engine.Contracts.csproj');$null=$taskGroup.AppendChild($taskReference);$null=$taskEngine.Project.AppendChild($taskGroup);Write-BundleXml $taskPath $taskEngine
            $taskError=$null;try{Test-DevelopmentEngineBundleCurrent $taskFixture.Root $taskBundle}catch{$taskError=$_.Exception.Message}
            Assert-Bundle ($null -ne $taskError) 'Changed engine closure retained the accepted proof.'
            Assert-Bundle (-not $taskError.StartsWith('BUILD_CACHE_UNSUPPORTED:')) ('Post-build instability would select direct-build fallback: '+$taskError)
        }finally{if($null -ne $taskBundle){foreach($taskStream in $taskBundle.Streams){$taskStream.Dispose()}}}
    }
}
Invoke-BundleCase 'post-product-malformed-engine-lock-is-failure-not-fallback' {
    $taskFixture=New-BundleFixture 'post-product-malformed-engine-lock-is-failure-not-fallback';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $script:HarnessProductMode='AcceptedSyntheticProduct';$script:HarnessMutateEngineLockOnReturn=$true;$taskBundle=$null
        try{
            $taskError=$null;try{$taskBundle=Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')}catch{$taskError=$_.Exception.Message}
            Assert-Bundle ($null -ne $taskError) 'Changed lock after accepted product was ignored.'
            Assert-Bundle (-not $taskError.StartsWith('BUILD_CACHE_UNSUPPORTED:')) ('Post-product lock instability would select direct-build fallback: '+$taskError)
        }finally{if($null -ne $taskBundle){foreach($taskStream in $taskBundle.Streams){$taskStream.Dispose()}}}
        # The failure path owns all proof handles and must have released them.
        $taskProbe=Join-Path $taskFixture.Root '.cache/nuget/packages/silk.net.vulkan/2.23.0/lib/net10.0/probe.dll'
        $taskWriter=[IO.File]::Open($taskProbe,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite);$taskWriter.Dispose()
    }
}
Invoke-BundleCase 'inventory-hidden-package-addition-rejected' {
    $taskFixture=New-BundleFixture 'inventory-hidden-package-addition-rejected';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $taskHeld=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
        try{
            $taskProof=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects $taskHeld
            Assert-DevelopmentBundlePackageInventory -Root $taskFixture.Root -EngineProjects $taskDefinition.Projects -PackageProof $taskProof
            $taskPath=Join-Path $taskProof.Directories[0] 'new-hidden.bin';[IO.File]::WriteAllText($taskPath,'new hidden asset');[IO.File]::SetAttributes($taskPath,[IO.FileAttributes]::Hidden)
            Assert-BundleRejection {Assert-DevelopmentBundlePackageInventory -Root $taskFixture.Root -EngineProjects $taskDefinition.Projects -PackageProof $taskProof} 'Engine package file set changed'
        }finally{foreach($taskStream in $taskHeld.Values){$taskStream.Dispose()}}
    }
}
Invoke-BundleCase 'inventory-locked-package-version-change-rejected' {
    $taskFixture=New-BundleFixture 'inventory-locked-package-version-change-rejected';$taskDefinition=Initialize-BundleProofFixture $taskFixture
    Invoke-WithBundlePackageRoot $taskFixture {
        $taskHeld=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
        try{
            $taskProof=Get-DevelopmentBundlePackageProof $taskFixture.Root $taskDefinition.Projects $taskHeld
            $taskPath=Join-Path $taskFixture.Root 'src/Engine.Rendering.Vulkan/packages.development-coreclr.lock.json';$taskLock=Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
            $taskLock.dependencies['net10.0']['Silk.NET.Vulkan'].resolved='2.24.0';[IO.File]::WriteAllText($taskPath,($taskLock | ConvertTo-Json -Depth 40))
            Assert-BundleRejection {Assert-DevelopmentBundlePackageInventory -Root $taskFixture.Root -EngineProjects $taskDefinition.Projects -PackageProof $taskProof} 'locked package identity changed'
        }finally{foreach($taskStream in $taskHeld.Values){$taskStream.Dispose()}}
    }
}
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskCaseName='Physics-'+$taskRuntime+'-no-locks-private-offline-transform'
    Invoke-BundleCase $taskCaseName {
        $taskFixture=New-BundleFixture $taskCaseName Physics $true;$taskDefinition=Initialize-BundleProofFixture $taskFixture
        Invoke-WithBundlePackageRoot $taskFixture {
            $script:HarnessProductMode='AcceptedSyntheticProduct';$taskBundle=$null
            try{
                $taskBundle=Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime $taskRuntime -RestoreMode PrivateOffline -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')
                Assert-Bundle ($taskBundle.RestoreMode -ceq 'PrivateOffline') 'Bundle forgot the game Restore mode.'
                Assert-Bundle ($script:HarnessStageCalls -eq 1) 'PrivateOffline no-lock game did not pass the mocked product boundary.'
                Apply-DevelopmentEngineReferences $taskFixture.Xml $taskBundle $taskFixture.Mirror
                Assert-Bundle ($taskFixture.Xml.SelectNodes('//ProjectReference').Count -eq 0) 'No-lock transform retained engine projects.'
                Assert-Bundle ($taskFixture.Xml.SelectNodes('//PackageReference[@Include="Silk.NET.Vulkan"]').Count -eq 1) 'No-lock transform lost inherited pinned package assets.'
                Assert-Bundle (@(Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json').Count -eq 0) 'PrivateOffline no-lock transform wrote a game lock.'
                Assert-Bundle ((@($taskBundle.References | Where-Object Name -CEQ 'Engine.Reload.CoreClr').Count -eq 1) -eq ($taskRuntime -ceq 'CoreCLR')) 'No-lock runtime isolation failed.'
                Test-DevelopmentEngineBundleCurrent $taskFixture.Root $taskBundle
            }finally{if($null -ne $taskBundle){foreach($taskStream in $taskBundle.Streams){$taskStream.Dispose()}}}
        }
    }
    $taskCaseName='Physics-'+$taskRuntime+'-no-locks-locked-preflight-rejected'
    Invoke-BundleCase $taskCaseName {
        $taskFixture=New-BundleFixture $taskCaseName Physics $true;$taskDefinition=Initialize-BundleProofFixture $taskFixture
        Invoke-WithBundlePackageRoot $taskFixture {
            Assert-BundleRejection {Get-DevelopmentEngineBundle -Root $taskFixture.Root -Xml $taskFixture.Xml -MirrorDirectory $taskFixture.Mirror -Runtime $taskRuntime -RestoreMode Locked -EvidenceDirectory (Join-Path $taskFixture.Root 'evidence')} 'copied game package locks are absent'
            Assert-Bundle (@(Get-ChildItem -LiteralPath $taskFixture.Mirror -File -Filter 'packages*.lock.json').Count -eq 0) 'Rejected Locked game wrote a lock.'
        }
    }
}
$taskHelperAfter=@('build-product-cache.ps1','development-build-cache.ps1','development-engine-bundle.ps1') | ForEach-Object {[ordered]@{name=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $Root ('eng/private/'+$_)) -Algorithm SHA256).Hash.ToLowerInvariant()}}
$taskReport=[ordered]@{schema=1;noBuild=$true;actualBuildCalls=0;root=$Root;output=$OutputDirectory;checks=$taskResults.Count;passed=@($taskResults | Where-Object passed).Count;failed=@($taskResults | Where-Object {-not $_.passed}).Count;mockedEngineProductCalls=($taskResults.mockedEngineProductCalls | Measure-Object -Sum).Sum;helpersStable=(($taskHelperBefore | ConvertTo-Json -Compress) -ceq ($taskHelperAfter | ConvertTo-Json -Compress));sourceHelpers=$taskHelperBefore;sourceHelpersAfter=$taskHelperAfter;results=$taskResults.ToArray()}
$taskReport['status']=if($taskReport.failed -or -not $taskReport.helpersStable){'failed'}else{'passed'}
$taskReport | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8NoBOM
$taskReport | ConvertTo-Json -Depth 10 -Compress
if($taskReport.failed -or -not $taskReport.helpersStable){exit 1}
