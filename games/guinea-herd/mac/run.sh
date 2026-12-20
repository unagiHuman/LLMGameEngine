#!/bin/bash
# Runs the built game; arguments go to the game (none: play in a window).
cd "$(dirname "$0")"; R=$(cd ../../../.. && pwd)
export DOTNET_ROOT=$R/.tools/dotnet PATH=$R/.tools/dotnet:$PATH
exec dotnet bin/Release/net10.0/osx-arm64/GuineaHerd.dll "$@"
