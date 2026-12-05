# The directory overrides namespace only the in-memory endpoint. No process
# identity, launch request, or warm process data is persisted on disk.
function Get-DevPreparedEndpoint {
    $scope=Get-DevCacheDirectory 'ENGINE_DEV_PREWARM_DIRECTORY' '.cache/dev-prepared-host'
    'Engine.PreparedHost.'+(Get-DevRestoreHash ($game.ToUpperInvariant()+"`n"+$sdk.ToUpperInvariant()+"`n"+$scope.ToUpperInvariant()))
}

function Send-DevPreparedCommand([string]$Command,$StartInfo) {
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',(Get-DevPreparedEndpoint),'InOut','CurrentUserOnly')
    $reader=$writer=$deadline=$process=$null
    try {
        $pipe.Connect(10)
        $deadline=[Threading.CancellationTokenSource]::new(600)
        $reader=[IO.StreamReader]::new($pipe,[Text.Encoding]::UTF8,$false,4096,$true)
        $writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),4096,$true)
        $writer.AutoFlush=$true
        $writer.WriteLine($Command)
        $response=$reader.ReadLineAsync($deadline.Token).AsTask().GetAwaiter().GetResult()
        if(!$StartInfo){return $response}
        if($response -eq 'miss' -or !$response){return}
        $identity=ConvertFrom-Json -InputObject $response
        $process=[Diagnostics.Process]::GetProcessById([int]$identity.pid)
        if($process.HasExited -or $process.StartTime.ToUniversalTime().Ticks -ne [long]$identity.startTicks -or
            $process.MainModule.FileName -ine [IO.Path]::GetFullPath($Dotnet)){return}
        $writer.WriteLine('go')
        $claimed=$process
        $process=$null
        return $claimed
    } catch [TimeoutException] {} catch [OperationCanceledException] {} catch [IO.IOException] {} catch [ArgumentException] {} catch [InvalidOperationException] {}
    finally {
        if($process){$process.Dispose()}
        if($writer){$writer.Dispose()}
        if($reader){$reader.Dispose()}
        if($deadline){$deadline.Dispose()}
        $pipe.Dispose()
    }
}

function Set-DevHostJit($StartInfo) {
    switch ($env:ENGINE_DEV_HOST_JIT) {
        'quick' {
            $StartInfo.Environment['DOTNET_TieredCompilation']='1'
            $StartInfo.Environment['DOTNET_TieredPGO']='0'
            $StartInfo.Environment['DOTNET_TC_QuickJit']='1'
            $StartInfo.Environment['DOTNET_TC_QuickJitForLoops']='1'
        }
        'pgo-quick' {
            $StartInfo.Environment['DOTNET_TieredCompilation']='1'
            $StartInfo.Environment['DOTNET_TieredPGO']='1'
            $StartInfo.Environment['DOTNET_TC_QuickJit']='1'
            $StartInfo.Environment['DOTNET_TC_QuickJitForLoops']='1'
        }
    }
}

function Get-DevPreparedRuntime([string]$Key) {
    $entry=Get-DevHostCacheEntry
    $gate=$null
    $stream=$null
    try {
        $gate=Get-DevHostCacheGate $entry
        $receipt=Get-Item -LiteralPath (Join-Path $entry 'host.json') -ErrorAction SilentlyContinue
        if(!$receipt -or $receipt.Length -gt 262144 -or ($receipt.Attributes -band [IO.FileAttributes]::ReparsePoint)){return}
        $proof=Get-Content -LiteralPath $receipt.FullName -Raw | ConvertFrom-Json -AsHashtable
        if($proof.key -cne $Key){return}
        $name=$manifest.gameName+'.runtimeconfig.json'
        $file=Get-Item -LiteralPath (Join-Path $entry "product/$name") -ErrorAction SilentlyContinue
        if(!$file -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){return}
        $null=@(Get-DevHostProductFiles $entry)
        $stream=[IO.File]::Open($file.FullName,'Open','Read','Read')
        $hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream))
        if($hash -cne $proof.files[$name]){return}
        $result=@{path=$file.FullName;key=$Key+':'+$hash;stream=$stream;gate=$gate}
        $stream=$gate=$null
        return $result
    } catch [IO.IOException] {} finally {
        if($stream){$stream.Dispose()}
        if($gate){$gate.Dispose()}
    }
}

function Start-DevPreparedHost([string]$Key,[int]$Lifetime) {
    if((Send-DevPreparedCommand 'probe') -ceq 'ready'){
        throw 'GAME_DEV_PREPARED_HOST_EXISTS: stop the current prepared host first.'
    }
    $runtime=Get-DevPreparedRuntime $Key
    if(!$runtime){throw 'GAME_DEV_PREPARED_HOST_CACHE: successfully start this game once with the same SDK and launch environment.'}
    try {
        $start=[Diagnostics.ProcessStartInfo]::new()
        $start.FileName=$Dotnet
        $start.UseShellExecute=$false
        $start.CreateNoWindow=$true
        $start.RedirectStandardOutput=$true
        $start.RedirectStandardError=$true
        $start.Environment['DOTNET_MODIFIABLE_ASSEMBLIES']='debug'
        Set-DevHostJit $start
        foreach($arg in @('exec','--runtimeconfig',$runtime.path,(Join-Path $tools 'Engine.SkeletonDevelopment.dll'),
            '--prepare-host',(Get-DevPreparedEndpoint),$runtime.key,[string]$Lifetime)){
            $start.ArgumentList.Add($arg)
        }

        $process=[Diagnostics.Process]::Start($start)
        $ready=$false
        try {
            $line=$process.StandardOutput.ReadLineAsync()
            if(!$line.Wait(20000) -or $line.Result -cne "GAME_DEV_PREPARED_HOST_READY $($process.Id)"){
                $detail=if($process.HasExited){$process.StandardError.ReadToEnd()}
                throw "GAME_DEV_PREPARED_HOST_FAILED: $detail"
            }
            $ready=$true
            Write-Host $line.Result
        } finally {
            if(!$ready -and !$process.HasExited){$process.Kill();$process.WaitForExit()}
            $process.Dispose()
        }
    } finally {
        $runtime.stream.Dispose()
        $runtime.gate.Dispose()
    }
}

function Claim-DevPreparedHost($StartInfo,[string]$Key) {
    $product=$StartInfo.WorkingDirectory
    foreach($name in 'Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll'){
        if((Get-FileHash -LiteralPath (Join-Path $tools $name)).Hash -cne
            (Get-FileHash -LiteralPath (Join-Path $product $name)).Hash){return}
    }
    $runtime=Join-Path $product ($manifest.gameName+'.runtimeconfig.json')
    $Key+=':'+(Get-FileHash -LiteralPath $runtime).Hash.ToLowerInvariant()
    $variables=[ordered]@{}
    foreach($name in 'SKELETON_DEV_STARTUP_INPUTS','SKELETON_DEV_PREWARM','SKELETON_DEV_PIPELINE_CACHE',
        'SKELETON_DEV_DATA_TEXTURE_CACHE','SKELETON_DEV_SDK_ID','SKELETON_DEV_FIXED_VIEW','SKELETON_DEV_PRODUCT_PACING',
        'SKELETON_DEV_GAME','SKELETON_DEV_COMPILER','SKELETON_DEV_ADAPTER','SKELETON_DEV_STANDARD',
        'SKELETON_DEV_SDK','SKELETON_DEV_SHADER_WORK','SKELETON_DEV_SHADER_CACHE','ENGINE_DEV_NONFINITE',
        'ENGINE_BINARY_SDK_RECEIPT','ENGINE_BINARY_SDK_RECEIPT_NONCE','ENGINE_SKELETON_DEV_SESSION_NONCE'){
        $variables[$name]=$StartInfo.Environment[$name]
    }
    $self=[Diagnostics.Process]::GetCurrentProcess()
    try {
        $claim=[ordered]@{
            Key=$Key; AssemblyPath=$StartInfo.ArgumentList[0]
            Arguments=@($StartInfo.ArgumentList | Select-Object -Skip 1)
            Parent=$PID; ParentStartTicks=$self.StartTime.ToUniversalTime().Ticks
            Environment=$variables
        }
        Send-DevPreparedCommand ($claim | ConvertTo-Json -Compress -Depth 4) $StartInfo
    } finally {$self.Dispose()}
}

function Write-DevPreparedLog($HostInfo) {
    if(!$HostInfo.prepared){return}
    $path=Join-Path $HostInfo.control 'prepared.stdout'
    if(![IO.File]::Exists($path)){return}
    $stream=[IO.File]::Open($path,'Open','Read','ReadWrite')
    try {
        $stream.Position=$HostInfo.preparedLogOffset
        $reader=[IO.StreamReader]::new($stream)
        while($null -ne ($line=$reader.ReadLine())){Write-Host $line}
        $HostInfo.preparedLogOffset=$stream.Position
    } finally {$stream.Dispose()}
}
