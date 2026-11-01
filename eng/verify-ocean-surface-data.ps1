#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuiltProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$surfaceRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$surfaceProduct=[IO.Path]::GetFullPath($BuiltProductDirectory)
$surfaceOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $surfaceOutput){throw 'Choose a new output directory.'}
if(-not $surfaceOutput.StartsWith($surfaceRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture output must be inside this workspace.'}
foreach($surfaceDll in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan')){
    if(-not(Test-Path -LiteralPath (Join-Path $surfaceProduct ($surfaceDll+'.dll')) -PathType Leaf)){throw ('Missing built product: '+$surfaceDll)}
}
[void](New-Item -ItemType Directory -Path $surfaceOutput)
$surfaceEscaped=[Security.SecurityElement]::Escape($surfaceProduct)
$surfaceFixture=[Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'fixtures/OceanSurfaceDataChecks.cs'))
$surfaceProject=@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="$surfaceFixture" /><Reference Include="Engine.Core"><HintPath>$surfaceEscaped/Engine.Core.dll</HintPath></Reference><Reference Include="Engine.Rendering"><HintPath>$surfaceEscaped/Engine.Rendering.dll</HintPath></Reference><Reference Include="Engine.Rendering.Vulkan"><HintPath>$surfaceEscaped/Engine.Rendering.Vulkan.dll</HintPath></Reference></ItemGroup></Project>
"@
$surfaceProjectPath=Join-Path $surfaceOutput 'OceanSurfaceDataChecks.csproj'
[IO.File]::WriteAllText($surfaceProjectPath,$surfaceProject,[Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $surfaceRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $surfaceRoot '.cache/nuget/packages'
& (Join-Path $surfaceRoot '.tools/dotnet/dotnet.exe') build $surfaceProjectPath -c Release -m:1 -p:UseSharedCompilation=false -p:RestoreLockedMode=false -o (Join-Path $surfaceOutput 'products') -v:minimal
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& (Join-Path $surfaceRoot '.tools/dotnet/dotnet.exe') (Join-Path $surfaceOutput 'products/OceanSurfaceDataChecks.dll') (Join-Path $surfaceOutput 'report.json')
exit $LASTEXITCODE
