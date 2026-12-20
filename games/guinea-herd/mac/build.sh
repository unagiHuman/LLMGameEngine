#!/bin/bash
# Builds the game on this Mac (Release, CoreCLR).
cd "$(dirname "$0")"; R=$(cd ../../../.. && pwd)
export DOTNET_ROOT=$R/.tools/dotnet PATH=$R/.tools/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$HOME/.nuget/packages
exec dotnet build GuineaHerd.csproj -c Release -v q -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false
