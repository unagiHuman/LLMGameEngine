#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuiltProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$oceanComponentRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$oceanComponentProduct=[IO.Path]::GetFullPath($BuiltProductDirectory,$oceanComponentRoot)
$oceanComponentOutput=[IO.Path]::GetFullPath($OutputDirectory,$oceanComponentRoot)
if(Test-Path -LiteralPath $oceanComponentOutput){throw 'Choose a new output directory.'}
if(-not $oceanComponentOutput.StartsWith($oceanComponentRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture output must be inside this workspace.'}
foreach($oceanComponentDll in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan')){
    if(-not(Test-Path -LiteralPath (Join-Path $oceanComponentProduct ($oceanComponentDll+'.dll')) -PathType Leaf)){throw ('Missing built product: '+$oceanComponentDll)}
}
[void](New-Item -ItemType Directory -Path $oceanComponentOutput)
$oceanComponentEscaped=[Security.SecurityElement]::Escape($oceanComponentProduct)
$oceanComponentFixture=[Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'fixtures/OceanShaderComponentChecks.cs'))
$oceanComponentProject=@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="$oceanComponentFixture" /><Reference Include="Engine.Core"><HintPath>$oceanComponentEscaped/Engine.Core.dll</HintPath></Reference><Reference Include="Engine.Rendering"><HintPath>$oceanComponentEscaped/Engine.Rendering.dll</HintPath></Reference><Reference Include="Engine.Rendering.Vulkan"><HintPath>$oceanComponentEscaped/Engine.Rendering.Vulkan.dll</HintPath></Reference></ItemGroup></Project>
"@
$oceanComponentProjectPath=Join-Path $oceanComponentOutput 'OceanShaderComponentChecks.csproj'
[IO.File]::WriteAllText($oceanComponentProjectPath,$oceanComponentProject,[Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $oceanComponentRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $oceanComponentRoot '.cache/nuget/packages'
& (Join-Path $oceanComponentRoot '.tools/dotnet/dotnet.exe') build $oceanComponentProjectPath -c Release -m:1 -p:UseSharedCompilation=false -p:RestoreLockedMode=false -o (Join-Path $oceanComponentOutput 'products') -v:minimal 2>&1 | Tee-Object -FilePath (Join-Path $oceanComponentOutput 'build.log')
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& (Join-Path $oceanComponentRoot '.tools/dotnet/dotnet.exe') (Join-Path $oceanComponentOutput 'products/OceanShaderComponentChecks.dll') (Join-Path $oceanComponentOutput 'report.json') 2>&1 | Tee-Object -FilePath (Join-Path $oceanComponentOutput 'run.log')
exit $LASTEXITCODE
