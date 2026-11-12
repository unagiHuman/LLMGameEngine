#Requires -Version 7
param([Parameter(Mandatory)][string]$Lib,[Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][ValidateSet('baseline','candidate')][string]$Mode)
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'));$out=[IO.Path]::GetFullPath($OutputDirectory);$lib=[IO.Path]::GetFullPath($Lib);$sdk=[IO.Path]::GetFullPath($SdkRoot)
if(Test-Path -LiteralPath $out){throw 'Use a new fixture output directory'};[IO.Directory]::CreateDirectory($out)|Out-Null
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe';$xml=[xml]'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>14.0</LangVersion><RestorePackagesWithLockFile>false</RestorePackagesWithLockFile></PropertyGroup><ItemGroup /></Project>'
$group=$xml.SelectSingleNode('/Project/ItemGroup');foreach($dll in Get-ChildItem -LiteralPath $lib -Filter '*.dll' -File){$r=$xml.CreateElement('Reference');$r.SetAttribute('Include',$dll.BaseName);$h=$xml.CreateElement('HintPath');$h.InnerText=$dll.FullName;[void]$r.AppendChild($h);[void]$group.AppendChild($r)}
[IO.File]::WriteAllText((Join-Path $out 'HintsFixture.csproj'),$xml.OuterXml);Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures/BuildFailureHintCpuChecks.cs') -Destination (Join-Path $out 'Program.cs')
& $dotnet build (Join-Path $out 'HintsFixture.csproj') -c Release --configfile (Join-Path $sdk 'NuGet.Config') -p:NuGetAudit=false -m:1 -o (Join-Path $out 'bin') *> (Join-Path $out 'build.log')
if($LASTEXITCODE -ne 0){throw 'Fixture build failed; see build.log'}
& $dotnet (Join-Path $out 'bin/HintsFixture.dll') $sdk (Join-Path $out 'run') $Mode *> (Join-Path $out 'result.log')
if($LASTEXITCODE -ne 0){throw 'Fixture failed; see result.log'}
$result=Get-Content -LiteralPath (Join-Path $out 'result.log') -Raw|ConvertFrom-Json;if($result.status -cne 'passed'){throw 'Fixture result invalid'}
Write-Output "PASS: $Mode CPU failure and recovery diagnostics; no GPU used."
