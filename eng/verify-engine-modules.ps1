#Requires -Version 7.5
# Small offline fixture. No PATH change, real user installation, VS or GPU required.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$out = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Path $out
. (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1')
$store = Join-Path $out 'components'
$install = Join-Path $out 'installed'
$bin = Join-Path $install 'bin'
$null = New-Item -ItemType Directory -Path $bin
$source = Join-Path $store 'fixture'
$null = New-Item -ItemType Directory -Path (Join-Path $source 'packages')
Set-Content -LiteralPath (Join-Path $source 'packages/test.nupkg') -Value 'fixture'
$digest = Get-SdkComponentDigest $source
$pin = @{name='windows-native';sha256=$digest.sha256;bytes=$digest.bytes}
$name = 'windows-native-' + $pin.sha256.Substring(0,16)
[IO.Directory]::Move($source,(Join-Path $store $name))

function Invoke-ModuleCase([string]$Name, [string]$Pattern, [int]$ExitCode, [string[]]$Words) {
    $log = Join-Path $out "$Name.log"
    & pwsh -NoProfile -File (Join-Path $bin 'engine.ps1') @Words *> $log
    if ($LASTEXITCODE -ne $ExitCode -or !(Select-String -LiteralPath $log -Pattern $Pattern -Quiet)) {
        throw "Unexpected $Name result. See $log"
    }
    Write-Output "PASS $Name"
}

# Give two releases identical component pins. Still reject a ZIP for the other release.
$packages = @()
foreach ($id in '20261230-000001-aaaaaaa','20261230-000002-bbbbbbb') {
    $sdk = Join-Path $out "builds/$id/EngineSdk"
    $null = New-Item -ItemType Directory -Path $sdk
    $scriptPath = Join-Path $sdk 'sdk-components.ps1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1') -Destination $scriptPath
    $entry = @{path='sdk-components.ps1';bytes=(Get-Item $scriptPath).Length;sha256=(Get-FileHash $scriptPath).Hash.ToLowerInvariant()}
    @{browser=$false;components=@($pin);files=@($entry);profiles=@();sourceRevision=$id} |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $sdk 'binary-sdk.json')
    $dir = Join-Path $out $id
    $package = & (Join-Path $PSScriptRoot 'package-engine-sdk.ps1') -Sdk $sdk -OutputDirectory $dir | ConvertFrom-Json
    $packages += Join-Path $dir $package.windowsNative.package
}
$build = Join-Path $install "builds/$id"
$info = Join-Path $package.folder 'distribution.json'
$catalog = Get-Content -LiteralPath $info -Raw | ConvertFrom-Json
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $package.folder $catalog.package),$build)
Copy-Item -LiteralPath $info -Destination $build
foreach ($file in 'engine.ps1','modules.ps1') { Copy-Item -LiteralPath (Join-Path $package.folder $file) -Destination $bin }
$record = Join-Path $install 'current.json'
@{sdk=(Join-Path $build 'EngineSdk');binarySdkJsonSha256=$catalog.binarySdkJsonSha256} | ConvertTo-Json | Set-Content -LiteralPath $record
$before = (Get-FileHash $record).Hash
$add = @('modules','add','windows-native','--source')
$bad = Join-Path $out 'broken.zip'
Set-Content -LiteralPath $bad -Value 'interrupted'
Invoke-ModuleCase 'missing' 'SDK_COMPONENT_MISSING' 1 @('release','-Project',$out)
Invoke-ModuleCase 'broken' 'SDK_MODULE_ARCHIVE_HASH' 1 ($add + $bad)
Invoke-ModuleCase 'wrong-version' 'SDK_MODULE_ARCHIVE_HASH' 1 ($add + $packages[0])
Invoke-ModuleCase 'still-absent' 'windows-native.*missing' 0 @('modules','list')
Invoke-ModuleCase 'add-folder' 'installed and verified' 0 ($add + $dir)
Invoke-ModuleCase 'add-zip' 'already installed' 0 ($add + $packages[1])
Invoke-ModuleCase 'list' 'windows-native.*installed' 0 @('modules','list')
$existing = Join-Path $install "components/$name/packages/test.nupkg"
Set-Content -LiteralPath $existing -Value 'corrupted'
Invoke-ModuleCase 'damaged-store' 'SDK_COMPONENT_HASH' 1 ($add + $dir)
if ((Get-FileHash $record).Hash -cne $before -or (Get-Content $existing) -cne 'corrupted') { throw 'Replaced existing state' }
