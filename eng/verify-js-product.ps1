# Small source tree, no SDK or GPU.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/binary-sdk/game-product.ps1"
$dir=[IO.Directory]::CreateTempSubdirectory().FullName
try {
    $null=New-Item -ItemType Directory "$dir/src/bin"
    Set-Content "$dir/game-sdk-manifest.json" '{"templateId":"js-three"}'
    Set-Content "$dir/src/bin/mesh.js" 'v1'
    $first=Get-GameSourceFingerprint $dir
    Set-Content "$dir/src/bin/mesh.js" 'v2'
    if((Get-GameSourceFingerprint $dir) -eq $first){throw 'src/bin change missed'}
} finally { [IO.Directory]::Delete($dir,$true) }
