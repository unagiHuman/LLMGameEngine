<#
.SYNOPSIS
J27: builds the engine's libnode (Node.js 26.15 as a DLL, V8 pointer compression) and packs it as the local NuGet
package Engine.LibNode.win-x64 that the JS backend references on Windows (src/Engine.Js, the SDK's build/js.props).

.DESCRIPTION
The source is microsoft/v8-jsi at the commit in eng/libnode/libnode.json, the one Microsoft.JavaScript.LibNode.win-x64
26.3.27 was built from (it has the node_embedding_* API that node-api-dotnet calls; a plain Node.js build does not).
Differences from that package (see eng/libnode/README.md):
  - V8 pointer compression (multi-cage, no sandbox): JS objects are smaller and three.js runs faster. The V8 heap is
    limited to 4 GiB, as in Chrome.
  - No Temporal (it needs Rust), OpenSSL without assembly (no NASM).
  - The stela manifest (embedding API description, resource STELA 1) is left out: it needs libclang 22.
Needs Visual Studio 2022 with C++ and the ClangCL toolset, Python 3, Node.js on PATH. About 2.5 hours and 13 GB.

The package's bytes are fixed by the DLL alone (fixed zip timestamps and order). A rebuilt DLL differs in bytes, so
packing a new build changes the package hash: update libnode.json's nupkg_sha512 and the packages*.lock.json files
that list Engine.LibNode.win-x64 (restore with -p:RestoreLockedMode=false once).

.EXAMPLE
pwsh -NoProfile -File eng/libnode/build-libnode.ps1 -Source C:\src\v8-jsi
pwsh -NoProfile -File eng/libnode/build-libnode.ps1 -Source C:\src\v8-jsi -Dll C:\built\libnode.dll   # pack only
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [string]$Dll,
    [string]$Out
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$spec=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'libnode.json') -Raw | ConvertFrom-Json
if(-not $Out){$Out=Join-Path $root $spec.feed}
$Source=(Resolve-Path -LiteralPath $Source).Path
$config=Get-Content -LiteralPath (Join-Path $Source 'config.json') -Raw | ConvertFrom-Json
if([string]$config.nodejs_version -cne [string]$spec.source.node){throw "LIBNODE_SOURCE: $Source has Node $($config.nodejs_version), expected $($spec.source.node) (v8-jsi $($spec.source.commit), $($spec.source.archive))."}
$node=Join-Path $Source 'deps/nodejs'

if(-not $Dll){
    # The stela step needs libclang 22: run eng/libnode/stela-skip.cjs instead (idempotent).
    $gyp=Join-Path $Source 'src/libnode.gyp'
    $text=[IO.File]::ReadAllText($gyp)
    $skip=(Join-Path $PSScriptRoot 'stela-skip.cjs').Replace('\','/')
    if(-not $text.Contains('stela-skip.cjs')){
        $pattern="(?s)            '<\(libnode_root\)/tools/stela/src/stela\.ts',\r?\n            'gen', 'embed',.*?            '--stamp', '<\(libnode_stela_out\)/libnode\.dll\.stela\.stamp',\r?\n"
        $match=[regex]::Match($text,$pattern)
        if(-not $match.Success){throw "LIBNODE_STELA_PATCH: the stela action in $gyp is not the expected one."}
        $nl=if($match.Value.Contains("`r`n")){"`r`n"}else{"`n"}
        $text=$text.Remove($match.Index,$match.Length).Insert($match.Index,"            '$skip',$nl            '<(libnode_stela_out)',$nl")
        [IO.File]::WriteAllText($gyp,$text)
        Write-Host "Patched $gyp (stela manifest left out)."
    }
    $cmd=Join-Path ([IO.Path]::GetTempPath()) ('libnode-build-'+[guid]::NewGuid().ToString('N')+'.cmd')
    @(
        '@echo off'
        "pushd `"$node`""
        "set config_flags=$($spec.config_flags)"
        "call vcbuild.bat $($spec.vcbuild)"
        'exit /b %errorlevel%'
    ) -join "`r`n" | Set-Content -LiteralPath $cmd -Encoding ascii
    Write-Host "Building libnode in $node (about 2.5 hours)..."
    try{& cmd.exe /d /c $cmd; $code=$LASTEXITCODE}finally{Remove-Item -LiteralPath $cmd -Force -ErrorAction SilentlyContinue}
    if($code -ne 0){throw "LIBNODE_BUILD_FAILED: vcbuild exit $code."}
    $Dll=Join-Path $node 'out/Release/libnode.dll'
}
$Dll=(Resolve-Path -LiteralPath $Dll).Path
$bytes=[IO.File]::ReadAllBytes($Dll)
foreach($export in 'node_embedding_runtime_create','napi_create_function'){
    if([Text.Encoding]::ASCII.GetString($bytes).IndexOf($export) -lt 0){throw "LIBNODE_EXPORTS: $Dll has no $export."}
}

# The package: runtimes/win-x64/native/libnode.dll, the Node.js license (with its bundled components), v8-jsi's
# license (the embedding API and build scripts) and a README; fixed timestamps and order, so the DLL fixes the bytes.
$id=[string]$spec.package; $version=[string]$spec.version
$nuspec=@"
<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>$id</id>
    <version>$version</version>
    <title>Node.js $($spec.source.node) library (libnode) for win-x64, V8 pointer compression</title>
    <authors>LLMGameEngine</authors>
    <requireLicenseAcceptance>false</requireLicenseAcceptance>
    <license type="file">LICENSE</license>
    <readme>README.md</readme>
    <description>Node.js $($spec.source.node) built as a shared library with Node-API and the Node.js embedding API, from microsoft/v8-jsi $($spec.source.commit), with V8 pointer compression. Built by eng/libnode/build-libnode.ps1 of LLMGameEngine.</description>
    <repository type="git" url="$($spec.source.repository)" commit="$($spec.source.commit)" />
  </metadata>
</package>
"@
$readme=@"
# $id $version

libnode.dll (Node.js $($spec.source.node), V8 $($spec.source.v8)) for the LLMGameEngine JS backend.

- Source: $($spec.source.repository) at $($spec.source.commit), the source of $($spec.source.same_source_as).
- configure: $($spec.config_flags)
- vcbuild: $($spec.vcbuild)
- V8 pointer compression without the sandbox: the V8 heap is limited to 4 GiB (as in Chrome).
- No Temporal API. OpenSSL without assembly. The stela manifest (resource STELA 1) is not embedded.
- LICENSE: the Node.js license with its bundled components (V8, ICU, OpenSSL, libuv, ...).
  LICENSE.v8-jsi.txt: the license of v8-jsi (embedding API, build scripts).
"@
$files=[ordered]@{
    '[Content_Types].xml'=[Text.Encoding]::UTF8.GetBytes('<?xml version="1.0" encoding="utf-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="nuspec" ContentType="application/octet" /><Default Extension="dll" ContentType="application/octet" /><Default Extension="txt" ContentType="application/octet" /><Default Extension="md" ContentType="application/octet" /><Default Extension="_" ContentType="application/octet" /><Default Extension="xml" ContentType="application/octet" /><Default Extension="" ContentType="application/octet" /></Types>')
    "$id.nuspec"=[Text.Encoding]::UTF8.GetBytes($nuspec.Replace("`r`n","`n"))
    'LICENSE'=[IO.File]::ReadAllBytes((Join-Path $node 'LICENSE'))
    'LICENSE.v8-jsi.txt'=[IO.File]::ReadAllBytes((Join-Path $Source 'LICENSE'))
    'README.md'=[Text.Encoding]::UTF8.GetBytes($readme.Replace("`r`n","`n"))
    'lib/netstandard2.0/_._'=[byte[]]@()
    'runtimes/win-x64/native/libnode.dll'=$bytes
}
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$nupkg=Join-Path $Out ("$id.$version.nupkg".ToLowerInvariant())
$stamp=[DateTimeOffset]::new(2026,12,21,0,0,0,[TimeSpan]::Zero)
Add-Type -AssemblyName System.IO.Compression
$stream=[IO.File]::Create($nupkg)
try{
    $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    foreach($name in $files.Keys){
        $entry=$zip.CreateEntry($name,[IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime=$stamp
        $w=$entry.Open(); try{$w.Write($files[$name],0,$files[$name].Length)}finally{$w.Dispose()}
    }
    $zip.Dispose()
}finally{$stream.Dispose()}
$sha512=[Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($nupkg)))
Write-Host "Packed $nupkg ($((Get-Item $nupkg).Length) bytes)"
Write-Host "sha512 $sha512"
if($spec.nupkg_sha512 -and $spec.nupkg_sha512 -cne $sha512){
    Write-Warning "LIBNODE_PACKAGE_CHANGED: libnode.json names $($spec.nupkg_sha512). A new DLL needs libnode.json and the lock files updated (see the script help)."
}
