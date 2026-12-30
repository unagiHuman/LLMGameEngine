#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory,[switch]$Browser)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$moduleCheck=Join-Path $PSScriptRoot 'modules/check.cjs'
if (-not (Get-Command node -CommandType Application -ErrorAction SilentlyContinue)) { throw 'SDK_MODULE_CHECK: install Node.js 22+ on the SDK build machine.' }
& node $moduleCheck
if ($LASTEXITCODE) { throw 'SDK_MODULE_CHECK: fix the source inventory or dependency above before building.' }
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
. (Join-Path $PSScriptRoot 'private/development-engine-bundle.ps1')
. (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
. (Join-Path $PSScriptRoot 'private/export-development-readytorun.ps1')
. (Join-Path $PSScriptRoot 'private/sdk-build.ps1')
. (Join-Path $PSScriptRoot 'private/sdk-generation.ps1')
if(!('SdkGeneration' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'private/SdkGeneration.cs')}
. (Join-Path $PSScriptRoot 'private/sdk-products.ps1')
$taskAdapterTokens=$null;$taskAdapterErrors=$null
$taskAdapterAst=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'private/development-build-cache.ps1'),[ref]$taskAdapterTokens,[ref]$taskAdapterErrors)
if($taskAdapterErrors.Count){throw 'Console adapter helper cannot be parsed.'}
foreach($name in @('Write-DevelopmentBytes','Assert-DevelopmentInheritedControls','Get-DevelopmentTreePaths')){
    $definition=$taskAdapterAst.FindAll({param($node)$node -is [Management.Automation.Language.FunctionDefinitionAst]},$false) | Where-Object Name -CEQ $name
    if(@($definition).Count -ne 1){throw 'SDK export helper is missing.'}
    . ([ScriptBlock]::Create($definition.Extent.Text))
}

function Get-SdkReferencePaths([string]$Root){
    $bases=@('src','spec','plans')
    $skillBase='.agents/skills/llmgameengine-build'
    if([IO.Directory]::Exists((Join-Path $Root $skillBase))){$bases+=$skillBase}
    foreach($base in $bases){
        $basePath=Join-Path $Root $base
        Assert-EngineBuildDirectory $basePath $basePath -SkipSubtree
        $queue=[Collections.Generic.Queue[string]]::new();$queue.Enqueue($basePath)
        while($queue.Count){
            $dir=$queue.Dequeue()
            foreach($item in Get-ChildItem -LiteralPath $dir -Force){
                if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'AI source snapshot rejects redirected source.'}
                if($item.PSIsContainer){
                    if($item.Name -in @('bin','obj','.cache','.git')){continue}
                    if($dir -ieq (Join-Path $Root 'src') -and -not $item.Name.StartsWith('Engine.',[StringComparison]::Ordinal)){continue}
                    $queue.Enqueue($item.FullName)
                }else{$item.FullName}
            }
        }
    }
    foreach($name in @('AGENTS.md','global.json','Directory.Build.props','NuGet.Config')){Join-Path $Root $name}
}
function Write-SdkText([string]$Relative,[string]$Text){
    $path=Join-Path $script:SdkOutput $Relative
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    # Never truncate a file which may already have other names.
    $temporary=$path+'.'+[Guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($temporary,$Text,[Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temporary,$path,$true)
}
function Copy-SdkFile([string]$Source,[string]$Relative,[long]$ExpectedBytes=-1,[string]$ExpectedSha256='',[string]$ExpectedContentHash=''){
    if((Get-Item -LiteralPath $Source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK export rejects redirected files.'}
    if ($Relative -match '\.pdb$') { return }
    $path=Join-Path $script:SdkOutput $Relative
    $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    $inputStream=[IO.File]::Open($Source,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $before=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)).ToLowerInvariant()
        if(($ExpectedBytes -ge 0 -and $inputStream.Length -ne $ExpectedBytes) -or ($ExpectedSha256 -and $before -cne $ExpectedSha256)){throw 'SDK product differs from its accepted manifest.'}
        if($ExpectedContentHash){
            $inputStream.Position=0
            $reader=[NuGet.Packaging.PackageArchiveReader]::new($inputStream,$true)
            try{if($reader.GetContentHash([Threading.CancellationToken]::None,$null) -cne $ExpectedContentHash){throw 'SDK package content differs from its lock contentHash.'}}
            finally{$reader.Dispose()}
        }
        $inputStream.Position=0
        # Components move to a separate store. Never use them as link donors.
        $share=$Relative -notmatch '^(web|packages)[\\/]'
        if($share -and $script:SdkCopies.ContainsKey($before)){
            [SdkGeneration]::Link($path,$script:SdkCopies[$before])
            $script:SdkLinked[$path]=$before
            return
        }
        $outputStream=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$inputStream.CopyTo($outputStream);$outputStream.Flush($true)}finally{$outputStream.Dispose()}
        if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $before){throw 'SDK copy bytes changed.'}
        if($share){$script:SdkCopies[$before]=$path;$script:SdkLinked[$path]=$before}
    }finally{$inputStream.Dispose()}
}
function Get-SdkFiles([string]$Directory){
    foreach($item in Get-EngineBuildTree $Directory -Parallel | Sort-Object name -CaseSensitive){
        [pscustomobject]@{path=$item.name.Replace('\','/');sha256=$item.sha256;bytes=$item.bytes}
    }
}
function Add-SdkPackagesFromLock([string]$Path){
    $lock=Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
    foreach($target in $lock.dependencies.Values){
        foreach($entry in $target.GetEnumerator()){
            if($entry.Value.type -ceq 'Project'){continue}
            $version=[string]$entry.Value.resolved
            if(-not $version -or $version -notmatch '^[A-Za-z0-9.+-]+$'){throw 'SDK package lock version is invalid.'}
            $name=([string]$entry.Key).ToLowerInvariant()
            if($name -notmatch '^[a-z0-9_.-]{1,100}$'){throw 'SDK package ID is invalid.'}
            $contentHash=[string]$entry.Value.contentHash
            if(-not $contentHash -or [Convert]::FromBase64String($contentHash).Length -ne 64){throw 'SDK package lock contentHash is invalid.'}
            $key=$name+'/'+$version.ToLowerInvariant()
            if($script:SdkPackages.ContainsKey($key) -and $script:SdkPackages[$key].contentHash -cne $contentHash){throw 'SDK package lock contentHash conflicts.'}
            $script:SdkPackages[$key]=[pscustomobject]@{name=$name;version=$version.ToLowerInvariant();contentHash=$contentHash}
        }
    }
}
function Write-SdkFamilyProps([string]$Family,$Core,$Native){
    $builder=[Text.StringBuilder]::new()
    $null=$builder.AppendLine('<Project>')
    $null=$builder.AppendLine('  <Import Project="$(MSBuildThisFileDirectory)Engine.BinarySdk.props" />')
    foreach($profile in @(@{Name='coreclr';Bundle=$Core;Condition="'`$(PublishAot)' != 'true'"},@{Name='nativeaot';Bundle=$Native;Condition="'`$(PublishAot)' == 'true'"})){
        $condition=[Security.SecurityElement]::Escape($profile.Condition)
        $null=$builder.AppendLine('  <ItemGroup Condition="'+$condition+'">')
        foreach($reference in $profile.Bundle.References){
            $name=[Security.SecurityElement]::Escape($reference.Name)
            $hint='$(EngineBinarySdkRoot)lib/'+$Family+'/'+$profile.Name+'/'+$name+'.dll'
            $null=$builder.AppendLine('    <Reference Include="'+$name+'"><HintPath>'+ $hint+'</HintPath><Private>true</Private></Reference>')
        }
        if($profile.Name -ceq 'coreclr'){
            foreach($name in @('Microsoft.CodeAnalysis','Microsoft.CodeAnalysis.CSharp') | Where-Object {$Family -cnotin @('scene','scene-window') -or (Test-Path -LiteralPath (Join-Path $profile.Bundle.Products ($_+'.dll')))}){
                $null=$builder.AppendLine('    <Reference Include="'+$name+'"><HintPath>$(EngineBinarySdkRoot)lib/'+$Family+'/coreclr/'+$name+'.dll</HintPath><Private>true</Private></Reference>')
            }
            foreach($file in $profile.Bundle.Files){
                $relativeName=$file.name.Replace('\','/')
                if($relativeName -match '^Engine\.Reload\.CoreClr\.(exe|deps\.json|runtimeconfig\.json)$' -or $relativeName -match '^[a-zA-Z-]+/Microsoft\.CodeAnalysis(\.CSharp)?\.resources\.dll$'){
                    $path=[Security.SecurityElement]::Escape($relativeName)
                    $null=$builder.AppendLine('    <Content Include="$(EngineBinarySdkRoot)lib/'+$Family+'/coreclr/'+$path+'"><Link>'+ $path+'</Link><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory><CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory></Content>')
                }
            }
        }
        $null=$builder.AppendLine('  </ItemGroup>')
    }
    $null=$builder.AppendLine('  <ItemGroup><PackageReference Include="Silk.NET.Vulkan" Version="[2.23.0,2.23.0]" /></ItemGroup>')
    $null=$builder.AppendLine('  <PropertyGroup Condition="''$(PublishAot)'' == ''true''"><AssetTargetFallback>$(AssetTargetFallback);native</AssetTargetFallback><NoWarn>$(NoWarn);NU1701</NoWarn><_BinaryWindowsSdkRoot>$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/10.0.26100.9169/c</_BinaryWindowsSdkRoot></PropertyGroup>')
    $null=$builder.AppendLine('  <ItemGroup Condition="''$(PublishAot)'' == ''true''"><PackageReference Include="Microsoft.Windows.SDK.CPP.x64" Version="[10.0.26100.9169]" IncludeAssets="none" PrivateAssets="all" /><AdditionalNativeLibraryDirectories Include="$(_BinaryWindowsSdkRoot)/um/x64" /><AdditionalNativeLibraryDirectories Include="$(_BinaryWindowsSdkRoot)/ucrt/x64" /></ItemGroup>')
    $null=$builder.AppendLine('  <Target Name="CheckBinarySdkWindowsLibraries" BeforeTargets="LinkNative" Condition="''$(PublishAot)'' == ''true''"><Error Condition="!Exists(''$(_BinaryWindowsSdkRoot)/um/x64/AdvAPI32.Lib'') or !Exists(''$(_BinaryWindowsSdkRoot)/ucrt/x64/ucrt.lib'')" Text="Restore the binary SDK game native dependencies before publishing." /></Target>')
    $null=$builder.AppendLine('</Project>')
    Write-SdkText ('build/'+$Family+'.props') $builder.ToString()
}

$automatic=!$OutputDirectory
if($automatic){$OutputDirectory=Join-Path $taskRoot ('artifacts/binary-sdk/EngineSdk-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6))}
$script:SdkOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(-not $script:SdkOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SDK output must stay in this workspace.'}
$taskOutputFirst=[IO.Path]::GetRelativePath($taskRoot,$script:SdkOutput).Split([IO.Path]::DirectorySeparatorChar)[0]
if($taskOutputFirst -in @('src','spec','plans','assets','eng','tests','third_party','.cache','.tools','.git')){throw 'SDK output cannot overlap engine inputs or compiler caches.'}
Assert-EngineBuildDirectory ([IO.Path]::GetDirectoryName($script:SdkOutput)) $taskRoot -SkipSubtree
if(Test-Path -LiteralPath $script:SdkOutput){throw 'SDK output must be a new directory.'}
$generationCache=Join-Path $taskRoot '.cache/binary-sdk-build'
Assert-EngineBuildDirectory $generationCache $taskRoot -SkipSubtree
$null=[IO.Directory]::CreateDirectory($generationCache)
$generationReceipt=Join-Path $generationCache 'generation.json'
try{$generationLock=[IO.File]::Open((Join-Path $generationCache 'export.lock'),'OpenOrCreate','ReadWrite','None')}
catch [IO.IOException]{throw 'SDK_EXPORT_BUSY: another SDK build owns this checkout.'}
try{
$script:SdkCopies=@{}
$script:SdkLinked=@{}
$taskEvidence=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+[Guid]::NewGuid().ToString('N'))
$exportStarted=$false
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not [IO.File]::Exists($taskDotnet)){throw 'Run pwsh -File eng/engine.ps1 sdk setup once before building the SDK.'}
$taskNugetTools=@()
foreach($name in @('NuGet.Common','NuGet.Versioning','NuGet.Frameworks','NuGet.Packaging')){
    $path=Join-Path $taskRoot ('.tools/dotnet/sdk/10.0.403/'+$name+'.dll')
    $null=[Reflection.Assembly]::LoadFrom($path)
    $taskNugetTools+=@([pscustomobject]@{path=$path;sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()})
}
$taskEnvironment=@{};foreach($name in @('DOTNET_CLI_HOME','NUGET_PACKAGES','NUGET_HTTP_CACHE_PATH','NUGET_SCRATCH','NUGET_PLUGINS_CACHE_PATH','ENGINE_SDK_BUILD_INPUT','PathMap')){$taskEnvironment[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
$taskReport=[ordered]@{schemaVersion=1;status='failed';output=$script:SdkOutput;nugetContentHashTools=$taskNugetTools;bundles=@();packages=@();sourceFiles=0;diagnostic=$null}
$script:SdkPackages=@{}
try{
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    # J26: every compilation of the export maps this checkout to /_/ (MSBuild reads PathMap from the environment), so the
    # SDK's DLLs (their PDB path) and CallerFilePath strings do not carry the builder's folders.
    $env:PathMap=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($taskRoot))+[IO.Path]::DirectorySeparatorChar+'=/_/'
    $env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
    # InformationalVersion and SourceLink both consume HEAD. Include it and
    # the SDK-specific build policy in the existing environment fingerprint.
    $revision=(& git -c 'safe.directory=*' -C $taskRoot rev-parse HEAD).Trim()
    if($LASTEXITCODE -ne 0){throw 'Source revision cannot be read.'}
    $generationInput=Get-SdkGenerationInput
    if($automatic){
        $prior=Find-SdkGeneration $generationReceipt $generationInput.Key
        if($prior){Write-Output ('SDK reused: '+$prior);return}
        # Invalidate before any build side effects. Only a verified export commits.
        [IO.File]::Delete($generationReceipt)
    }
    $null=[IO.Directory]::CreateDirectory($script:SdkOutput)
    $null=[IO.Directory]::CreateDirectory($taskEvidence)
    $exportStarted=$true
    $env:ENGINE_SDK_BUILD_INPUT=Get-EngineBuildFileKey @(
        (Join-Path $PSScriptRoot 'private/sdk-compile.targets'),
        (Join-Path $PSScriptRoot 'private/sdk-build.ps1')
    ) ($revision+'|'+$generationInput.Tools)
    $workers=Get-SdkBuildWorkers
    Write-Output "Preparing shared engine DLLs ($workers workers)"
    Export-SdkEngineLibraries $workers
    $sharedIL=Join-Path $taskEvidence 'shared'
    Copy-SdkSharedIL $script:SdkEngineBundle $sharedIL
    Write-Output 'Preparing JS backend (js family: WebGL2, Engine.Js, three.js r174)'
    . (Join-Path $PSScriptRoot 'private/sdk-js.ps1')
    Export-SdkJsPayload $taskDotnet
    Write-Output 'Preparing ECS fast path and SoftStep (js-ecs-fast: Engine.Simulation.Fast, Engine.Physics.SoftStep, Engine.Physics.SoftStep.Session, Engine.Physics.SoftStep.Fast)'
    . (Join-Path $PSScriptRoot 'private/sdk-fast-soft.ps1')
    Export-SdkFastSoftPayload $taskDotnet
    if($Browser){
        Write-Output 'Preparing browser host'
        . (Join-Path $PSScriptRoot 'private/export-browser-host-sdk.ps1')
        Export-BrowserHostSdkPayload
        . (Join-Path $PSScriptRoot 'private/export-browser-scene-sdk.ps1')
        Export-BrowserSceneSdkPayload
    }
    Write-Output 'Preparing independent game generator'
    $generator=Get-EngineCliProduct -Root $taskRoot -Project 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj' -Identity 'binary-sdk-generator' -Assembly 'Engine.Gameplay.SdkGenerator' -Runtime CoreCLR -SdkWorkers $workers -SdkSharedIL $sharedIL -EvidenceDirectory (Join-Path $taskEvidence 'generator')
    if(-not(Test-EngineBuildTree $generator.Products $generator.Files)){throw 'Generator product manifest changed.'}
    foreach($file in $generator.Files){Copy-SdkFile (Join-Path $generator.Products $file.name) ('tools/generator/'+$file.name) $file.bytes $file.sha256}
    if(-not(Test-EngineBuildTree $generator.Products $generator.Files)){throw 'Generator products changed during SDK copy.'}
    Write-Output 'Preparing CoreCLR-only skeleton development compiler'
    $skeletonCache=Join-Path $taskRoot '.cache/sdk/sdc/current'
    $skeletonCompiler=Get-EngineCliProduct -Root $taskRoot -Project 'src/Engine.SkeletonDevelopment/Engine.SkeletonDevelopment.csproj' -Identity 'skeleton-development' -Assembly 'Engine.SkeletonDevelopment' -Runtime CoreCLR -GameDevelopment -RequireSupported -CompactPaths -MaximumCompilerPathLength 260 -SdkWorkers 1 -CacheDirectory $skeletonCache -EvidenceDirectory (Join-Path $taskEvidence 'skeleton-development')
    if(-not(Test-EngineBuildTree $skeletonCompiler.Products $skeletonCompiler.Files)){throw 'Skeleton compiler product manifest changed.'}
    foreach($file in $skeletonCompiler.Files){Copy-SdkFile (Join-Path $skeletonCompiler.Products $file.name) ('tools/skeleton-development/'+$file.name) $file.bytes $file.sha256}
    if(-not(Test-EngineBuildTree $skeletonCompiler.Products $skeletonCompiler.Files)){throw 'Skeleton compiler products changed during SDK copy.'}
    Write-Output 'Preparing CoreCLR-only skeleton build server'
    $skeletonBuildCache=Join-Path $taskRoot '.cache/sdk/sbs/current'
    $skeletonBuild=Get-EngineCliProduct -Root $taskRoot -Project 'src/Engine.SkeletonBuildServer/Engine.SkeletonBuildServer.csproj' -Identity 'skeleton-build-server' -Assembly 'Engine.SkeletonBuildServer' -Runtime CoreCLR -GameDevelopment -RequireSupported -CompactPaths -MaximumCompilerPathLength 260 -SdkWorkers 1 -CacheDirectory $skeletonBuildCache -EvidenceDirectory (Join-Path $taskEvidence 'skeleton-build-server')
    if(-not(Test-EngineBuildTree $skeletonBuild.Products $skeletonBuild.Files)){throw 'Skeleton build server product manifest changed.'}
    foreach($file in $skeletonBuild.Files){Copy-SdkFile (Join-Path $skeletonBuild.Products $file.name) ('tools/skeleton-build-server/'+$file.name) $file.bytes $file.sha256}
    if(-not(Test-EngineBuildTree $skeletonBuild.Products $skeletonBuild.Files)){throw 'Skeleton build server products changed during SDK copy.'}
    Write-Output 'Preparing fixed template shaders'
    $shaders=Get-EngineP6ShaderProduct -Root $taskRoot
    foreach($file in Get-SdkFiles $shaders.Products){if($file.path.StartsWith('a/',[StringComparison]::Ordinal)){Copy-SdkFile (Join-Path $shaders.Products $file.path) ('shaders/'+$file.path.Substring(2))}}
    Write-Output 'Preparing versioned default Scene Material'
    $sceneMaterial=Join-Path $taskEvidence 'scene-material'
    & $taskDotnet (Join-Path $script:SdkOutput 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --prepare-scene-material $taskRoot --output $sceneMaterial
    if($LASTEXITCODE -ne 0){throw 'Default Scene Material cook failed.'}
    foreach($file in Get-SdkFiles $sceneMaterial){Copy-SdkFile (Join-Path $sceneMaterial $file.path) ('shaders/material-default/'+$file.path)}
    Write-Output 'Preparing independent shader tools'
    Build-SdkCookTools $workers -Browser:$Browser
    . (Join-Path $PSScriptRoot 'private/export-browser-surface-sdk.ps1')
    Export-SdkPipelinePayload (Join-Path $taskEvidence 'pipeline')
    if($Browser){
        Write-Output 'Preparing browser surface'
        Export-BrowserSurfaceSdkPayload
    }else{
        $alpha=Join-Path $taskEvidence 'material-alpha'
        & $taskDotnet (Join-Path $script:SdkOutput 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --prepare-alpha-material $taskRoot --output $alpha
        if($LASTEXITCODE -ne 0){throw 'Scene alpha shader cook failed'}
        foreach($file in Get-SdkFiles $alpha){Copy-SdkFile (Join-Path $alpha $file.path) ('shaders/material-alpha/'+$file.path)}
    }
    # The development host and native worker live only under tools; no game profile
    # references them. Keep the compiler provenance inputs used by the existing verifier.
    Write-Output 'Preparing isolated CoreCLR shader development tools'
    $shaderDev=Join-Path $taskEvidence 'shader-dev'
    foreach($file in Get-SdkFiles $shaderDev){Copy-SdkFile (Join-Path $shaderDev $file.path) ('tools/shader-dev/'+$file.path)}
    $authorCook=Join-Path $taskEvidence 'author-shader-cook'
    foreach($file in Get-SdkFiles $authorCook){Copy-SdkFile (Join-Path $authorCook $file.path) ('tools/author-shader-cook/'+$file.path)}
    $shaderWorker=Join-Path $taskEvidence 'shader-dev-worker'
    foreach($file in Get-SdkFiles $shaderWorker){Copy-SdkFile (Join-Path $shaderWorker $file.path) ('tools/shader-dev-worker/'+$file.path)}
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Rendering.Live.Native/slang-worker.cpp') 'tools/surface-cook/root/src/Engine.Rendering.Live.Native/slang-worker.cpp'
    foreach($name in @('PostModule.cs.txt','MaterialModule.cs.txt')){
        Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/shader-development/'+$name)) ('tools/surface-cook/root/assets/showcase/shader-development/'+$name)
    }
    foreach($lock in @('src/Engine.Gameplay.SdkGenerator/packages.lock.json','eng/WindowsSdk/packages.lock.json')){Add-SdkPackagesFromLock (Join-Path $taskRoot $lock)}
    # SDK PackageDownload entries are deliberately absent from packages.lock.json.
    # Pin their content separately so an empty consumer cache works offline too.
    $downloads=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/framework-downloads.json') -Raw | ConvertFrom-Json
    [xml]$bundled=Get-Content -LiteralPath (Join-Path $taskRoot '.tools/dotnet/sdk/10.0.403/Microsoft.NETCoreSdk.BundledVersions.props') -Raw
    $runtimeVersion=[string]$bundled.Project.PropertyGroup.BundledNETCoreAppPackageVersion
    if($downloads.schemaVersion -ne 1 -or $downloads.sdkVersion -cne '10.0.403' -or $downloads.runtimeIdentifier -cne 'win-x64' -or @($downloads.packages).Count -ne 4){throw 'Fixed framework download manifest is invalid.'}
    foreach($package in $downloads.packages){
        if ($package.name -match '^microsoft\.(aspnetcore|windowsdesktop)\.') { continue }
        if($package.version -cne $runtimeVersion -or $package.name -cnotmatch '^microsoft\.(netcore|windowsdesktop|aspnetcore)\.app\.runtime(\.nativeaot)?\.win-x64$' -or [Convert]::FromBase64String($package.contentHash).Length -ne 64){throw 'Framework download differs from the fixed SDK.'}
        $key=$package.name+'/'+$package.version
        if($script:SdkPackages.ContainsKey($key)){throw 'Duplicate framework download package.'}
        $script:SdkPackages[$key]=$package
    }
    foreach($package in $script:SdkPackages.Values | Sort-Object name,version){
        $path=Join-Path $env:NUGET_PACKAGES ($package.name+'/'+$package.version+'/'+$package.name+'.'+$package.version+'.nupkg')
        Copy-SdkFile $path ('packages/'+$package.name+'.'+$package.version+'.nupkg') -ExpectedContentHash $package.contentHash
        $taskReport.packages+=@($package)
        $packageRoot=Join-Path $env:NUGET_PACKAGES ($package.name+'/'+$package.version)
        foreach($notice in Get-ChildItem -LiteralPath $packageRoot -File -Force | Where-Object Name -Match '^(LICENSE|THIRD.?PARTY.?NOTICES)(\.|$)'){
            Copy-SdkFile $notice.FullName ('notices/'+$package.name+'-'+$package.version+'/'+$notice.Name)
        }
        $nuspec=Join-Path $packageRoot ($package.name+'.nuspec')
        Copy-SdkFile $nuspec ('notices/'+$package.name+'-'+$package.version+'/'+$package.name+'.nuspec')
    }
    Export-DevelopmentReadyToRun $taskDotnet $taskEvidence $bundled
    $taskProfiles=@()
    foreach($directory in @('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development','scene-game','scene-window','scene-ui','scene-audio','scene-events','scene-kit','scene-flow','scene-camera','scene-tween','scene-sprite','scene-flipbook','scene-physics2d','scene-tilemap','scene-skeletal','scene-animation-mixer','scene-animation-state','scene-navigation-npc','scene-combat','scene-spawn-wave','scene-inventory','scene-dialogue','scene-host','game-skeleton','browser-host','browser-scene','browser-surface','js-three','js-three-parts','js-ecs','js-ecs-fast')){
        if(!$Browser -and $directory -like 'browser-*'){continue}
        $template=Join-Path $taskRoot ('assets/templates/'+$directory)
        $descriptor=Get-Content -LiteralPath (Join-Path $template 'sdk-template.json') -Raw | ConvertFrom-Json
        foreach($file in Get-SdkFiles $template){Copy-SdkFile (Join-Path $template $file.path) ('templates/'+$directory+'/'+$file.path)}
        $family=if($directory -ceq 'js-ecs-fast'){'ecs-fast'}elseif($directory -like 'js-*'){'js'}elseif($directory -ceq 'browser-surface'){'browser-surface'}elseif($directory -ceq 'browser-scene'){'browser-scene'}elseif($directory -ceq 'browser-host'){'browser-host'}elseif($directory.StartsWith('gravity-')){'gravity'}elseif($directory -ceq 'scene-game'){'scene'}elseif($directory -cin @('scene-window','scene-ui','scene-audio','scene-events','scene-kit','scene-flow','scene-camera','scene-tween','scene-sprite','scene-flipbook','scene-physics2d','scene-tilemap','scene-skeletal','scene-animation-mixer','scene-animation-state','scene-navigation-npc','scene-combat','scene-spawn-wave','scene-inventory','scene-dialogue','scene-host','game-skeleton','browser-host','browser-scene','browser-surface')){'scene-window'}else{'physics'}
        # ecs-fast: its own props (build/ecs-fast.props imports js.props); its DLLs sit in lib/js beside the JS family's.
        $lib=if($family -ceq 'ecs-fast'){'js'}else{$family}
        $props='build/profiles/'+$descriptor.id+'.props'
        Write-SdkText $props ('<Project><Import Project="$(MSBuildThisFileDirectory)../'+$family+'.props" /></Project>')
        $taskProfile=[ordered]@{templateId=$descriptor.id;propsPath=$props;publicAssemblies=@($descriptor.publicProjects);binariesPathCoreClr=('lib/'+$lib+'/coreclr');binariesPathNativeAot=('lib/'+$lib+'/nativeaot')}
        if($family -cin @('browser-host','browser-scene','browser-surface')){$taskProfile.binariesPathWasm=('lib/'+$family+'/wasm')}
        $taskProfiles+=@($taskProfile)
    }
    # game-three shares the skeleton profile and its fixed host files.
    $threeTemplate=Join-Path $taskRoot 'assets/templates/game-three'
    foreach($file in Get-SdkFiles $threeTemplate){Copy-SdkFile (Join-Path $threeTemplate $file.path) ('templates/game-three/'+$file.path)}
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/examples/three-host/ThreeSceneRules.cs') 'templates/game-three/ThreeSceneRules.cs'
    foreach($profile in $taskProfiles){
        foreach($runtimePath in @($profile.binariesPathCoreClr,$profile.binariesPathNativeAot,$profile.binariesPathWasm) | Where-Object {$_}){
            foreach($assembly in $profile.publicAssemblies){
                $relative=$runtimePath+'/'+$assembly+'.xml'
                if(Test-Path -LiteralPath (Join-Path $script:SdkOutput $relative)){continue}
                $doc=Get-ChildItem -LiteralPath (Join-Path $script:SdkOutput 'lib') -Filter ($assembly+'.xml') -File -Recurse | Select-Object -First 1
                $source=if($doc){$doc.FullName}else{throw ('SDK_XML_MISSING: '+$assembly)}
                if(-not(Test-Path -LiteralPath $source)){throw ('SDK_XML_MISSING: '+$assembly)}
                Copy-SdkFile $source $relative
            }
        }
    }
    $common=@'
<Project>
  <PropertyGroup>
    <!-- Content contains the native Reload apphost. Resolve the pinned DLL HintPath
         before treating same-named Content executables as managed candidates. -->
    <AssemblySearchPaths>{HintPathFromItem};{TargetFrameworkDirectory};{RawFileName}</AssemblySearchPaths>
    <_BinaryDotnet Condition="'$(DotNetHostPath)' != ''">$(DotNetHostPath)</_BinaryDotnet>
    <_BinaryDotnet Condition="'$(_BinaryDotnet)' == ''">$(MSBuildToolsPath)/../../dotnet.exe</_BinaryDotnet>
  </PropertyGroup>
  <Import Project="$(MSBuildThisFileDirectory)components.props" />
  <!-- J26: THIRD-PARTY-NOTICES.txt beside the product (the parts it contains: notices/product/<set>.txt). js.props selects
       js; <EngineProductNotices>none</EngineProductNotices> in the game project leaves it out. -->
  <PropertyGroup>
    <EngineProductNotices Condition="'$(EngineProductNotices)' == ''">engine</EngineProductNotices>
  </PropertyGroup>
  <ItemGroup Condition="'$(EngineProductNotices)' != 'none'">
    <Content Include="$(EngineBinarySdkRoot)notices/product/$(EngineProductNotices).txt" Link="THIRD-PARTY-NOTICES.txt" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  </ItemGroup>
  <Target Name="VerifyEngineBinarySdk" BeforeTargets="PrepareForBuild">
    <Error Condition="'$(NETCoreSdkVersion)' != '10.0.403' or '$(TargetFramework)' != 'net10.0'" Text="Binary SDK requires .NET SDK 10.0.403 and net10.0. Use SDK run-game.ps1 or build-game.ps1 to resolve the fixed dotnet host; PATH dotnet may be incompatible." />
    <Error Condition="'$(RuntimeIdentifier)' != '' and '$(RuntimeIdentifier)' != 'win-x64' and !('$(RuntimeIdentifier)' == 'browser-wasm' and '$(EngineBinarySdkAllowWasm)' == 'true' and ('$(EngineBinarySdkProfile)' == 'browser-host-v1' or '$(EngineBinarySdkProfile)' == 'browser-scene-v1' or '$(EngineBinarySdkProfile)' == 'browser-surface-v1'))" Text="This binary SDK profile does not support the selected runtime." />
    <Error Condition="'$(EngineBinarySdkRoot)' == '' or '$(EngineBinarySdkManifestSha256)' == '' or '$(EngineBinarySdkProfile)' == ''" Text="Missing generated binary SDK binding." />
    <Exec Command="&quot;$(_BinaryDotnet)&quot; &quot;$(EngineBinarySdkRoot)tools/generator/Engine.Gameplay.SdkGenerator.dll&quot; --verify-binary-sdk &quot;$(EngineBinarySdkRoot)&quot; --profile &quot;$(EngineBinarySdkProfile)&quot; --manifest-sha256 &quot;$(EngineBinarySdkManifestSha256)&quot; --use-receipt 1" />
  </Target>
  <Target Name="VerifyReleasableShaders" AfterTargets="Build;Publish" Condition="'$(Configuration)' == 'Release' or '$(PublishAot)' == 'true'">
    <Exec Command="&quot;$(_BinaryDotnet)&quot; &quot;$(EngineBinarySdkRoot)tools/generator/Engine.Gameplay.SdkGenerator.dll&quot; --verify-release-shaders &quot;$(TargetDir).&quot;" />
    <Exec Condition="'$(PublishDir)' != '' and Exists('$(PublishDir)')" Command="&quot;$(_BinaryDotnet)&quot; &quot;$(EngineBinarySdkRoot)tools/generator/Engine.Gameplay.SdkGenerator.dll&quot; --verify-release-shaders &quot;$(PublishDir).&quot;" />
  </Target>
</Project>
'@
    Write-SdkText 'build/Engine.BinarySdk.props' $common
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-game.ps1') 'new-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/build-failure-hints.ps1') 'build-failure-hints.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/verify-game.ps1') 'verify-game.ps1'
    if($Browser){
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-game.ps1') 'new-ssgi-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-temporal-game.ps1') 'new-ssgi-temporal-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-motion-game.ps1') 'new-ssgi-motion-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-hiz-game.ps1') 'new-ssgi-hiz-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-traversal-game.ps1') 'new-ssgi-traversal-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-interval-game.ps1') 'new-ssgi-interval-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-interval-web-game.ps1') 'new-ssgi-interval-web-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-mesh-probe-game.ps1') 'new-ssgi-mesh-probe-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-mesh-importance-game.ps1') 'new-ssgi-mesh-importance-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-surface-filter-game.ps1') 'new-ssgi-surface-filter-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-vegetation-game.ps1') 'new-nature-vegetation-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-gpu-grass-game.ps1') 'new-nature-gpu-grass-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-gpu-grass-indirect-game.ps1') 'new-nature-gpu-grass-indirect-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-grass-quality-game.ps1') 'new-nature-grass-quality-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-grass-quality-v2-game.ps1') 'new-nature-grass-quality-v2-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-grass-quality-v3-game.ps1') 'new-nature-grass-quality-v3-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-grass-quality-v4-game.ps1') 'new-nature-grass-quality-v4-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-grass-performance-game.ps1') 'new-nature-grass-performance-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-tree-quality-v2-game.ps1') 'new-nature-tree-quality-v2-game.ps1'
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-tree-quality-game.ps1') 'new-nature-tree-quality-game.ps1'
        foreach($taskGpuGrassFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs','verify-game.cjs','scene-profile.json','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-gpu-grass/'+$taskGpuGrassFile)) ('tools/nature-gpu-grass/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-gpu-grass-indirect/'+$taskGpuGrassFile)) ('tools/nature-gpu-grass-indirect/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-grass-quality/'+$taskGpuGrassFile)) ('tools/nature-grass-quality/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-grass-quality-v2/'+$taskGpuGrassFile)) ('tools/nature-grass-quality-v2/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-grass-quality-v3/'+$taskGpuGrassFile)) ('tools/nature-grass-quality-v3/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-grass-quality-v4/'+$taskGpuGrassFile)) ('tools/nature-grass-quality-v4/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-grass-performance/'+$taskGpuGrassFile)) ('tools/nature-grass-performance/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-tree-quality-v2/'+$taskGpuGrassFile)) ('tools/nature-tree-quality-v2/'+$taskGpuGrassFile)
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-tree-quality/'+$taskGpuGrassFile)) ('tools/nature-tree-quality/'+$taskGpuGrassFile)
        }
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-vegetation-transition-game.ps1') 'new-nature-vegetation-transition-game.ps1'
        foreach($taskVegetationTransitionFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs','verify-game.cjs','scene-profile.json','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-vegetation-transition/'+$taskVegetationTransitionFile)) ('tools/nature-vegetation-transition/'+$taskVegetationTransitionFile)
        }
        foreach($taskVegetationFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs','verify-game.cjs','scene-profile.json','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-vegetation/'+$taskVegetationFile)) ('tools/nature-vegetation/'+$taskVegetationFile)
        }
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-nature-terrain-game.ps1') 'new-nature-terrain-game.ps1'
        foreach($taskNatureFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs','verify-game.cjs','scene-profile.json','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/nature-terrain/'+$taskNatureFile)) ('tools/nature-terrain/'+$taskNatureFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','SceneDemo.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-surface-filter/'+$ssgiFile)) ('tools/ssgi-surface-filter/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','SceneDemo.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-mesh-importance/'+$ssgiFile)) ('tools/ssgi-mesh-importance/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','SceneDemo.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-mesh-probe/'+$ssgiFile)) ('tools/ssgi-mesh-probe/'+$ssgiFile)
        }
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-importance-game.ps1') 'new-ssgi-importance-game.ps1'
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','SceneDemo.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-importance/'+$ssgiFile)) ('tools/ssgi-importance/'+$ssgiFile)
        }
        Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-ssgi-offscreen-game.ps1') 'new-ssgi-offscreen-game.ps1'
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','SceneDemo.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-offscreen/'+$ssgiFile)) ('tools/ssgi-offscreen/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SceneDemo.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-interval-web/'+$ssgiFile)) ('tools/ssgi-interval-web/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SceneDemo.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-interval/'+$ssgiFile)) ('tools/ssgi-interval/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneDemo.cs','SceneVerification.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-traversal/'+$ssgiFile)) ('tools/ssgi-traversal/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneDemo.cs','SceneVerification.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-hiz/'+$ssgiFile)) ('tools/ssgi-hiz/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneDemo.cs','SceneVerification.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-motion/'+$ssgiFile)) ('tools/ssgi-motion/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi-temporal/'+$ssgiFile)) ('tools/ssgi-temporal/'+$ssgiFile)
        }
        foreach($ssgiFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SsgiVerification.cs','verify-game.cjs','web/main.mjs','web/gpu-scene.mjs','web/index.html')){
            Copy-SdkFile (Join-Path $taskRoot ('assets/showcase/ssgi/'+$ssgiFile)) ('tools/ssgi/'+$ssgiFile)
        }
    }else{
        # Keep command names available even without their presets or mandatory parameters.
        $unavailable="throw 'SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。'"
        foreach($entry in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk') -File -Filter 'new-*-game.ps1'){
            if($entry.Name -match '^new-(ssgi|nature)-'){Write-SdkText $entry.Name $unavailable}
        }
        foreach($entry in 'cook-game.ps1','publish-browser-game.ps1'){Write-SdkText $entry $unavailable}
    }
    foreach($example in Get-SdkFiles (Join-Path $PSScriptRoot 'binary-sdk/examples')){
        Copy-SdkFile (Join-Path $PSScriptRoot ('binary-sdk/examples/'+$example.path)) ('examples/'+$example.path)
    }
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/run-game.ps1') 'run-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/check-game.ps1') 'check-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/check.ps1') 'check.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/window-script.ps1') 'window-script.ps1'
    foreach ($name in 'read-api-index.ps1','sdk-components.ps1') { Copy-SdkFile (Join-Path $PSScriptRoot "binary-sdk/$name") $name }
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/find-api.ps1') 'find-api.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/find-api-query.ps1') 'find-api-query.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/capture-image.ps1') 'capture-image.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/capture-image.cs') 'capture-image.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/capture-review.cs') 'capture-review.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/capture-review.ps1') 'capture-review.ps1'
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Gameplay.Scene/CaptureReview.cs') 'capture-review-core.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/verify-api-search.ps1') 'verify-api-search.ps1'
    $quick=Join-Path $PSScriptRoot 'binary-sdk/QUICKSTART.md'
    if($Browser){Copy-SdkFile $quick 'QUICKSTART.md'}else{
        $browserNote='JS games can use `engine web` with this SDK. For C# browser templates, Wasm, Surface Cook and the SSGI and nature presets, choose a release with both csharp and csharp-web, or build the SDK from source with `pwsh -File eng/engine.ps1 sdk build --browser`.'
        $guide=[IO.File]::ReadAllText($quick) -replace ' `browser-surface` supports [^\r\n]+',''
        # J26: the note goes below the title, which the guide opens with.
        $guideLines=$guide -split '\r?\n',2
        Write-SdkText 'QUICKSTART.md' ($guideLines[0]+"`n`n"+$browserNote+"`n`n"+$guideLines[1].TrimStart("`r","`n"))
    }
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/game-product.ps1') 'game-product.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/build-game.ps1') 'build-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/command-output.ps1') 'command-output.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/invoke-verified-sdk.ps1') 'invoke-verified-sdk.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-game.ps1') 'dev-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-js.ps1') 'dev-js.ps1'
    # J18: dev-game offload (TypeScript methods converted once into C#) and its converter (Node + the game's TypeScript).
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-offload.ps1') 'dev-offload.ps1'
    foreach($f in 'offload.mjs','convert.mjs','README.md'){Copy-SdkFile (Join-Path $taskRoot "tools/offload/$f") "tools/offload/$f"}
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-session.ps1') 'dev-session.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-session-notice.ps1') 'dev-session-notice.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-skeleton.ps1') 'dev-skeleton.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-restore-proof.ps1') 'dev-restore-proof.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-host-cache.ps1') 'dev-host-cache.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-prepared-host.ps1') 'dev-prepared-host.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-managed-packages.ps1') 'dev-managed-packages.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-skeleton-host.cs') 'tools/skeleton-development/dev-skeleton-host.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-skeleton-shaders.cs') 'tools/skeleton-development/dev-skeleton-shaders.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dev-skeleton-rules.cs') 'tools/skeleton-development/dev-skeleton-rules.cs'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/package-game.ps1') 'package-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/distribution-product.ps1') 'distribution-product.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/nativeaot-repro.targets') 'nativeaot-repro.targets'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/nativeaot-toolchain.ps1') 'nativeaot-toolchain.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/standard-release-common.ps1') 'standard-release-common.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/standard-release-full.ps1') 'standard-release-full.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/standard-release-package.ps1') 'standard-release-package.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/release-game.ps1') 'release-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/standard-delivery.ps1') 'standard-delivery.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/sdk-path.ps1') 'sdk-path.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dotnet-host.ps1') 'dotnet-host.ps1'
    $downloads.packages=@($downloads.packages | Where-Object name -Match '^microsoft\.netcore\.')
    Write-SdkText 'build/framework-downloads.json' ($downloads | ConvertTo-Json -Depth 5)
    Copy-SdkFile (Join-Path $taskRoot 'global.json') 'global.json'
    foreach($name in @('LICENSE.txt','ThirdPartyNotices.txt')){Copy-SdkFile (Join-Path ([IO.Path]::GetDirectoryName($taskDotnet)) $name) ('notices/dotnet/'+$name)}
    Copy-SdkFile (Join-Path $taskRoot 'LICENSE') 'LICENSE'
    Copy-SdkFile (Join-Path $taskRoot 'third_party/silk.net-2.23.0/LICENSE.md') 'notices/silk.net-2.23.0/LICENSE.md'
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Rendering/Ltc/THREE-LICENSE.txt') 'notices/three-r187/LICENSE.txt'
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Rendering/Fonts/OFL.txt') 'notices/lato/OFL.txt'
    # J26: libnode / shaderc notices, the products' THIRD-PARTY-NOTICES.txt sets and the THIRD-PARTY-NOTICES.md list.
    . (Join-Path $PSScriptRoot 'private/sdk-notices.ps1')
    Export-SdkNotices $runtimeVersion
    Write-SdkText 'NuGet.Config' '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear /><add key="sdk" value="packages" /></packageSources></configuration>'
    $readme=@'
# Engine SDK (Windows x64)

Start with [QUICKSTART](QUICKSTART.md). The main entry is `js-three`: an HTML page and three.js r174 JavaScript, drawn on Vulkan with hot reload ([JS backend](docs/js-backend.md)). After installation run these commands in a new terminal.

~~~powershell
engine new js-three MyGame C:\games\MyGame
cd C:\games\MyGame
engine build
engine dev
~~~

The modular download starts with core. Check `engine modules list` before following the examples below.
[Choose packs](docs/distribution.md#choose-packs) from the same release. Use addons for JS helpers and extra JS templates,
csharp for C# templates, examples and detailed reference links below, and csharp-web (when offered) for C# browser games.
For `engine release`, add windows-native and install Visual Studio C++ tools. JS Web export works with core.

For C#: `game-three` takes Three.js code in C# ([Three.js differences](docs/threejs-differences.md)); `game-skeleton` and the scene templates use the engine API directly ([getting started](docs/getting-started.md)). Also: [install and uninstall](docs/distribution.md), [examples by purpose](docs/examples-by-purpose.md), [render performance](docs/render-performance.md), [local iteration](docs/fast-edit-and-delivery.md), the [distribution checklist](docs/distribution-checklist.md) and the [third-party notices](THIRD-PARTY-NOTICES.md).

Set `$sdk` to the absolute path of this extracted SDK directory. Search: `& "$sdk/find-api.ps1" -Type RenderPipelineSettings`, `-Category Input`, or `-Code SHAPE_DIMENSIONS`. See the [distributed template paths](docs/template-paths.md).

The scripts use .NET SDK 10.0.403 and PowerShell 7.5 or later. The SDK contains engine IL DLLs, fixed dependency packages, templates and the game generator. NativeAOT still converts and links engine and game together.

Create: `& "$sdk/new-game.ps1" -Name MyGame`.
Build: `& "$sdk/build-game.ps1" -Project ./MyGame`.
The default template is game-skeleton; select another with `-Template`.
From inside MyGame, `-Project` can be omitted. Products go to a new sibling `.build/MyGame/CoreCLR-*` directory; the final line prints its absolute path. Repeating the same build command preserves old products.
Use `-Runtime NativeAOT` to publish the native game. The wrappers find an existing .NET SDK 10.0.403 host in ancestor `.tools/dotnet/`, `DOTNET_ROOT`, or PATH; they do not install it. `-Dotnet <dotnet.exe>` selects a host explicitly. Direct `dotnet build` / `dotnet publish` also work with the generated project when using the fixed SDK host.
The fixed template shader files are in `shaders/`; pass this path to the standalone game's shader option for graphical execution. CPU checks do not require GPU or shader compilation.

## Template and feature notes

G7 SSGI preset: `new-ssgi-game.ps1 -Name MyGi -OutputDirectory MyGi` creates an opaque single-bounce GI game using the same browser-surface DLL profile. Build with `build-game.ps1 -Project MyGi -Runtime CoreCLR|NativeAOT|Wasm`. Windows G and the browser SSGI button toggle indirect diffuse light. The preset includes half-resolution bounded ray tracing, current-frame depth/normal filtering, and GPU checks for black/constant HDR donors and metallic receivers. Temporal accumulation, offscreen GI and full-frame performance certification remain separate work.

G7 SSGI temporal preset: new-ssgi-temporal-game.ps1 creates a static-world camera-reprojected GI example. It adds two typed ceil-half histories, exact ObjectId / depth / normal rejection, clamping and a deterministic successful-frame sampling sequence. Windows G / T and browser SSGI / accumulation buttons compare modes. Geometry, lights and LOD changes use conservative history rejection; moving-geometry reprojection, Hi-Z, offscreen GI and full-frame FPS certification remain future work.

G7 Surface Cook / Reload: `new-game.ps1 -Template browser-surface -Name MySurface`, then the normal `build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`. This profile automatically compiles the game's SurfaceRecipe / SceneDemo and cooks owned render products with distributed IL and pinned Slang; engine src/sources are not inputs. `cook-game.ps1 -Project MySurface -OutputDirectory <new-generation>` cooks a render update. Native R and the browser render-update control adopt fully prepared candidates and preserve the accepted generation on failure. Code changes use rebuild/restart with explicit checkpoint and camera restoration. See the generated README and docs/getting-started.md. Pinned compiler binaries and bundled notices are included as development tools, not runtime dependencies.

G7 portable Web Host: `new-game.ps1 -Template browser-host -Name MyGame`, then `build-game.ps1 -Project MyGame -Runtime CoreCLR|NativeAOT|Wasm`. Wasm needs `-EmsdkRoot <fixed Emscripten 3.1.56>`, and emits a standalone `site/` next to its real WASM product. The SDK contains three engine DLLs for each profile, pinned LLVM packages in the local feed, DOM input and Web Audio adapters. No engine sources are compiled by games. Run CoreCLR/NativeAOT with one new JSON result path; use `tools/browser-host/verify-game.cjs` and `preview.cjs` as described in the generated README. Full Scene Web migration, general template portability and frame performance remain separate work.

G7 shared Host: use `-Template scene-host` (schema31), build with either CoreCLR or NativeAOT. Three owned C# files use GameHost fixed scheduling, ordered input batches and explicit client checkpoints. `--self-test` covers 180 presents / 138 updates, real-window input, file save/resume, focus pause and native near/far/mouse travel. Web and real-time performance remain separate work; see `docs/getting-started.md`.

G6 templates: `scene-navigation-npc`, `scene-combat`, `scene-spawn-wave`, `scene-inventory`, `scene-dialogue` (schema 26–30). Each uses the scene-window DLL family and owns only its game sources. Generate with `new-game.ps1 -Template scene-dialogue -Name MyDialogue`; build with `build-game.ps1 -Project MyDialogue [-Runtime NativeAOT]`. Run the resulting DLL or exe with `EngineSdk/shaders new-output-directory [--self-test]`. The bounded self-test exercises 180 presents, real input, save/resume, rejected candidates, near/far/travel and resource recovery. Omit `--self-test` for manual play: RMB drag looks, WASD/QE moves, F10 closes. See the generated README and `docs/getting-started.md` for each feature and limits.

For an interactive general scene, generate with `-Template scene-window`. Run its produced DLL with `dotnet path/to/MyWindow.dll $sdk/shaders new-run-directory` (or the NativeAOT exe with the same arguments). Left click selects bodies, dragging the purple cube edits its SceneGraph, RMB drag looks, WASD/QE moves, Shift speeds up, Space adds Score and Esc closes. Actions and Pointer samples are recorded to input.json; append `--replay previous-run/input.json` to drive the same update path from that history. Append `--self-test` for a bounded real-window picking/camera/Logic check with near/far/travel diagnostic PNGs. Session and Logic snapshots are separate state owners, not a full-game checkpoint. The CLI/capture `scene-game` template remains available separately.

For Japanese text and retained UI, generate with `-Template scene-ui`. The same two runtime profiles expose TextAssetCache / AssetCache and UiDocument / UiInteraction without compiling engine source. Run the game with `$sdk/shaders new-run-directory --self-test` for the bounded UI, Logic, resize and camera check. See `docs/getting-started.md` for scope and remaining work.

For WAV assets, looping BGM and simultaneous effects, generate with `-Template scene-audio`. Run the game with `$sdk/shaders new-run-directory --self-test` for the bounded audio/UI/camera check, or omit `--self-test` to play. The same scene-window DLL family exposes WaveAudioImport / AudioClip / AudioMixer / WindowsAudioOutput; 4 game sources and no engine source compilation. See `docs/getting-started.md` for usage and limits.

For shared events and composable game rules, use `-Template scene-events` or `-Template scene-kit` (4 game sources each). For Title/Play/Pause/GameOver/Retry, actual scene replacement and explicit physics+Logic checkpoint, use `-Template scene-flow` (3 game sources). Run with `$sdk/shaders new-run-directory --self-test`, or omit the final flag for interactive play. These templates share the scene-window DLL family. Camera/UI/audio state and cross-owner simulation-step atomicity are outside the checkpoint. See `docs/getting-started.md`.

For G4 camera rigs, Tween/Curve, world sprites, flipbooks, 2D character physics and tilemaps, use `-Template scene-camera`, `scene-tween`, `scene-sprite`, `scene-flipbook`, `scene-physics2d` or `scene-tilemap`. Run with `$sdk/shaders new-run-directory --self-test` for bounded real-window input/save/near/far/travel checks, or omit the final flag to play. These share the 11-assembly scene-window family; only 3 or 4 game C# files are compiled. See `docs/getting-started.md` for controls, state owners and limits.

For G5 skeletal clips, crossfade/events and animation state graphs, use `-Template scene-skeletal`, `scene-animation-mixer` or `scene-animation-state`. Each game carries its own GLB and attribution/licenses in Content and runs with `$sdk/shaders new-run-directory [--self-test]`. See `docs/getting-started.md` for controls and bounded contracts.

Public API: start with [getting started](docs/getting-started.md), then [API index](docs/api-index.md) or machine-readable docs/api-search/lookup.json and compressed JSON shards (read-api-index.ps1). Games use binary engine assemblies. The shader development tool includes its single native worker source as a provenance input; engine edits require a source checkout and a new SDK export.

When relocating this SDK, copy the matching components next to it under components/. Windows NativeAOT uses windows-native. Browser profiles use web and Wasm also needs browser-wasm. See binary-sdk.json for the SHA-256 pins. Paths under lib and tools may share a file on NTFS. Treat all SDK files as immutable.

The binary manifest fixes payload lengths and SHA256. Each generated game pins its exact binary manifest. Changing SDK version requires explicit regeneration/rebinding. .NET/MSVC installations and expanded consumer NuGet caches remain external prerequisites. Existing source-checkout Console / ProjectCli.Open integration is a separate path; this SDK supplies independent generation, build and standalone game execution.
'@
    if(!$Browser){
        $readme=$readme.Replace('Windows x64 / Browser Host','Windows x64').Replace(' Browser profiles use web and Wasm also needs browser-wasm.','')
        $readme=$readme.Substring(0,$readme.IndexOf('G7 SSGI preset:'))+$browserNote+"`n`n"+$readme.Substring($readme.IndexOf('G7 shared Host:'))
    }
    Write-SdkText 'README.md' $readme
    # Hash source inputs for provenance, but never distribute engine source snapshots.
    $sourcePaths=@(Get-SdkReferencePaths $taskRoot | Sort-Object -CaseSensitive)
    $taskSourceFiles=@(foreach($source in $sourcePaths){
        [pscustomobject]@{path=[IO.Path]::GetRelativePath($taskRoot,$source).Replace('\','/');sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant();bytes=(Get-Item -LiteralPath $source).Length}
    })
    Write-SdkText 'docs/profiles.json' ($taskProfiles | ConvertTo-Json -Depth 8)
    & $taskDotnet (Join-Path $script:SdkOutput 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --write-api-index $script:SdkOutput --profiles (Join-Path $script:SdkOutput 'docs/profiles.json')
    if($LASTEXITCODE -ne 0){throw 'Public API indexing failed.'}
    foreach($doc in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/docs') -File){
        Copy-SdkFile $doc.FullName ('docs/'+$doc.Name)
    }
    & (Join-Path $PSScriptRoot 'generate-threejs-map.ps1') -Check
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/docs/api-search/threejs-map.json') 'docs/api-search/threejs-map.json'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/docs/api-search/relevance-questions.json') 'docs/api-search/relevance-questions.json'
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Rendering/GlslLibrary/noise-v1.glsl') 'glsl/llmge/noise-v1.glsl'
    foreach($source in $taskSourceFiles){
        if((Get-FileHash -LiteralPath (Join-Path $taskRoot $source.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $source.sha256){throw 'Source inputs changed during export.'}
    }
    if(($sourcePaths -join [Environment]::NewLine) -cne (@(Get-SdkReferencePaths $taskRoot | Sort-Object -CaseSensitive) -join [Environment]::NewLine)){throw 'Source input file list changed during export.'}
    Test-DevelopmentEngineBundleCurrent -Root $taskRoot -Bundle $script:SdkEngineBundle
    foreach($taskBrowserInput in $script:SdkBrowserInputs){if((Get-FileHash -LiteralPath $taskBrowserInput.path).Hash-cne$taskBrowserInput.sha256){throw 'Browser Host inputs changed during export'}}
    $generatorCurrent=Get-EngineCliInputGraph $taskRoot (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') $taskDotnet CoreCLR $false '' Locked $false
    if($generatorCurrent.InputKey -cne $generator.InputKey){throw 'Generator source/tool/package inputs changed during SDK export.'}
    foreach($tool in $taskNugetTools){if((Get-FileHash -LiteralPath $tool.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $tool.sha256){throw 'NuGet content hash tools changed during export.'}}
    $taskSourceKey=Get-EngineBuildHash @($taskSourceFiles | ForEach-Object {$_.path+'|'+$_.sha256+'|'+$_.bytes})
    $taskRevision=(& git -c 'safe.directory=*' -C $taskRoot rev-parse HEAD).Trim()
    if($LASTEXITCODE -ne 0 -or $revision -cne $taskRevision){throw 'Source revision changed during SDK export.'}
    # XML on tools is consumed by the indexer above. Only reference assemblies
    # need XML sidecars in the shipped SDK.
    foreach ($sidecar in Get-ChildItem (Join-Path $script:SdkOutput 'tools') -File -Recurse -Filter '*.xml') {
        if ([IO.File]::Exists([IO.Path]::ChangeExtension($sidecar.FullName,'.dll'))) { [IO.File]::Delete($sidecar.FullName) }
    }
    . (Join-Path $PSScriptRoot 'private/binary-sdk-layout.ps1')
    $components=@(Split-SdkComponents $script:SdkOutput (Join-Path $taskEvidence 'components') -Browser:$Browser)
    $files=@(Get-SdkFiles $script:SdkOutput | Where-Object {-not $_.path.StartsWith('sources/',[StringComparison]::Ordinal)})
    $manifest=[ordered]@{schemaVersion=1;contract='engine-binary-sdk-v1';sdkVersion='10.0.403';targetFramework='net10.0';runtimeIdentifier='win-x64';sourceRevision=$taskRevision;sourceFingerprint=$taskSourceKey;sourcesPath='sources';sourceManifestPath=$null;fixedShaderContract=2;browser=[bool]$Browser;profiles=$taskProfiles;files=$files;components=$components}
    $bytes=Join-SdkPayloadFiles $script:SdkOutput $files $script:SdkLinked
    Write-SdkText 'binary-sdk.json' ($manifest | ConvertTo-Json -Depth 12)
    & node $moduleCheck $script:SdkOutput
    if ($LASTEXITCODE) { throw 'SDK_MODULE_CHECK: assign the generated paths above before publishing.' }
    Assert-SdkSize $script:SdkOutput $bytes $components
    if($automatic){$generationDigest=Get-SdkGenerationDigest $script:SdkOutput}
    & $taskDotnet (Join-Path $script:SdkOutput 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $script:SdkOutput
    if($LASTEXITCODE -ne 0){throw 'Exported SDK payload verification failed.'}
    if($automatic){
        $env:ENGINE_SDK_BUILD_INPUT=$taskEnvironment.ENGINE_SDK_BUILD_INPUT
        if((Get-SdkGenerationInput).Key -cne $generationInput.Key){throw 'SDK inputs changed during export. Retry with stable inputs.'}
        $completedGeneration=@{status='complete';input=$generationInput.Key;name=[IO.Path]::GetFileName($script:SdkOutput);digest=$generationDigest}
    }
    $taskReport.status='passed'
}catch{$taskReport.diagnostic=$_.Exception.Message;throw}
finally{
    foreach($name in $taskEnvironment.Keys){[Environment]::SetEnvironmentVariable($name,$taskEnvironment[$name],'Process')}
    if($exportStarted){[IO.File]::WriteAllText((Join-Path $taskEvidence 'report.json'),($taskReport | ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))}
}
if($automatic){Write-EngineBuildReceipt $generationReceipt $completedGeneration}
Write-Output ('SDK exported: '+$script:SdkOutput)
}finally{$generationLock.Dispose()}
