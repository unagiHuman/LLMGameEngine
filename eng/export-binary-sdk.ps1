#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
. (Join-Path $PSScriptRoot 'private/development-engine-bundle.ps1')
. (Join-Path $PSScriptRoot 'private/shader-build-cache.ps1')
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
    [IO.File]::WriteAllText($path,$Text,[Text.UTF8Encoding]::new($false))
}
function Copy-SdkFile([string]$Source,[string]$Relative,[long]$ExpectedBytes=-1,[string]$ExpectedSha256='',[string]$ExpectedContentHash=''){
    if((Get-Item -LiteralPath $Source -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK export rejects redirected files.'}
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
        $outputStream=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$inputStream.CopyTo($outputStream);$outputStream.Flush($true)}finally{$outputStream.Dispose()}
        if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $before){throw 'SDK copy bytes changed.'}
    }finally{$inputStream.Dispose()}
}
function Get-SdkFiles([string]$Directory){
    foreach($path in Get-DevelopmentTreePaths $Directory | Sort-Object -CaseSensitive){
        $item=Get-Item -LiteralPath $path -Force
        [pscustomobject]@{path=[IO.Path]::GetRelativePath($Directory,$path).Replace('\','/');sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant();bytes=$item.Length}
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
            foreach($name in @('Microsoft.CodeAnalysis','Microsoft.CodeAnalysis.CSharp')){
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

if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/binary-sdk/EngineSdk-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6))}
$script:SdkOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(-not $script:SdkOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'SDK output must stay in this workspace.'}
$taskOutputFirst=[IO.Path]::GetRelativePath($taskRoot,$script:SdkOutput).Split([IO.Path]::DirectorySeparatorChar)[0]
if($taskOutputFirst -in @('src','spec','plans','assets','eng','tests','third_party','.cache','.tools','.git')){throw 'SDK output cannot overlap engine inputs or compiler caches.'}
Assert-EngineBuildDirectory ([IO.Path]::GetDirectoryName($script:SdkOutput)) $taskRoot -SkipSubtree
if(Test-Path -LiteralPath $script:SdkOutput){throw 'SDK output must be a new directory.'}
$null=[IO.Directory]::CreateDirectory($script:SdkOutput)
$taskEvidence=Join-Path $taskRoot ('artifacts/binary-sdk-export/'+[Guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($taskEvidence)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not [IO.File]::Exists($taskDotnet)){throw 'Run pwsh -File eng/engine.ps1 sdk setup once before building the SDK.'}
$taskNugetTools=@()
foreach($name in @('NuGet.Common','NuGet.Versioning','NuGet.Frameworks','NuGet.Packaging')){
    $path=Join-Path $taskRoot ('.tools/dotnet/sdk/10.0.401/'+$name+'.dll')
    $null=[Reflection.Assembly]::LoadFrom($path)
    $taskNugetTools+=@([pscustomobject]@{path=$path;sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()})
}
$taskEnvironment=@{};foreach($name in @('DOTNET_CLI_HOME','NUGET_PACKAGES','NUGET_HTTP_CACHE_PATH','NUGET_SCRATCH','NUGET_PLUGINS_CACHE_PATH')){$taskEnvironment[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
$taskReport=[ordered]@{schemaVersion=1;status='failed';output=$script:SdkOutput;nugetContentHashTools=$taskNugetTools;bundles=@();packages=@();sourceFiles=0;diagnostic=$null}
$script:SdkPackages=@{}
try{
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    $env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
    $taskBundles=@{}
    foreach($family in @('gravity','physics')){
        $sample=if($family -ceq 'gravity'){'Samples.GravityGate'}else{'Samples.PhysicsWalk'}
        $projectDirectory=Join-Path $taskRoot ('src/'+$sample)
        foreach($runtime in @('CoreCLR','NativeAOT')){
            Write-Output ('Preparing '+$family+' '+$runtime+' engine DLLs')
            [xml]$xml=Get-Content -LiteralPath (Join-Path $projectDirectory ($sample+'.csproj')) -Raw
            foreach($reference in $xml.SelectNodes('//ProjectReference')){$reference.SetAttribute('Include',[IO.Path]::GetFullPath((Join-Path $projectDirectory ([string]$reference.Include))))}
            $mirror=Join-Path $taskRoot ('.cache/binary-sdk-build/'+$family+'-'+$runtime)
            $null=[IO.Directory]::CreateDirectory($mirror)
            $bundle=Get-DevelopmentEngineBundle -Root $taskRoot -Xml $xml -MirrorDirectory $mirror -Runtime $runtime -RestoreMode PrivateOffline -EvidenceDirectory (Join-Path $taskEvidence ($family+'-'+$runtime))
            try{
                if(-not(Test-EngineBuildTree $bundle.Products $bundle.Files)){throw 'Engine bundle differs from its accepted product manifest.'}
                $name=if($runtime -ceq 'CoreCLR'){'coreclr'}else{'nativeaot'}
                foreach($file in $bundle.Files){
                    if($file.name -match '^Engine\.GameBundle\.'){continue}
                    Copy-SdkFile (Join-Path $bundle.Products $file.name) ('lib/'+$family+'/'+$name+'/'+$file.name) $file.bytes $file.sha256
                }
                if(-not(Test-EngineBuildTree $bundle.Products $bundle.Files)){throw 'Engine bundle changed during SDK copy.'}
                Test-DevelopmentEngineBundleCurrent -Root $taskRoot -Bundle $bundle
                $taskBundles[$family+'-'+$runtime]=$bundle
                $taskReport.bundles+=@([ordered]@{family=$family;runtime=$runtime;inputKey=$bundle.InputKey;cacheHit=$bundle.CacheHit;projects=@($bundle.EngineProjects.Name)})
                foreach($p in $bundle.EngineProjects){Add-SdkPackagesFromLock $p.Lock}
            }finally{foreach($stream in $bundle.Streams){$stream.Dispose()}}
        }
        Write-SdkFamilyProps $family $taskBundles[$family+'-CoreCLR'] $taskBundles[$family+'-NativeAOT']
        foreach($lock in @('packages.development-coreclr.lock.json','packages.development-native.lock.json')){Add-SdkPackagesFromLock (Join-Path $projectDirectory $lock)}
    }
    Write-Output 'Preparing independent game generator'
    $generator=Get-EngineCliProduct -Root $taskRoot -Project 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj' -Identity 'binary-sdk-generator' -Assembly 'Engine.Gameplay.SdkGenerator' -Runtime CoreCLR -EvidenceDirectory (Join-Path $taskEvidence 'generator')
    if(-not(Test-EngineBuildTree $generator.Products $generator.Files)){throw 'Generator product manifest changed.'}
    foreach($file in $generator.Files){Copy-SdkFile (Join-Path $generator.Products $file.name) ('tools/generator/'+$file.name) $file.bytes $file.sha256}
    if(-not(Test-EngineBuildTree $generator.Products $generator.Files)){throw 'Generator products changed during SDK copy.'}
    Write-Output 'Preparing fixed template shaders'
    $shaders=Get-EngineP6ShaderProduct -Root $taskRoot
    foreach($file in Get-SdkFiles $shaders.Products){if($file.path.StartsWith('a/',[StringComparison]::Ordinal)){Copy-SdkFile (Join-Path $shaders.Products $file.path) ('shaders/'+$file.path.Substring(2))}}
    foreach($lock in @('src/Engine.Gameplay.SdkGenerator/packages.lock.json','eng/WindowsSdk/packages.lock.json')){Add-SdkPackagesFromLock (Join-Path $taskRoot $lock)}
    # SDK PackageDownload entries are deliberately absent from packages.lock.json.
    # Pin their content separately so an empty consumer cache works offline too.
    $downloads=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/framework-downloads.json') -Raw | ConvertFrom-Json
    [xml]$bundled=Get-Content -LiteralPath (Join-Path $taskRoot '.tools/dotnet/sdk/10.0.401/Microsoft.NETCoreSdk.BundledVersions.props') -Raw
    $runtimeVersion=[string]$bundled.Project.PropertyGroup.BundledNETCoreAppPackageVersion
    if($downloads.schemaVersion -ne 1 -or $downloads.sdkVersion -cne '10.0.401' -or $downloads.runtimeIdentifier -cne 'win-x64' -or @($downloads.packages).Count -ne 4){throw 'Fixed framework download manifest is invalid.'}
    foreach($package in $downloads.packages){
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
    $taskProfiles=@()
    foreach($directory in @('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development')){
        $template=Join-Path $taskRoot ('assets/templates/'+$directory)
        $descriptor=Get-Content -LiteralPath (Join-Path $template 'sdk-template.json') -Raw | ConvertFrom-Json
        foreach($file in Get-SdkFiles $template){Copy-SdkFile (Join-Path $template $file.path) ('templates/'+$directory+'/'+$file.path)}
        $family=if($directory.StartsWith('gravity-')){'gravity'}else{'physics'}
        $props='build/profiles/'+$descriptor.id+'.props'
        Write-SdkText $props ('<Project><Import Project="$(MSBuildThisFileDirectory)../'+$family+'.props" /></Project>')
        $taskProfiles+=@([ordered]@{templateId=$descriptor.id;propsPath=$props;publicAssemblies=@($descriptor.publicProjects);binariesPathCoreClr=('lib/'+$family+'/coreclr');binariesPathNativeAot=('lib/'+$family+'/nativeaot')})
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
  <Target Name="VerifyEngineBinarySdk" BeforeTargets="PrepareForBuild">
    <Error Condition="'$(NETCoreSdkVersion)' != '10.0.401' or '$(TargetFramework)' != 'net10.0'" Text="Binary SDK requires .NET SDK 10.0.401 and net10.0." />
    <Error Condition="'$(RuntimeIdentifier)' != '' and '$(RuntimeIdentifier)' != 'win-x64'" Text="Binary SDK supports win-x64 only." />
    <Error Condition="'$(EngineBinarySdkRoot)' == '' or '$(EngineBinarySdkManifestSha256)' == '' or '$(EngineBinarySdkProfile)' == ''" Text="Missing generated binary SDK binding." />
    <Exec Command="&quot;$(_BinaryDotnet)&quot; &quot;$(EngineBinarySdkRoot)tools/generator/Engine.Gameplay.SdkGenerator.dll&quot; --verify-binary-sdk &quot;$(EngineBinarySdkRoot)&quot; --profile &quot;$(EngineBinarySdkProfile)&quot; --manifest-sha256 &quot;$(EngineBinarySdkManifestSha256)&quot;" />
  </Target>
</Project>
'@
    Write-SdkText 'build/Engine.BinarySdk.props' $common
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/new-game.ps1') 'new-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/build-game.ps1') 'build-game.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/dotnet-host.ps1') 'dotnet-host.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot 'binary-sdk/framework-downloads.json') 'build/framework-downloads.json'
    Copy-SdkFile (Join-Path $taskRoot 'global.json') 'global.json'
    foreach($name in @('LICENSE.txt','ThirdPartyNotices.txt')){Copy-SdkFile (Join-Path ([IO.Path]::GetDirectoryName($taskDotnet)) $name) ('notices/dotnet/'+$name)}
    Copy-SdkFile (Join-Path $taskRoot 'LICENSE') 'LICENSE'
    Copy-SdkFile (Join-Path $taskRoot 'third_party/silk.net-2.23.0/LICENSE.md') 'notices/silk.net-2.23.0/LICENSE.md'
    Write-SdkText 'THIRD-PARTY-NOTICES.md' "# Third-party payloads`n`nThe package archives in packages/ retain their original vendor license and notice files. Engine runtime dependencies include Silk.NET and its package dependencies. Roslyn DLLs and satellites come from the fixed .NET SDK; the SDK license and third-party notices are in notices/dotnet/. .NET and Visual Studio installations remain external prerequisites.`n"
    Write-SdkText 'NuGet.Config' '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear /><add key="sdk" value="packages" /></packageSources></configuration>'
    Write-SdkText 'README.md' @'
# Engine binary SDK (Windows x64)

Install .NET SDK 10.0.401 and PowerShell 7. NativeAOT also requires Visual Studio C++ tools. The SDK contains engine IL DLLs, fixed dependency packages, templates and the game generator. NativeAOT still converts and links engine and game together.

From the SDK's parent directory, create: `pwsh -File ./EngineSdk/new-game.ps1 -Name MyGame`.
Build: `pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame`.
Use your actual SDK directory name in place of `EngineSdk`. The default template is gravity-gate-development; select another with `-Template`.
From inside MyGame, `-Project` can be omitted. Products go to a new sibling `.build/MyGame/CoreCLR-*` directory; the final line prints its absolute path. Repeating the same build command preserves old products.
Use `-Runtime NativeAOT` to publish the native game. The wrappers find an existing .NET SDK 10.0.401 host in ancestor `.tools/dotnet/`, `DOTNET_ROOT`, or PATH; they do not install it. `-Dotnet <dotnet.exe>` selects a host explicitly. Direct `dotnet build` / `dotnet publish` also work with the generated project when using the fixed SDK host.
The fixed template shader files are in `shaders/`; pass this path to the standalone game's shader option for graphical execution. CPU checks do not require GPU or shader compilation.

AI reference: read `sources/README.md` and `sources/source-manifest.json`, then `sources/src/Engine.*` and `sources/spec`. These are reference snapshots and are excluded from game compilation and SDK binary verification. Engine edits require a source checkout and a new SDK export. Never treat an edited reference file as the implementation inside the distributed DLLs.

The binary manifest fixes payload lengths and SHA256. Each generated game pins its exact binary manifest. Changing SDK version requires explicit regeneration/rebinding. .NET/MSVC installations and expanded consumer NuGet caches remain external prerequisites. Existing source-checkout Console / ProjectCli.Open integration is a separate path; this SDK supplies independent generation, build and standalone game execution.
'@
    Write-Output 'Copying AI reference source snapshot'
    $sourcePaths=@(Get-SdkReferencePaths $taskRoot | Sort-Object -CaseSensitive)
    foreach($source in $sourcePaths | Sort-Object -CaseSensitive){Copy-SdkFile $source ('sources/'+[IO.Path]::GetRelativePath($taskRoot,$source).Replace('\','/'))}
    $taskSourceFiles=@(Get-SdkFiles (Join-Path $script:SdkOutput 'sources'))
    foreach($file in $taskSourceFiles){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $file.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $file.sha256){throw 'Reference sources changed during export.'}}
    if(($sourcePaths -join "`n") -cne (@(Get-SdkReferencePaths $taskRoot | Sort-Object -CaseSensitive) -join "`n")){throw 'Reference source file list changed during export.'}
    foreach($bundle in $taskBundles.Values){Test-DevelopmentEngineBundleCurrent -Root $taskRoot -Bundle $bundle}
    $generatorCurrent=Get-EngineCliInputGraph $taskRoot (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') $taskDotnet CoreCLR $false '' Locked $false
    if($generatorCurrent.InputKey -cne $generator.InputKey){throw 'Generator source/tool/package inputs changed during SDK export.'}
    foreach($tool in $taskNugetTools){if((Get-FileHash -LiteralPath $tool.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $tool.sha256){throw 'NuGet content hash tools changed during export.'}}
    $taskSourceKey=Get-EngineBuildHash @($taskSourceFiles | ForEach-Object {$_.path+'|'+$_.sha256+'|'+$_.bytes})
    $taskRevision=(& git -c "safe.directory=$($taskRoot.Replace('\','/'))" -C $taskRoot rev-parse HEAD).Trim()
    if($LASTEXITCODE -ne 0){throw 'Source revision cannot be read.'}
    Write-SdkText 'sources/source-manifest.json' (([ordered]@{schemaVersion=1;contract='engine-reference-sources-v1';sourceRevision=$taskRevision;sourceFingerprint=$taskSourceKey;scope='export-time workspace source snapshot; exact file hashes, may include uncommitted SDK tooling changes';files=$taskSourceFiles}) | ConvertTo-Json -Depth 8)
    Write-SdkText 'sources/README.md' "# AI reference sources`n`nSource revision: $taskRevision`nSource fingerprint: $taskSourceKey`n`nThe exported file hashes identify the reference snapshot. Sources are not build inputs. Read the binary SDK manifest for the accepted DLLs; source edits do not change them.`n"
    $taskReport.sourceFiles=$taskSourceFiles.Count
    $files=@(Get-SdkFiles $script:SdkOutput | Where-Object {-not $_.path.StartsWith('sources/',[StringComparison]::Ordinal)})
    $manifest=[ordered]@{schemaVersion=1;contract='engine-binary-sdk-v1';sdkVersion='10.0.401';targetFramework='net10.0';runtimeIdentifier='win-x64';sourceRevision=$taskRevision;sourceFingerprint=$taskSourceKey;sourcesPath='sources';sourceManifestPath='sources/source-manifest.json';profiles=$taskProfiles;files=$files}
    Write-SdkText 'binary-sdk.json' ($manifest | ConvertTo-Json -Depth 12)
    & $taskDotnet (Join-Path $script:SdkOutput 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $script:SdkOutput
    if($LASTEXITCODE -ne 0){throw 'Exported SDK payload verification failed.'}
    $taskReport.status='passed'
    Write-Output ('SDK exported: '+$script:SdkOutput)
}catch{$taskReport.diagnostic=$_.Exception.Message;throw}
finally{
    foreach($name in $taskEnvironment.Keys){[Environment]::SetEnvironmentVariable($name,$taskEnvironment[$name],'Process')}
    [IO.File]::WriteAllText((Join-Path $taskEvidence 'report.json'),($taskReport | ConvertTo-Json -Depth 12),[Text.UTF8Encoding]::new($false))
}
