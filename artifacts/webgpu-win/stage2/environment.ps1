$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../..").Path
Set-Location -LiteralPath $root
$env:EM_CACHE="$root\.cache\emscripten"
$env:DOTNET_CLI_HOME="$root\.cache\dotnet-home"
$env:NUGET_PACKAGES="$root\.cache\nuget\packages"
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
$env:DOTNET_NOLOGO='1'
$env:NUGET_CERT_REVOCATION_MODE='offline'
$env:PYTHONDONTWRITEBYTECODE='1'
$env:TEMP=$env:TMP="$PSScriptRoot\t"
$env:LOCALAPPDATA="$PSScriptRoot\t\local"
$env:APPDATA="$PSScriptRoot\t\roaming"
$env:GIT_CONFIG_COUNT='1'
$env:GIT_CONFIG_KEY_0='safe.directory'
$env:GIT_CONFIG_VALUE_0='*'
New-Item -ItemType Directory -Force -Path $env:TEMP,$env:LOCALAPPDATA,$env:APPDATA | Out-Null
. "$root/eng/private/webgpu-environment.ps1"
$dn=Find-WebGpuTool $root '.tools/dotnet/dotnet.exe'
$env:PATH=(Split-Path $dn)+';'+$env:PATH
$win="$PSScriptRoot/out/win-x64/Boids/bin/Release/net10.0/win-x64/Boids.dll"
