#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$EngineRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$ShaderDirectory,
    [string]$FixtureSourcePath = (Join-Path $PSScriptRoot 'fixtures/WaterFoamCompositingChecks.cs'),
    [switch]$CpuOnly,
    [switch]$BaselineDefault
)
$ErrorActionPreference = 'Stop'
$foamWorkspace = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$foamRoot = [IO.Path]::GetFullPath($EngineRoot, $foamWorkspace)
$foamProduct = [IO.Path]::GetFullPath($ProductDirectory, $foamWorkspace)
$foamOutput = [IO.Path]::GetFullPath($OutputDirectory, $foamWorkspace)
$foamSource = [IO.Path]::GetFullPath($FixtureSourcePath, $foamWorkspace)
if ((Test-Path -LiteralPath $foamOutput) -or -not $foamOutput.StartsWith($foamWorkspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Choose a new output directory inside this workspace.' }
if ($BaselineDefault -and -not $CpuOnly) { throw 'BaselineDefault requires CpuOnly.' }
if (-not (Test-Path -LiteralPath $foamSource -PathType Leaf)) { throw 'Fixture source is missing.' }
foreach ($foamName in @('Engine.Core.dll', 'Engine.Rendering.dll', 'Engine.Rendering.Vulkan.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $foamProduct $foamName) -PathType Leaf)) { throw ('Missing selected product: ' + $foamName) }
}
if (-not $CpuOnly) {
    if ([string]::IsNullOrWhiteSpace($ShaderDirectory)) { throw 'ShaderDirectory is required for GPU verification.' }
    $foamShaders = [IO.Path]::GetFullPath($ShaderDirectory, $foamWorkspace)
    foreach ($foamName in @('forward.vert.spv', 'hdr.frag.spv', 'shadow.vert.spv', 'ui.vert.spv', 'ui.frag.spv', 'forward.frag.spv.reflection.json', 'effects.comp.spv', 'finite-validation.comp.spv')) {
        if (-not (Test-Path -LiteralPath (Join-Path $foamShaders $foamName) -PathType Leaf)) { throw ('Missing fixed shader: ' + $foamName) }
    }
}
[void](New-Item -ItemType Directory -Path $foamOutput)
$foamEscapedProduct = [Security.SecurityElement]::Escape($foamProduct)
$foamEscapedSource = [Security.SecurityElement]::Escape($foamSource)
$foamProject = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors><EnableDefaultCompileItems>false</EnableDefaultCompileItems><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="$foamEscapedSource"/><Reference Include="Engine.Core"><HintPath>$foamEscapedProduct/Engine.Core.dll</HintPath></Reference><Reference Include="Engine.Rendering"><HintPath>$foamEscapedProduct/Engine.Rendering.dll</HintPath></Reference><Reference Include="Engine.Rendering.Vulkan"><HintPath>$foamEscapedProduct/Engine.Rendering.Vulkan.dll</HintPath></Reference></ItemGroup></Project>
"@
$foamProjectPath = Join-Path $foamOutput 'WaterFoamCompositingChecks.csproj'
[IO.File]::WriteAllText($foamProjectPath, $foamProject, [Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $foamWorkspace '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $foamWorkspace '.cache/nuget/packages'
$foamDotnet = Join-Path $foamWorkspace '.tools/dotnet/dotnet.exe'
$foamBuilt = Join-Path $foamOutput 'products'
& $foamDotnet build $foamProjectPath -c Release -m:1 -p:UseSharedCompilation=false -p:RestoreLockedMode=false -o $foamBuilt -v:minimal 2>&1 | Tee-Object -FilePath (Join-Path $foamOutput 'build.log')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
# Preserve the caller's selected runtime closure; never rebuild or select a different engine.
$foamProductFiles = @(Get-ChildItem -LiteralPath $foamProduct -File -Filter '*.dll')
$foamProductReceipt = foreach ($foamFile in $foamProductFiles) {
    Copy-Item -LiteralPath $foamFile.FullName -Destination (Join-Path $foamBuilt $foamFile.Name) -Force
    [ordered]@{ file = $foamFile.Name; sha256 = (Get-FileHash -LiteralPath $foamFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant(); bytes = $foamFile.Length }
}
[IO.File]::WriteAllText((Join-Path $foamOutput 'selected-products.json'), ($foamProductReceipt | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
$foamArgs = @('--engine-root', $foamRoot, '--output', (Join-Path $foamOutput 'runtime'))
if ($CpuOnly) { $foamArgs += '--cpu-only' } else { $foamArgs += @('--shaders', $foamShaders) }
if ($BaselineDefault) { $foamArgs += '--baseline-default' }
& $foamDotnet (Join-Path $foamBuilt 'WaterFoamCompositingChecks.dll') @foamArgs 2>&1 | Tee-Object -FilePath (Join-Path $foamOutput 'run.log')
exit $LASTEXITCODE
