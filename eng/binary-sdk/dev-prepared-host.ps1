# The directory overrides namespace only the in-memory endpoint. No process
# identity, launch request, or warm process data is persisted on disk.
function Get-DevPreparedEndpoint {
    $scope=Get-DevCacheDirectory 'ENGINE_DEV_PREWARM_DIRECTORY' '.cache/dev-prepared-host'
    'Engine.PreparedHost.'+(Get-DevRestoreHash ($game.ToUpperInvariant()+"`n"+$sdk.ToUpperInvariant()+"`n"+$scope.ToUpperInvariant()))
}

function Send-DevPreparedCommand([string]$Command,$StartInfo,[scriptblock]$Request) {
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',(Get-DevPreparedEndpoint),'InOut','CurrentUserOnly')
    $reader=$writer=$deadline=$process=$handoff=$null
    try {
        $connect=[Diagnostics.Stopwatch]::GetTimestamp()
        try{$pipe.Connect(75)}
        finally{if($Request){Write-DevTiming 'prepared-host-connect' $connect}}
        if($Request){
            $Command=& $Request
            if(!$Command){return}
        }
        $handoff=[Diagnostics.Stopwatch]::GetTimestamp()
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
        # Keep the lifetime handle from before the handoff so the supervisor can
        # read the exit code after Windows removes the process from its PID list.
        $null=$process.SafeHandle
        $writer.WriteLine('go')
        if($reader.ReadLineAsync($deadline.Token).AsTask().GetAwaiter().GetResult() -cne 'claimed'){return}
        $claimed=$process
        $process=$null
        return $claimed
    } catch [TimeoutException] {} catch [OperationCanceledException] {} catch [IO.IOException] {} catch [ArgumentException] {} catch [InvalidOperationException] {}
    finally {
        if($Request -and $handoff){Write-DevTiming 'prepared-host-handoff' $handoff}
        if($process){$process.Dispose()}
        if($writer){try{$writer.Dispose()}catch [IO.IOException] {}}
        if($reader){$reader.Dispose()}
        if($deadline){$deadline.Dispose()}
        $pipe.Dispose()
    }
}

function Get-DevCompilerImage {
    $name='Engine.SkeletonDevelopment.dll'
    $original=Join-Path $tools $name
    if($readyToRunInputs -and $readyToRunInputs.Contains($name) -and
        (Get-FileHash -LiteralPath $original).Hash -ieq $readyToRunInputs[$name]){
        return Join-Path $readyToRun $name
    }
    return $original
}

function Get-DevPreparedFingerprint([string]$Product,[string]$Compiler) {
    $compilerDirectory=Split-Path -LiteralPath $Compiler
    if($compilerDirectory -ieq $readyToRun){
        # Keep the same IL-to-image checks used when installing the development host.
        foreach($name in 'Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll'){
            if(!$readyToRunInputs.Contains($name) -or
                (Get-FileHash -LiteralPath (Join-Path $tools $name)).Hash -ine $readyToRunInputs[$name]){return}
        }
    }
    $lines=[Collections.Generic.List[string]]::new()
    $lines.Add($Compiler)
    foreach($name in 'Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll'){
        $toolHash=(Get-FileHash -LiteralPath (Join-Path $compilerDirectory $name)).Hash
        if($toolHash -cne (Get-FileHash -LiteralPath (Join-Path $Product $name)).Hash){return}
        $lines.Add($toolHash)
    }
    $lines.Add((Get-FileHash -LiteralPath $Compiler).Hash)
    $lines.Add((Get-FileHash -LiteralPath (Join-Path $Product ($manifest.gameName+'.runtimeconfig.json'))).Hash)
    return Get-DevRestoreHash ($lines -join "`n")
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

function Get-DevPreparedRuntime([string]$Key,[string]$Compiler) {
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
        $fingerprint=Get-DevPreparedFingerprint (Split-Path -LiteralPath $file.FullName) $Compiler
        if(!$fingerprint){return}
        $result=@{path=$file.FullName;key=$Key+':'+$fingerprint;stream=$stream;gate=$gate}
        $stream=$gate=$null
        return $result
    } catch [IO.IOException] {} finally {
        if($stream){$stream.Dispose()}
        if($gate){$gate.Dispose()}
    }
}

function Start-DevPreparedHost([string]$Key,[int]$Lifetime) {
    $compiler=Get-DevCompilerImage
    $runtime=Get-DevPreparedRuntime $Key $compiler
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
        $deps=Join-Path $tools 'Engine.SkeletonDevelopment.deps.json'
        foreach($arg in @('exec','--runtimeconfig',$runtime.path,'--depsfile',$deps,$compiler,
            '--launch-prepared-host',$runtime.path,$deps,(Get-DevPreparedEndpoint),$runtime.key,[string]$Lifetime)){
            $start.ArgumentList.Add($arg)
        }

        $launcher=[Diagnostics.Process]::Start($start)
        try {
            $line=$launcher.StandardOutput.ReadLineAsync()
            $failure=$launcher.StandardError.ReadToEndAsync()
            if(!$launcher.WaitForExit(5000)){throw 'GAME_DEV_PREPARED_HOST_LAUNCH_TIMEOUT'}
            $launched=$line.GetAwaiter().GetResult()
            if($launcher.ExitCode -ne 0 -or $launched -cnotmatch '\A[0-9]+\z'){
                throw "GAME_DEV_PREPARED_HOST_FAILED: $($failure.GetAwaiter().GetResult())"
            }
            $process=[Diagnostics.Process]::GetProcessById([int]$launched)
        } finally {
            if(!$launcher.HasExited){$launcher.Kill($true);$launcher.WaitForExit()}
            $launcher.Dispose()
        }
        $ready=$false
        try {
            $clock=[Diagnostics.Stopwatch]::StartNew()
            while(!$process.HasExited -and $clock.Elapsed.TotalSeconds -lt 17){
                $reply=Send-DevPreparedCommand 'status'
                if($reply){
                    $status=ConvertFrom-Json -InputObject $reply
                    if($status.pid -ne $process.Id){throw 'GAME_DEV_PREPARED_HOST_EXISTS'}
                    $ready=$true
                    Write-Host "GAME_DEV_PREPARED_HOST_READY $($process.Id)"
                    Write-Host "GAME_DEV_PREPARED_HOST_RESOURCES $reply"
                    return
                }
            }
            if($process.HasExited){throw "GAME_DEV_PREPARED_HOST_FAILED: $($process.ExitCode)"}
            throw 'GAME_DEV_PREPARED_HOST_READY_TIMEOUT'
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
    Send-DevPreparedCommand -StartInfo $StartInfo -Request {
        $timing=[Diagnostics.Stopwatch]::GetTimestamp()
        $fingerprint=Get-DevPreparedFingerprint $StartInfo.WorkingDirectory $StartInfo.Environment['SKELETON_DEV_COMPILER']
        Write-DevTiming 'prepared-host-fingerprint' $timing
        if(!$fingerprint){return}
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
            [ordered]@{
                Key=$Key+':'+$fingerprint; AssemblyPath=$StartInfo.ArgumentList[0]
                Arguments=@($StartInfo.ArgumentList | Select-Object -Skip 1)
                Parent=$PID; ParentStartTicks=$self.StartTime.ToUniversalTime().Ticks
                Environment=$variables
            } | ConvertTo-Json -Compress -Depth 4
        } finally {$self.Dispose()}
    }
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
