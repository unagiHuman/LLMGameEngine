#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$Script,
      [string]$ScriptArgumentsJson='[]',[string]$SdkRoot=$PSScriptRoot,[string]$Dotnet,[Nullable[int]]$ShaderCacheFileBytes,
      [switch]$DevelopmentVerificationCache,[hashtable]$DevelopmentArguments)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $SdkRoot));$game=Resolve-SdkPath $Project;$scriptPath=Resolve-SdkPath $Script
if(-not [IO.File]::Exists($scriptPath) -or [IO.Path]::GetExtension($scriptPath) -ine '.ps1'){throw 'SDK_FLOW_SCRIPT: an existing PowerShell script is required.'}
$arguments=ConvertFrom-Json -InputObject $ScriptArgumentsJson -NoEnumerate
if($arguments -isnot [array] -or @($arguments|Where-Object {$_ -isnot [string]}).Count){throw 'SDK_FLOW_ARGUMENTS: supply a JSON array of strings.'}
if($DevelopmentArguments -and (-not $DevelopmentVerificationCache -or $scriptPath -ine (Join-Path $sdk 'dev-skeleton.ps1'))){
    throw 'SDK_FLOW_ARGUMENTS: named development arguments require the SDK skeleton script.'
}
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
$binding=$manifest.binarySdk
if(-not $binding -or [IO.Path]::GetFullPath((Join-Path $game $binding.sdkRoot)) -ine $sdk){throw 'SDK_FLOW_BINDING: select the SDK pinned by the game.'}
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}

function Open-SdkReadLocks([string]$root){
    $handles=[Collections.Generic.List[IO.FileStream]]::new()
    $pending=[Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($root))
    $sources=[IO.Path]::Combine($root,'sources')
    $entries=0
    try{
        while($pending.Count){foreach($item in $pending.Pop().EnumerateFileSystemInfos()){
            $entries++;if($entries -gt 16384){throw 'SDK_FLOW_LOCK_BOUNDS'}
            if($item.FullName -ieq $sources){continue}
            $attributes=$item.Attributes
            if($attributes -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_FLOW_LOCK_PATH'}
            if($attributes -band [IO.FileAttributes]::Directory){$pending.Push($item);continue}
            if($handles.Count -ge 4097){throw 'SDK_FLOW_LOCK_BOUNDS'}
            $handles.Add([IO.File]::Open($item.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
        }}
        return ,$handles
    }catch{foreach($handle in $handles){$handle.Dispose()};throw}
}

$oldReceipt=$env:ENGINE_BINARY_SDK_RECEIPT;$oldNonce=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
$oldShaderBudget=$env:ENGINE_SHADER_CACHE_FILE_BYTES;$oldShaderDirectory=$env:ENGINE_SHADER_CACHE_DIRECTORY
$receipt=Join-Path ([IO.Path]::GetTempPath()) ('engine-sdk-flow-'+[Guid]::NewGuid().ToString('N')+'.json');$handles=$null;$exitCode=1;$receiptOwned=$false;$clock=[Diagnostics.Stopwatch]::StartNew()
try{
    $env:ENGINE_BINARY_SDK_RECEIPT=$null;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=$null
    if($null -ne $ShaderCacheFileBytes){if($ShaderCacheFileBytes -lt 20 -or $ShaderCacheFileBytes -gt 33554432){throw 'AUTHORING_CACHE_BUDGET_POLICY'};$env:ENGINE_SHADER_CACHE_FILE_BYTES=$ShaderCacheFileBytes.ToString([Globalization.CultureInfo]::InvariantCulture);$env:ENGINE_SHADER_CACHE_DIRECTORY=Join-Path $game '.cache/sdk-flow-shader'}
    if(-not $IsWindows){Write-Warning 'SDK_FLOW_LOCK_UNAVAILABLE: using the original full verification for each build.'}
    else{try{$handles=Open-SdkReadLocks $sdk}catch{Write-Warning 'SDK_FLOW_LOCK_UNAVAILABLE: using the original full verification for each build.'}}
    if($null -ne $handles){
        $env:ENGINE_BINARY_SDK_RECEIPT=$receipt;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=[Guid]::NewGuid().ToString('N')
        Write-Host "SDK_FLOW_READ_LOCKED: $($handles.Count) files."
        if($env:ENGINE_BUILD_TIMING -eq '1'){Write-Host ('SDK_FLOW_LOCK_MS {0:F3}' -f $clock.Elapsed.TotalMilliseconds)};$clock.Restart()
        $verification=@('--verify-binary-sdk',$sdk,'--profile',$binding.profileId,'--manifest-sha256',$binding.manifestSha256,'--write-receipt',$receipt)
        if($DevelopmentVerificationCache){
            # Default inside the game folder; an absolute override may move it.
            $cache=$env:ENGINE_DEV_SDK_VERIFICATION_CACHE_DIRECTORY
            if(!$cache){$cache=Join-Path $game '.cache/dev-sdk-verification-v1'}
            $verification+=@('--development-cache',$cache)
        }
        & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') @verification
        if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
        $receiptOwned=$true
        if($env:ENGINE_BUILD_TIMING -eq '1'){Write-Host ('SDK_FLOW_VERIFY_MS {0:F3}' -f $clock.Elapsed.TotalMilliseconds)}
    }else{
        & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256
        if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    }
    if($DevelopmentArguments){
        # The development supervisor already started a dedicated PowerShell
        # child with redirected stdin and stdout. Run the verified host script
        # there so opening a session does not create a second PowerShell host.
        & $scriptPath @DevelopmentArguments
        $exitCode=0
    }else{
        $pwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop).Source
        & $pwsh -NoProfile -File $scriptPath @arguments
        $exitCode=$LASTEXITCODE
    }
}finally{
    if($null -ne $handles){foreach($handle in $handles){$handle.Dispose()}}
    if($receiptOwned -and (Test-Path -LiteralPath $receipt)){
        try{$saved=Get-Content -LiteralPath $receipt -Raw|ConvertFrom-Json;if($saved.nonce -ceq $env:ENGINE_BINARY_SDK_RECEIPT_NONCE){Remove-Item -LiteralPath $receipt}else{Write-Warning 'SDK_FLOW_RECEIPT_OWNERSHIP: retained unexpected receipt.'}}
        catch{Write-Warning 'SDK_FLOW_RECEIPT_OWNERSHIP: retained unreadable receipt.'}
    }
    $env:ENGINE_BINARY_SDK_RECEIPT=$oldReceipt;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=$oldNonce
    $env:ENGINE_SHADER_CACHE_FILE_BYTES=$oldShaderBudget;$env:ENGINE_SHADER_CACHE_DIRECTORY=$oldShaderDirectory
}
exit $exitCode
