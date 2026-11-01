#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $taskRoot)
$taskProduct = [IO.Path]::GetFullPath($BuiltProductDirectory, $taskRoot)
$taskRendering = Join-Path $taskProduct 'Engine.Rendering.dll'
$taskCore = Join-Path $taskProduct 'Engine.Core.dll'
$taskSource = Join-Path $PSScriptRoot 'fixtures/ShaderComponentChecks.cs'
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) {
    throw 'Use a new output directory inside this checkout.'
}
foreach ($taskPath in @($taskRendering, $taskCore, $taskSource, $taskDotnet)) {
    if (-not (Test-Path -LiteralPath $taskPath -PathType Leaf)) { throw ('Missing fixed input: ' + $taskPath) }
}
[IO.Directory]::CreateDirectory($taskOutput) | Out-Null
$taskProject = Join-Path $taskOutput 'fixture.csproj'
$taskSourceXml = [Security.SecurityElement]::Escape($taskSource)
$taskRenderingXml = [Security.SecurityElement]::Escape($taskRendering)
$taskCoreXml = [Security.SecurityElement]::Escape($taskCore)
$taskXml = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault></PropertyGroup>
  <ItemGroup><Compile Include="$taskSourceXml" /><Reference Include="Engine.Rendering"><HintPath>$taskRenderingXml</HintPath></Reference><Reference Include="Engine.Core"><HintPath>$taskCoreXml</HintPath></Reference></ItemGroup>
</Project>
"@
[IO.File]::WriteAllText($taskProject, $taskXml, [Text.UTF8Encoding]::new($false))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO = '1'
& $taskDotnet build $taskProject -c Release -m:1 -p:NuGetAudit=false -p:UseSharedCompilation=false -p:RestoreLockedMode=false -v:minimal 2>&1 | Tee-Object -FilePath (Join-Path $taskOutput 'build.log')
if ($LASTEXITCODE -ne 0) { throw 'Component fixture Build failed.' }
$taskFixture = Join-Path $taskOutput 'bin/Release/net10.0/fixture.dll'
& $taskDotnet $taskFixture (Join-Path $taskOutput 'result') 2>&1 | Tee-Object -FilePath (Join-Path $taskOutput 'run.log')
if ($LASTEXITCODE -ne 0) { throw 'Component checks failed.' }
