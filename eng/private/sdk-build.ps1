# Every profile must pass the same fixed-graph checks as a console bundle.
# NativeAOT consumes this IL. It does not run ILC until game publication.
function Export-SdkEngineLibraries([int]$Workers){
    $profiles=[ordered]@{}
    $samples=[ordered]@{gravity='Samples.GravityGate';physics='Samples.PhysicsWalk';scene='Samples.Scene';'scene-window'='Samples.SceneWindow'}
    foreach($family in $samples.Keys){
        $sample=$samples[$family]
        $directory=Join-Path $taskRoot "src/$sample"
        [xml]$xml=Get-Content -LiteralPath (Join-Path $directory "$sample.csproj") -Raw
        foreach($reference in $xml.SelectNodes('//ProjectReference')){
            $reference.SetAttribute('Include',[IO.Path]::GetFullPath([string]$reference.Include,$directory))
        }
        foreach($runtime in 'CoreCLR','NativeAOT'){
            $id="$family-$runtime"
            $mirror=Join-Path $taskRoot ".cache/binary-sdk-build/$id"
            Assert-EngineBuildDirectory $mirror $taskRoot
            $null=[IO.Directory]::CreateDirectory($mirror)
            $definition=Get-DevelopmentBundleDefinition $taskRoot $xml $mirror $runtime
            Assert-DevelopmentBundleGamePackages $xml $definition.Packages
            $null=Get-DevelopmentBundleLockPlans $mirror $definition.Packages $definition.LockProjects $false
            $profiles[$id]=$definition
        }
        foreach($lock in 'packages.development-coreclr.lock.json','packages.development-native.lock.json'){
            Add-SdkPackagesFromLock (Join-Path $directory $lock)
        }
    }

    # A single MSBuild graph schedules each project once, in dependency order.
    # Do not infer the native closure by subtracting just the CoreCLR executable.
    $union=[pscustomobject]@{
        Direct=@($profiles.Values.Direct | Sort-Object -Unique -CaseSensitive)
        Projects=@($profiles.Values.Projects | Sort-Object Path -Unique -CaseSensitive)
    }
    $bundle=Get-DevelopmentEngineProduct $taskRoot $union CoreCLR PrivateOffline (Join-Path $taskEvidence 'engine') $Workers
    try{
        if(-not(Test-EngineBuildTree $bundle.Products $bundle.Files)){throw 'Engine bundle differs from its accepted product manifest.'}
        foreach($project in $union.Projects){Add-SdkPackagesFromLock $project.Lock}
        $taskReport.engineBuild=[ordered]@{workers=$Workers;projects=$union.Projects.Name;invalidated=$bundle.Product.InvalidatedProjects;buildMs=$bundle.Product.BuildMs}
        foreach($family in $samples.Keys){
            $libraries=@{}
            foreach($runtime in 'CoreCLR','NativeAOT'){
                $id="$family-$runtime"
                $names=$profiles[$id].Projects.Name
                $reload='Engine.Reload.CoreClr' -cin $names
                $files=@(foreach($file in $bundle.Files){
                    if($file.name -match '^Engine\.GameBundle\.'){continue}
                    if($file.name -match '^(Engine\..+)\.(dll|xml|pdb|exe|deps\.json|runtimeconfig\.json)$'){
                        if($Matches[1] -cnotin $names){continue}
                    }elseif($file.name -match '(^|[\\/])Microsoft\.CodeAnalysis\.'){
                        if(-not $reload){continue}
                    }elseif($file.name -cnotin @('Silk.NET.Core.dll','Silk.NET.Vulkan.dll','Microsoft.DotNet.PlatformAbstractions.dll','Microsoft.Extensions.DependencyModel.dll')){
                        throw "Unexpected shared SDK dependency: $($file.name)"
                    }
                    $file
                })
                $lib="lib/$family/"+$runtime.ToLowerInvariant()
                foreach($file in $files){
                    Copy-SdkFile (Join-Path $bundle.Products $file.name) "$lib/$($file.name)" $file.bytes $file.sha256
                }
                $references=@($bundle.References | Where-Object Name -CIn $names)
                if($references.Count -ne $names.Count){throw "Incomplete SDK reference set: $id"}
                $libraries[$runtime]=[pscustomobject]@{Files=$files;References=$references;Products=(Join-Path $script:SdkOutput $lib)}
                $taskReport.bundles+=@([ordered]@{family=$family;runtime=$runtime;inputKey=$bundle.InputKey;cacheHit=$bundle.CacheHit;projects=$names})
            }
            Write-SdkFamilyProps $family $libraries.CoreCLR $libraries.NativeAOT
        }
        if(-not(Test-EngineBuildTree $bundle.Products $bundle.Files)){throw 'Engine bundle changed during SDK copy.'}
        Test-DevelopmentEngineBundleCurrent -Root $taskRoot -Bundle $bundle
        $script:SdkEngineBundle=$bundle
    }finally{foreach($stream in $bundle.Streams){$stream.Dispose()}}
}


function Get-SdkBuildWorkers {
    # Leave one core and 2 GiB for the OS. A compiler also parallelizes internally.
    $cores=[Environment]::ProcessorCount
    $free=[GC]::GetGCMemoryInfo().TotalAvailableMemoryBytes
    try{
        $cores=[Math]::Min($cores,[int](Get-CimInstance Win32_Processor -ErrorAction Stop | Measure-Object NumberOfCores -Sum).Sum)
        $free=[Math]::Min($free,[long](Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).FreePhysicalMemory*1KB)
    }catch{return 1}
    return [Math]::Max(1,[int][Math]::Min(4,[Math]::Min([Math]::Floor(($cores-1)/2),[Math]::Floor(($free-2GB)/3GB))))
}

# Offer only checked project intermediates. The consuming MSBuild graph must
# independently obtain the same IL key before it can skip its compiler.
function Copy-SdkSharedIL($Bundle,[string]$Destination){
    $null=[IO.Directory]::CreateDirectory($Destination)
    foreach($project in $Bundle.EngineProjects){
        $name=$project.Name
        $statePath=Join-Path $Bundle.CacheRoot "states/a/$name.json"
        if(![IO.File]::Exists($statePath)){continue}
        $state=Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        $obj=Join-Path $Bundle.CacheRoot "a/obj/$name"
        if($state.project -cne $project.Path -or $state.globalKey -cne $Bundle.Product.InputDiagnostics.globalKey -or
           !(Test-EngineBuildTree $obj $state.obj)){continue}
        $release=Join-Path $obj 'release'
        $files=@('sdk-compile.sha256.il',"$name.dll","$name.xml","$name.pdb","refint/$name.dll")
        if(@($files | Where-Object {![IO.File]::Exists((Join-Path $release $_))}).Count){continue}
        $dll=$Bundle.References | Where-Object Name -CEQ $name
        if((Get-FileHash -LiteralPath (Join-Path $release "$name.dll")).Hash -ine $dll.Sha256){continue}
        $target=Join-Path $Destination $name
        $null=[IO.Directory]::CreateDirectory((Join-Path $target 'refint'))
        foreach($file in $files){[IO.File]::Copy((Join-Path $release $file),(Join-Path $target $file))}
    }
}

function Build-SdkCookTools([int]$Workers,[switch]$Browser){
    # These locked builds differ in RID, package graph or shader defines.
    # Only intermediates persist. Every output and log belongs to this export.
    $tools=@(
        @{id='surface-tool';project='Engine.Rendering.WebGpu.Tool';artifacts='browser-surface/build';output='browser-surface/tool'
          options=@('-p:PublishAot=false','-p:NuGetAudit=false','-p:NuGetLockFilePath=packages.webgpu-cook.lock.json')}
        @{id='shader-dev';project='Engine.GraphicsShowcase.Live';artifacts='shader-dev-build';output='shader-dev'
          options=@('-r','win-x64','-p:EnableShaderDevelopmentWorker=true')}
        @{id='author-shader-cook';project='Engine.AuthorShaderCook';artifacts='author-shader-cook-build';output='author-shader-cook'
          options=@('-r','win-x64')}
    )
    if(!$Browser){$tools=@($tools | Where-Object id -CNE 'surface-tool')}
    $tools+=@(@{id='pipeline';output='pipeline'},@{id='worker';output='shader-dev-worker'})
    $p6Key=$shaders.InputKey
    $cache=Join-Path $taskRoot '.cache/binary-sdk-compilers'
    Assert-EngineBuildDirectory $cache $taskRoot
    $null=[IO.Directory]::CreateDirectory($cache)
    $guard=[IO.File]::Open((Join-Path $cache 'build.lock'),'OpenOrCreate','ReadWrite','None')
    try{
        $key=Get-EngineBuildNativeSnapshotKey $taskRoot
        $receipt=Join-Path $cache 'tools.json'
        $saved=$null
        if([IO.File]::Exists($receipt)){
            try{$saved=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json}catch{}
        }
        $verified=$false
        $generation=[Guid]::NewGuid().ToString('N')
        if($saved.key -ceq $key -and $saved.generation -cmatch '^[0-9a-f]{32}$' -and
           (Test-EngineBuildTree (Join-Path $cache $saved.generation) $saved.files)){
            $generation=$saved.generation
            $verified=$true
        }
        $root=Join-Path $cache $generation
        $targets=Join-Path $taskRoot 'eng/private/sdk-compile.targets'
        $builds=$tools | ForEach-Object -ThrottleLimit $Workers -Parallel {
            $ErrorActionPreference='Stop'
            if($_.id -in 'pipeline','worker'){
                $taskRoot=$using:taskRoot
                $log=Join-Path $using:taskEvidence ($_.id+'.log')
                $output=Join-Path $using:taskEvidence $_.output
                $watch=[Diagnostics.Stopwatch]::StartNew()
                if($_.id -eq 'worker'){
                    & (Join-Path $taskRoot 'eng/build-shader-dev-worker.ps1') -OutputDirectory $output -SdkCache *> $log
                }else{
                    . (Join-Path $taskRoot 'eng/private/build-product-cache.ps1')
                    . (Join-Path $taskRoot 'eng/private/shader-build-cache.ps1')
                    . (Join-Path $taskRoot 'eng/private/sdk-products.ps1')
                    $product=Get-SdkPipelineProduct $using:p6Key 6> $log
                    $null=[IO.Directory]::CreateDirectory($output)
                    # Copy only the independently verified pipeline outputs.
                    Copy-Item -LiteralPath (Join-Path $product.Path 'a') -Destination (Join-Path $output 'a') -Recurse
                    "SDK pipeline cache hit: $($product.CacheHit)" | Set-Content -LiteralPath $log
                }
                [pscustomobject]@{tool=$_.id;exitCode=0;ms=$watch.ElapsedMilliseconds;log=$log}
                return
            }
            $project=Join-Path $using:taskRoot ("src/"+$_.project+"/"+$_.project+".csproj")
            $output=Join-Path $using:taskEvidence $_.output
            $log=Join-Path $using:taskEvidence ($_.id+'.log')
            $obj=Join-Path $using:root $_.artifacts
            $options=$_.options
            $watch=[Diagnostics.Stopwatch]::StartNew()
            & $using:taskDotnet build $project -c Release @options -p:RestoreLockedMode=true --artifacts-path $obj -m:1 -nr:false -p:UseSharedCompilation=false "-p:CustomAfterMicrosoftCommonTargets=$using:targets" "-p:SdkSharedIL=$using:sharedIL" "-p:SdkVerifiedObj=$using:verified" -o $output *> $log
            [pscustomobject]@{tool=$_.id;exitCode=$LASTEXITCODE;ms=$watch.ElapsedMilliseconds;log=$log}
        }
        if(@($builds).Count -ne $tools.Count){throw 'SDK tool build did not complete.'}
        foreach($build in $builds){
            if($build.exitCode -ne 0){
                Get-Content -LiteralPath $build.log -Tail 20 | Write-Host
                throw "SDK tool build failed: $($build.tool) ($($build.log))"
            }
        }
        $taskReport.toolBuilds=$builds
        Write-EngineBuildReceipt $receipt @{key=$key;generation=$generation;files=@(Get-EngineBuildTree $root -Parallel)}
    }finally{$guard.Dispose()}
}
