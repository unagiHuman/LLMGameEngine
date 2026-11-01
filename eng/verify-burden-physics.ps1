#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject=Join-Path $taskRoot 'tests/PhysicsAuthoring/PhysicsAuthoring.csproj'
& $taskDotnet restore $taskProject -r win-x64 -p:PublishAot=true --locked-mode *> (Join-Path $taskOutput 'restore.log')
if($LASTEXITCODE){throw 'Restore failed'}
& $taskDotnet build $taskProject -c Release -r win-x64 -p:PublishAot=true --no-restore *> (Join-Path $taskOutput 'build.log')
if($LASTEXITCODE){Get-Content (Join-Path $taskOutput 'build.log') -Tail 20;throw 'Build failed'}
& $taskDotnet (Join-Path $taskRoot 'tests/PhysicsAuthoring/bin/Release/net10.0/win-x64/PhysicsAuthoring.dll') *> (Join-Path $taskOutput 'checks.log')
if($LASTEXITCODE){Get-Content (Join-Path $taskOutput 'checks.log');throw 'Checks failed'}
Get-Content (Join-Path $taskOutput 'checks.log')
