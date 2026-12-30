#!/bin/sh
# A fresh directory is the isolation boundary. Never source a shell profile.
set -eu
if [ "$#" != 2 ] || [ "$1" != --out ] || [ -z "$2" ]; then
    echo 'usage: /bin/sh eng/mac/probe-js-app.sh --out <new directory>' >&2
    exit 2
fi
PATH=/usr/bin:/bin:/usr/sbin:/sbin
export PATH
unset CDPATH
umask 077
here=$(cd -P "$(dirname "$0")/probe" && pwd)
case "$2" in /*) dest=$2 ;; *) dest=$PWD/$2 ;; esac
parent=$(cd -P "$(dirname "$dest")" && pwd)
out=$parent/$(basename "$dest")
case "$out" in
    "$(cd "$here/../../.." && pwd)"/*) echo 'Choose a destination outside this checkout.' >&2; exit 2 ;;
    *[\;\,\:\%\*\?\[\]]*|*'
'*) echo 'Choose a simple path (spaces and Japanese are OK).' >&2; exit 2 ;;
esac
mkdir "$out" || exit 2
cd "$out"
mkdir home tmp logs downloads powershell dotnet
echo "Results: $out/result.json"
exec /usr/bin/env -i PATH="$out/dotnet:$PATH" HOME="$out/home" CFFIXED_USER_HOME="$out/home" \
    TMPDIR="$out/tmp/" XDG_CACHE_HOME="$out/home/cache" XDG_CONFIG_HOME="$out/home/config" \
    XDG_DATA_HOME="$out/home/data" DOTNET_CLI_HOME="$out/home" DOTNET_ROOT="$out/dotnet" \
    DOTNET_BUNDLE_EXTRACT_BASE_DIR="$out/tmp/bundle" DOTNET_MULTILEVEL_LOOKUP=0 \
    NUGET_PACKAGES="$out/home/packages" NUGET_HTTP_CACHE_PATH="$out/home/http" \
    NUGET_PLUGINS_CACHE_PATH="$out/home/plugins" NUGET_SCRATCH="$out/tmp/nuget" \
    CLANG_MODULE_CACHE_PATH="$out/tmp/clang" DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
    DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 POWERSHELL_TELEMETRY_OPTOUT=1 \
    POWERSHELL_UPDATECHECK=Off LANG=en_US.UTF-8 /bin/sh "$here/bootstrap.sh" "$here"
