#Requires -Version 7
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'));$sdk=[IO.Path]::GetFullPath($SdkRoot);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $out){throw 'Use a new fixture output directory'};[IO.Directory]::CreateDirectory($out)|Out-Null
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe';$xml=[xml]'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType><RestorePackagesWithLockFile>false</RestorePackagesWithLockFile></PropertyGroup><ItemGroup><Reference Include="Engine.Rendering"><HintPath /></Reference></ItemGroup></Project>';$xml.Project.ItemGroup.Reference.HintPath=Join-Path $sdk 'lib/browser-surface/coreclr/Engine.Rendering.dll'
$project=Join-Path $out 'LoggerProbe.csproj';[IO.File]::WriteAllText($project,$xml.OuterXml);$code=Join-Path $out 'Probe.cs';[IO.File]::WriteAllText($code,"using Engine.Rendering;`npublic static class Probe { public static string Read(ShaderBuildResult r) => r.Source; public static object Static() => ShaderBuildResult.GeneratedSourc; }`n")
$log=Join-Path $out 'compiler-errors.log';$arguments=@('build',$project,'-c','Release','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','-m:1',('-flp:logfile='+$log+';errorsonly;encoding=UTF-8;verbosity=quiet'))
& $dotnet @arguments *> (Join-Path $out 'bad-build.log');$bad=$LASTEXITCODE
if($bad -eq 0 -or -not(Test-Path -LiteralPath $log)){throw 'Expected a nonzero compiler result and error logger output'}
$messages=Get-Content -LiteralPath $log -Raw;if($messages -notmatch 'CS1061' -or $messages -notmatch 'CS0117'){throw 'Error logger lost compiler codes'}
. (Join-Path $PSScriptRoot 'binary-sdk/build-failure-hints.ps1');Write-SdkCompilerHints $sdk $log *> (Join-Path $out 'hints.log')
$hints=Get-Content -LiteralPath (Join-Path $out 'hints.log') -Raw;if($hints -notmatch 'GAME_BUILD_API_HINT' -or $hints -notmatch 'ShaderBuildResult.GeneratedSource'){throw 'Indexed candidate missing'}
[IO.File]::WriteAllText($code,"using Engine.Rendering;`npublic static class Probe { public static string Read(ShaderBuildResult r) => r.GeneratedSource; public static string Static(ShaderBuildResult r) => r.GeneratedSource; }`n")
& $dotnet @arguments *> (Join-Path $out 'good-build.log');$good=$LASTEXITCODE;if($good -ne 0){throw 'Corrected compiler input did not build'}
if((Get-Content -LiteralPath (Join-Path $out 'good-build.log') -Raw) -match 'GAME_BUILD_API_HINT'){throw 'Hint on successful build'}
[ordered]@{status='passed';badExit=$bad;goodExit=$good;codes=@('CS1061','CS0117');existingMember='Engine.Rendering.ShaderBuildResult.GeneratedSource';successHintAbsent=$true}|ConvertTo-Json|Set-Content -Encoding utf8 (Join-Path $out 'result.json')
Write-Output 'PASS: file logger preserves real compiler failures, indexed candidate and successful correction.'
