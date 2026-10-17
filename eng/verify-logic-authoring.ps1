[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [string]$Dotnet,
    [switch]$BuildRendering
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (-not $IsWindows) { throw 'This verification profile is Windows CoreCLR; other targets are not certified by it.' }
$root = Split-Path -Parent $PSScriptRoot
if (-not $Dotnet) {
    $local = Join-Path $root '.tools/dotnet/dotnet.exe'
    if (Test-Path -LiteralPath $local) { $Dotnet = $local }
    else { $Dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
}
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root ('artifacts/logic-authoring/' + [Guid]::NewGuid().ToString('N'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "OUTPUT_EXISTS: $OutputDirectory" }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
function Invoke-Logged {
    param([string]$Name, [string[]]$Arguments)
    & $Dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $OutputDirectory "$Name.log")
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE; see $OutputDirectory" }
}
Push-Location -LiteralPath $root
try {
    $project = 'tests/LogicAuthoring/LogicAuthoring.Tests.csproj'
    Invoke-Logged 'restore' @('restore', $project, '-r', 'win-x64', '-p:EnableGameDevelopment=true', '--locked-mode')
    $product = Join-Path $OutputDirectory 'product'
    Invoke-Logged 'build' @('build', $project, '--no-restore', '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'false', '-p:EnableGameDevelopment=true', '-o', $product)
    Invoke-Logged 'tests' @((Join-Path $product 'LogicAuthoring.Tests.dll'), '--catalog-output', (Join-Path $OutputDirectory 'catalog.json'))
    if ($BuildRendering) {
        $rendering = 'tests/RenderColorFeatures/RenderColorFeatures.Tests.csproj'
        Invoke-Logged 'rendering-restore' @('restore', $rendering, '-r', 'win-x64', '-p:EnableGameDevelopment=true', '--locked-mode')
        Invoke-Logged 'rendering-build' @('build', $rendering, '--no-restore', '-c', 'Release', '-r', 'win-x64',
            '--self-contained', 'false', '-p:EnableGameDevelopment=true', '-o', (Join-Path $OutputDirectory 'rendering-product'))
        Invoke-Logged 'rendering-tests' @((Join-Path $OutputDirectory 'rendering-product/RenderColorFeatures.Tests.dll'),
            '--output', (Join-Path $OutputDirectory 'rendering-cpu'))
    }
    [ordered]@{
        status = 'passed'
        scope = 'logic-authoring-windows-coreclr'
        renderingCompiled = [bool]$BuildRendering
        renderingCpuExecuted = [bool]$BuildRendering
        gpuExecuted = $false
        nativeAotExecuted = $false
        sdkRegenerated = $false
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
    Write-Output $OutputDirectory
}
finally { Pop-Location }
