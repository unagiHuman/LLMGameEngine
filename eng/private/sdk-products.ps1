# Private products of the binary exporter only. Keep incomplete builds out of
# receipts. Verify every cached file before handing its path to the exporter.
function Get-SdkProductKey([string[]]$Files,[string]$Options) {
    $rows=Get-EngineBuildParallelDigests @($Files | Sort-Object -Unique -CaseSensitive)
    Get-EngineBuildHash (@($Options)+@($rows | ForEach-Object {$_.Path+'|'+$_.Sha256}))
}

function Get-SdkCachedProduct([string]$Name,[string]$Key,[scriptblock]$Build){
    $cache=Join-Path $taskRoot ".cache/binary-sdk-products/$Name"
    Assert-EngineBuildDirectory $cache $taskRoot
    $null=[IO.Directory]::CreateDirectory($cache)
    $guard=[IO.File]::Open((Join-Path $cache 'build.lock'),'OpenOrCreate','ReadWrite','None')
    try{
        $receipt=Join-Path $cache 'current.json'
        $saved=$null
        if([IO.File]::Exists($receipt)){
            try{$saved=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json}catch{}
        }
        if($saved.key -ceq $Key -and $saved.generation -cmatch '^[0-9a-f]{32}$'){
            $accepted=Join-Path $cache $saved.generation
            if(Test-EngineBuildTree $accepted $saved.files){
                return [pscustomobject]@{Path=$accepted;CacheHit=$true;Files=$saved.files}
            }
        }
        $generation=[Guid]::NewGuid().ToString('N')
        $candidate=Join-Path $cache $generation
        & $Build $candidate | Out-Host
        $files=@(Get-EngineBuildTree $candidate -Parallel)
        if(!$files.Count){throw "SDK product is empty: $Name"}
        Write-EngineBuildReceipt $receipt @{key=$Key;generation=$generation;files=$files}
        [pscustomobject]@{Path=$candidate;CacheHit=$false;Files=$files}
    }finally{$guard.Dispose()}
}

function Get-SdkPipelineProduct([string]$P6Key){
    # P6 already locks and hashes the compiler, its archive and assets/shaders.
    $files=@(Join-Path $taskRoot 'eng/build-pipeline-shaders.ps1')
    $files+=@(Get-EngineShaderCacheFiles (Join-Path $taskRoot 'src/Engine.Rendering.Vulkan/Shaders'))
    $key=Get-SdkProductKey $files $P6Key
    Get-SdkCachedProduct 'pipeline' $key {
        param($destination)
        & (Join-Path $taskRoot 'eng/build-pipeline-shaders.ps1') -OutputDirectory $destination
        if((Get-SdkProductKey $files $P6Key) -cne $key){throw 'Pipeline shader inputs changed during build.'}
    }
}
