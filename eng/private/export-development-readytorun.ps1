# Uses the fixed SDK's ReadyToRun targets and preinstalled packs. No restore feed
# is available to this build. The runtime can continue using the original IL.
function Export-DevelopmentReadyToRun([string]$Dotnet,[string]$Evidence,[xml]$Bundled){
    $pack=$Bundled.Project.ItemGroup.KnownCrossgen2Pack | Where-Object {
        $_.Include -ceq 'Microsoft.NETCore.App.Crossgen2' -and $_.TargetFramework -ceq 'net10.0'
    }
    $packVersion=[string]$pack.Crossgen2PackVersion
    $packDirectory=Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.crossgen2.win-x64/$packVersion"
    if(-not $packVersion -or -not [IO.File]::Exists((Join-Path $packDirectory '.nupkg.metadata'))){
        Write-Output "SDK_DEV_READYTORUN: using IL; fixed local Crossgen2 pack $packVersion is unavailable."
        return
    }

    $work=Join-Path $Evidence 'readytorun'
    $assemblyDirectory=Join-Path $work 'assemblies'
    $null=[IO.Directory]::CreateDirectory($assemblyDirectory)
    $originals=[ordered]@{}
    $shaderReferences=@('Engine.Rendering.dll','Engine.Rendering.Vulkan.dll','Engine.Rendering.Live.dll',
        'Engine.Rendering.Live.Contracts.dll','Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll')
    $references=foreach($directory in 'tools/shader-dev','lib/scene-window/coreclr','tools/skeleton-development'){
        foreach($file in Get-ChildItem -LiteralPath (Join-Path $script:SdkOutput $directory) -Filter '*.dll' -File | Sort-Object Name -CaseSensitive){
            if(($directory -ceq 'tools/shader-dev' -and $file.Name -cnotin $shaderReferences) -or $originals.Contains($file.Name)){continue}
            $originals[$file.Name]=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
            $name=[Security.SecurityElement]::Escape($file.BaseName)
            [IO.File]::Copy($file.FullName,(Join-Path $assemblyDirectory $file.Name))
            "<Reference Include=`"$name`" HintPath=`"assemblies/$name.dll`" Private=`"true`" />"
        }
    }
    $feeds=Join-Path $work 'offline-feed'
    $null=[IO.Directory]::CreateDirectory($feeds)
    $project=Join-Path $work 'ReadyToRun.csproj'
    [IO.File]::WriteAllText($project,@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <SelfContained>false</SelfContained>
    <PublishReadyToRun>true</PublishReadyToRun>
    <EnableDefaultItems>false</EnableDefaultItems>
    <ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>
    <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="ReadyToRun.cs" />
    $($references -join "`n    ")
  </ItemGroup>
</Project>
"@)
    [IO.File]::WriteAllText((Join-Path $work 'ReadyToRun.cs'),'internal static class ReadyToRunBuild {}')
    $config=Join-Path $work 'offline.config'
    [IO.File]::WriteAllText($config,'<configuration><packageSources><clear /><add key="offline" value="offline-feed" /></packageSources></configuration>')
    $inputs=@($PSCommandPath,$Dotnet,$project,$config,(Join-Path $work 'ReadyToRun.cs'))
    $inputs+=@(Get-EngineShaderCacheFiles $assemblyDirectory)
    foreach($packRoot in $packDirectory,(Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$packVersion")){
        $inputs+=@(Get-EngineShaderCacheFiles $packRoot)
    }
    # A worktree may share .tools through a read-only junction. Check only
    # descendants of this trusted tool root, as for the P6 shader compiler.
    $tools=Join-Path $taskRoot '.tools'
    foreach($folder in "dotnet/packs/Microsoft.NETCore.App.Ref/$packVersion",'dotnet/sdk/10.0.403/Sdks/Microsoft.NET.Sdk'){
        $directory=Join-Path $tools $folder
        Assert-EngineShaderToolPath $directory $tools
        $inputs+=@(foreach($file in Get-ChildItem -LiteralPath $directory -File -Force -Recurse){
            if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Redirected ReadyToRun input.'}
            $file.FullName
        })
    }
    $digests=Get-EngineBuildParallelDigests @($inputs | Sort-Object -CaseSensitive)
    $key=Get-EngineBuildHash (@((Get-EngineBuildNativeSnapshotKey $taskRoot))+@($digests | ForEach-Object {
        $_.Path.Replace($work,'<work>')+'|'+$_.Sha256
    }))
    $product=Get-SdkCachedProduct 'readytorun' $key {
        param($destination)
        & $Dotnet restore $project --configfile $config -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false
        if($LASTEXITCODE -ne 0){throw 'SDK_DEV_READYTORUN: offline restore failed for the installed fixed packs.'}
        & $Dotnet publish $project -c Release --no-restore -o $destination -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false
        if($LASTEXITCODE -ne 0){throw 'SDK_DEV_READYTORUN: Crossgen2 compilation failed.'}
    }
    $output=$product.Path
    Write-Output "SDK ReadyToRun cache hit: $($product.CacheHit)"

    $images=[ordered]@{}
    foreach($name in $originals.Keys){
        $path=Join-Path $output $name
        if(-not [IO.File]::Exists($path)){continue}
        $stream=[IO.File]::OpenRead($path)
        try{
            $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
            try{$native=$pe.PEHeaders.CorHeader.ManagedNativeHeaderDirectory.Size -gt 0}finally{$pe.Dispose()}
        }finally{$stream.Dispose()}
        if($native){
            Copy-SdkFile $path ('tools/development-readytorun/'+$name)
            $images[$name]=$originals[$name]
        }
    }
    if(-not $images.Count){throw 'SDK_DEV_READYTORUN: no managed native images were generated.'}
    Write-SdkText 'tools/development-readytorun/inputs.json' ($images | ConvertTo-Json -Compress)
    Write-Output "SDK_DEV_READYTORUN: exported $($images.Count) development images with Crossgen2 $packVersion."
}
