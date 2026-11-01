#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuiltProductDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$oceanResourceRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$oceanResourceProduct=[IO.Path]::GetFullPath($BuiltProductDirectory,$oceanResourceRoot)
$oceanResourceOutput=[IO.Path]::GetFullPath($OutputDirectory,$oceanResourceRoot)
if(Test-Path -LiteralPath $oceanResourceOutput){throw 'Choose a new output directory.'}
if(-not $oceanResourceOutput.StartsWith($oceanResourceRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture output must be inside this workspace.'}
foreach($oceanResourceDll in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan')){
    if(-not(Test-Path -LiteralPath (Join-Path $oceanResourceProduct ($oceanResourceDll+'.dll')) -PathType Leaf)){throw ('Missing built product: '+$oceanResourceDll)}
}
[void](New-Item -ItemType Directory -Path $oceanResourceOutput)
$oceanResourceEscaped=[Security.SecurityElement]::Escape($oceanResourceProduct)
$oceanResourceFixture=[Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'fixtures/OceanResourceShaderComponentChecks.cs'))
$oceanResourceProject=@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="$oceanResourceFixture" /><Reference Include="Engine.Core"><HintPath>$oceanResourceEscaped/Engine.Core.dll</HintPath></Reference><Reference Include="Engine.Rendering"><HintPath>$oceanResourceEscaped/Engine.Rendering.dll</HintPath></Reference><Reference Include="Engine.Rendering.Vulkan"><HintPath>$oceanResourceEscaped/Engine.Rendering.Vulkan.dll</HintPath></Reference></ItemGroup></Project>
"@
$oceanResourceProjectPath=Join-Path $oceanResourceOutput 'OceanResourceShaderComponentChecks.csproj'
[IO.File]::WriteAllText($oceanResourceProjectPath,$oceanResourceProject,[Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $oceanResourceRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $oceanResourceRoot '.cache/nuget/packages'
& (Join-Path $oceanResourceRoot '.tools/dotnet/dotnet.exe') build $oceanResourceProjectPath -c Release -m:1 -p:UseSharedCompilation=false -p:RestoreLockedMode=false -o (Join-Path $oceanResourceOutput 'products') -v:minimal 2>&1 | Tee-Object -FilePath (Join-Path $oceanResourceOutput 'build.log')
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& (Join-Path $oceanResourceRoot '.tools/dotnet/dotnet.exe') (Join-Path $oceanResourceOutput 'products/OceanResourceShaderComponentChecks.dll') (Join-Path $oceanResourceOutput 'report.json') 2>&1 | Tee-Object -FilePath (Join-Path $oceanResourceOutput 'run.log')
exit $LASTEXITCODE
