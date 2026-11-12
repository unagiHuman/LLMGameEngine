#Requires -Version 7
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'));$sdk=[IO.Path]::GetFullPath($SdkRoot);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $out){throw 'Use a new fixture output directory'};[IO.Directory]::CreateDirectory($out)|Out-Null
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages';$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'
$project=Join-Path $out 'Cases.csproj';[IO.File]::WriteAllText($project,'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType><Nullable>enable</Nullable><TreatWarningsAsErrors>true</TreatWarningsAsErrors><RestorePackagesWithLockFile>false</RestorePackagesWithLockFile></PropertyGroup></Project>')
$cases=@(
 @{name='missing-name';codes=@('CS0103');bad='public class Probe { public static int Run() => UnknownName; }';good='public class Probe { public static int Run() => 0; }'},
 @{name='nullable';codes=@('CS8602');bad='public class Probe { public static int Run(string? x) => x.Length; }';good='public class Probe { public static int Run(string? x) => x?.Length ?? 0; }'},
 @{name='overload';codes=@('CS1501');bad='public class Probe { static int F(int x) => x; public static int Run() => F(1, 2); }';good='public class Probe { static int F(int x) => x; public static int Run() => F(1); }'},
 @{name='newline';codes=@('CS1010','CS1003');bad="public class Probe { public static string Run(string[] a) => string.Join(`"one`ntwo`", a); }";good='public class Probe { public static string Run(string[] a) => string.Join("one\ntwo", a); }'}
)
$results=@();foreach($case in $cases){
 $file=Join-Path $out 'Probe.cs';[IO.File]::WriteAllText($file,$case.bad)
 & $dotnet build $project -c Release --configfile (Join-Path $sdk 'NuGet.Config') -p:NuGetAudit=false -m:1 *> (Join-Path $out ($case.name+'-bad.log'));$bad=$LASTEXITCODE
 $messages=Get-Content -LiteralPath (Join-Path $out ($case.name+'-bad.log')) -Raw;if($bad -eq 0){throw "Expected failure: $($case.name)"};foreach($code in $case.codes){if($messages -notmatch $code){throw "Missing $code in $($case.name)"}}
 [IO.File]::WriteAllText($file,$case.good);& $dotnet build $project -c Release --configfile (Join-Path $sdk 'NuGet.Config') -p:NuGetAudit=false -m:1 *> (Join-Path $out ($case.name+'-good.log'));$good=$LASTEXITCODE;if($good -ne 0){throw "Correction failed: $($case.name)"}
 $results+=@{name=$case.name;codes=$case.codes;badExit=$bad;goodExit=$good}
}
[ordered]@{status='passed';cases=$results}|ConvertTo-Json -Depth 5|Set-Content -Encoding utf8 (Join-Path $out 'result.json');Write-Output 'PASS: missing name, nullable, overload and newline compiler failures remain rejected and corrected examples build.'
