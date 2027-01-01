#Requires -Version 7.5
# Distribution maintainer only. Matching Actions artifacts are inputs, never a dependency of a game.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$HostDirectory,
      [Parameter(Mandatory)][string]$NodeDirectory,
      [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$pin=Join-Path $PSScriptRoot 'android-runtime.json'
$runtime=Get-Content -Raw -LiteralPath $pin | ConvertFrom-Json
& node (Join-Path $PSScriptRoot '../android/host-inputs.cjs') --check-host $HostDirectory
if ($LASTEXITCODE) { throw 'PACKAGE_ANDROID_RUNTIME: check the fixed host inputs and rebuild before packaging.' }
$root=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if(Test-Path -LiteralPath $root){throw "ANDROID_OUTPUT_EXISTS: $root"}
$inputs=foreach($item in $runtime.files){
    $rel=$item.path
    $src=if($rel -in 'libnode.so','notices/LICENSE.node.txt','notices/LICENSE.v8-jsi.txt','notices/NOTICE.ndk.txt'){
        Join-Path $NodeDirectory ([IO.Path]::GetFileName($rel))
    }else{Join-Path $HostDirectory $rel}
    if(!(Test-Path -LiteralPath $src -PathType Leaf) -or (Get-FileHash -LiteralPath $src).Hash -ne $item.sha256){
        throw "ANDROID_RUNTIME_HASH: $rel (host run $($runtime.hostRun), libnode run $($runtime.libnodeRun))"
    }
    @{source=$src;dest=(Join-Path $root $rel);hash=$item.sha256}
}
[void][IO.Directory]::CreateDirectory((Join-Path $root 'notices'))
foreach($i in $inputs){
    Copy-Item -LiteralPath $i.source -Destination $i.dest
    if((Get-FileHash -LiteralPath $i.dest).Hash -ne $i.hash){throw "ANDROID_RUNTIME_HASH: $($i.dest)"}
}
Copy-Item -LiteralPath $pin -Destination (Join-Path $root runtime.json)
