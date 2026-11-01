#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$componentInspectionRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$componentInspectionProduct = [IO.Path]::GetFullPath($BuiltProductDirectory, $componentInspectionRoot)
$componentInspectionOutput = [IO.Path]::GetFullPath($OutputDirectory, $componentInspectionRoot)
if ((Test-Path -LiteralPath $componentInspectionOutput) -or -not $componentInspectionOutput.StartsWith($componentInspectionRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use a new output directory inside this checkout.'
}
$componentInspectionSource = Join-Path $PSScriptRoot 'fixtures/ShaderComponentInspectionChecks.cs'
$componentInspectionDotnet = Join-Path $componentInspectionRoot '.tools/dotnet/dotnet.exe'
foreach ($componentInspectionInput in @($componentInspectionSource, $componentInspectionDotnet)) {
    if (-not (Test-Path -LiteralPath $componentInspectionInput -PathType Leaf)) { throw ('Missing fixed input: ' + $componentInspectionInput) }
}
foreach ($componentInspectionAssembly in @('Engine.Core', 'Engine.Rendering', 'Engine.Rendering.Vulkan')) {
    if (-not (Test-Path -LiteralPath (Join-Path $componentInspectionProduct ($componentInspectionAssembly + '.dll')) -PathType Leaf)) { throw ('Missing built product: ' + $componentInspectionAssembly) }
}
[IO.Directory]::CreateDirectory($componentInspectionOutput) | Out-Null
$componentInspectionSourceXml = [Security.SecurityElement]::Escape($componentInspectionSource)
$componentInspectionProductXml = [Security.SecurityElement]::Escape($componentInspectionProduct)
$componentInspectionProject = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault></PropertyGroup>
  <ItemGroup><Compile Include="$componentInspectionSourceXml" /><Reference Include="Engine.Core"><HintPath>$componentInspectionProductXml/Engine.Core.dll</HintPath></Reference><Reference Include="Engine.Rendering"><HintPath>$componentInspectionProductXml/Engine.Rendering.dll</HintPath></Reference><Reference Include="Engine.Rendering.Vulkan"><HintPath>$componentInspectionProductXml/Engine.Rendering.Vulkan.dll</HintPath></Reference></ItemGroup>
</Project>
"@
$componentInspectionProjectPath = Join-Path $componentInspectionOutput 'ShaderComponentInspectionChecks.csproj'
[IO.File]::WriteAllText($componentInspectionProjectPath, $componentInspectionProject, [Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $componentInspectionRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $componentInspectionRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO = '1'
& $componentInspectionDotnet build $componentInspectionProjectPath -c Release -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false -p:RestoreLockedMode=false -o (Join-Path $componentInspectionOutput 'products') -v:minimal 2>&1 | Tee-Object -FilePath (Join-Path $componentInspectionOutput 'build.log')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $componentInspectionDotnet (Join-Path $componentInspectionOutput 'products/ShaderComponentInspectionChecks.dll') (Join-Path $componentInspectionOutput 'report.json') $componentInspectionRoot 2>&1 | Tee-Object -FilePath (Join-Path $componentInspectionOutput 'run.log')
exit $LASTEXITCODE
