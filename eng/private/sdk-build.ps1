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

function Build-SdkCookTools([int]$Workers){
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
        $generation=[Guid]::NewGuid().ToString('N')
        if($saved.key -ceq $key -and $saved.generation -cmatch '^[0-9a-f]{32}$' -and
           (Test-EngineBuildTree (Join-Path $cache $saved.generation) $saved.files)){
            $generation=$saved.generation
        }
        $root=Join-Path $cache $generation
        $targets=Join-Path $taskRoot 'eng/private/sdk-compile.targets'
        $builds=$tools | ForEach-Object -ThrottleLimit $Workers -Parallel {
            $ErrorActionPreference='Stop'
            $project=Join-Path $using:taskRoot ("src/"+$_.project+"/"+$_.project+".csproj")
            $output=Join-Path $using:taskEvidence $_.output
            $log=Join-Path $using:taskEvidence ($_.id+'.log')
            $obj=Join-Path $using:root $_.artifacts
            $options=$_.options
            $watch=[Diagnostics.Stopwatch]::StartNew()
            & $using:taskDotnet build $project -c Release @options -p:RestoreLockedMode=true --artifacts-path $obj -m:1 -nr:false -p:UseSharedCompilation=false "-p:CustomAfterMicrosoftCommonTargets=$using:targets" -o $output *> $log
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
