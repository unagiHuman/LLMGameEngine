#Requires -Version 7.0
param([Parameter(Mandatory)][string]$ToolDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet)
$ErrorActionPreference='Stop';$root=Split-Path $PSScriptRoot -Parent;$out=[IO.Path]::GetFullPath($OutputDirectory);$tool=[IO.Path]::GetFullPath($ToolDirectory)
if(Test-Path -LiteralPath $out){throw 'Choose a new verification directory.'};if(-not $Dotnet){$Dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'}
New-Item -ItemType Directory -Path $out | Out-Null;$fixture=Join-Path $out 'fixture';Copy-Item -Recurse (Join-Path $root 'tests/SdkIterationCookReuse') $fixture
[IO.File]::WriteAllText((Join-Path $fixture 'Directory.Build.props'),'<Project />');[IO.File]::WriteAllText((Join-Path $fixture 'NuGet.Config'),'<configuration><packageSources><clear /></packageSources></configuration>')
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_CLI_HOME=Join-Path $out 'home';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
& $Dotnet restore (Join-Path $fixture 'Fixture.csproj') --locked-mode --configfile (Join-Path $fixture 'NuGet.Config') -p:NuGetAudit=false *> (Join-Path $out 'restore.log');if($LASTEXITCODE-ne 0){throw 'Fixture restore failed; see restore.log'}
& $Dotnet build (Join-Path $fixture 'Fixture.csproj') -c Release --no-restore *> (Join-Path $out 'build.log');if($LASTEXITCODE-ne 0){throw 'Fixture build failed; see build.log'}
& $Dotnet (Join-Path $fixture 'bin/Release/net10.0/Fixture.dll') $tool (Join-Path $out 'cases') *> (Join-Path $out 'test.log');if($LASTEXITCODE-ne 0){throw 'Cook reuse verification failed; see test.log'}
Get-Content -LiteralPath (Join-Path $out 'test.log');Write-Output 'Cook reuse verification passed.'
