#Requires -Version 7.6
# For a fixed local checkout, toolchain, HEAD, process and Windows SDK profile only.
# Benchmark only: the caller supplies a known-good pair. Never issues a build receipt.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Sdk, [ValidateRange(1,8)][int]$Width=4)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
$payload=(Resolve-Path -LiteralPath $Sdk).Path
$components=Join-Path (Split-Path $payload) 'components'
if (!(Test-Path -LiteralPath "$payload/binary-sdk.json")) { throw 'Missing SDK manifest.' }
if (!('SdkProbe' -as [type])) { Add-Type -Path "$PSScriptRoot/SdkProbe.cs" }
$inputs=@('src','eng','spec','plans','assets','third_party','AGENTS.md','global.json',
          'LICENSE','Directory.Build.props','NuGet.Config','.agents/skills/llmgameengine-build',
          '.cache/nuget/packages','.tools/dotnet','.tools/slang-2026.19')

function Get-ProbeSnapshot($Prior) {
    $source=[SdkProbe]::Read($root,$inputs,$Width,$Prior.Source)
    # Fail closed on a changed input before looking at a cached product.
    if ($Prior -and $Prior.Source.Digest -cne $source.Digest) { throw 'Input changed.' }
    $body=[SdkProbe]::Read($payload,@('.'),$Width,$Prior.Body)
    $parts=[SdkProbe]::Read($components,@('.'),$Width,$Prior.Parts)
    if ($Prior -and ($Prior.Body.Digest -cne $body.Digest -or $Prior.Parts.Digest -cne $parts.Digest)) {
        throw 'Payload changed.'
    }
    [pscustomobject]@{Source=$source;Body=$body;Parts=$parts}
}

$baseline=Get-ProbeSnapshot $null
foreach ($round in 1,2) {
    foreach ($mode in 'Full','Metadata') {
        # Metadata is an intentionally weaker comparison for timing only.
        $previous=if ($mode -eq 'Metadata') { $baseline }
        $clock=[Diagnostics.Stopwatch]::StartNew()
        $sample=Get-ProbeSnapshot $previous
        foreach ($part in 'Source','Body','Parts') {
            if ($sample.$part.Digest -cne $baseline.$part.Digest) { throw "Mismatch in $part" }
        }
        $clock.Stop()
        [pscustomobject]@{
            round=$round; mode=$mode; ms=$clock.ElapsedMilliseconds
            source=$sample.Source.Digest; sdk=$sample.Body.Digest; components=$sample.Parts.Digest
        }
    }
}
