#!/bin/sh
# A fresh directory is the isolation boundary. Never source a shell profile.
set -eu
usage() {
    echo 'usage: /bin/sh eng/mac/verify-core.sh --out <new directory> --material <material-default cooked on a Mac> [--downloads <downloads of an earlier run>] [--ios-parts <folder of eng/ios/module/build-player.sh>] [--fresh-install]' >&2
    exit 2
}
dest= material= downloads= ios=
fresh=0
while [ "$#" -gt 0 ]; do
    if [ "$1" = --fresh-install ]; then fresh=1; shift; continue; fi
    [ "$#" -ge 2 ] && [ -n "$2" ] || usage
    case "$1" in
        --out) dest=$2 ;;
        --material) material=$2 ;;
        --downloads) downloads=$2 ;;
        --ios-parts) ios=$2 ;;
        *) usage ;;
    esac
    shift 2
done
if [ "$#" != 0 ] || [ -z "$dest" ] || [ ! -f "$material/package.json" ]; then usage; fi
PATH=/usr/bin:/bin:/usr/sbin:/sbin
export PATH
unset CDPATH
umask 077
here=$(cd -P "$(dirname "$0")/probe" && pwd)
material=$(cd -P "$material" && pwd)
if [ -n "$downloads" ]; then downloads=$(cd -P "$downloads" && pwd); fi
if [ -n "$ios" ]; then ios=$(cd -P "$ios" && pwd); fi
case "$dest" in /*) ;; *) dest=$PWD/$dest ;; esac
parent=$(cd -P "$(dirname "$dest")" && pwd)
out=$parent/$(basename "$dest")
case "$out" in
    "$(cd "$here/../../.." && pwd)"/*) echo 'Choose a destination outside this checkout.' >&2; exit 2 ;;
    *[\;\,\:\%\*\?\[\]]*|*'
'*) echo 'Choose a simple path (spaces and Japanese are OK).' >&2; exit 2 ;;
esac
echo 'Mac SDK and local .app: allow 12 GB free and about 10 minutes. Up to 527 MB without --downloads, plus 323 MB for --fresh-install.'
df -k "$parent"
repo=$(cd -P "$here/../../.." && pwd)
checkout() { git -c 'safe.directory=*' -C "$repo" "$@"; }
revision=$(checkout rev-parse --verify HEAD)
[ -z "$(checkout rev-parse --show-prefix)" ] || { echo 'SDK_CHECKOUT: expected checkout root.' >&2; exit 2; }
# A partial clone can have a successful HEAD lookup and an incomplete checkout.
# Check the index as well as the files, including sparse/assume-unchanged entries.
changes=$(checkout status --porcelain=v1 --untracked-files=all --ignore-submodules=none)
flags=$(checkout ls-files -v)
if [ -n "$changes" ] || printf '%s\n' "$flags" | grep -q '^[a-zS] '; then
    echo 'SDK_CHECKOUT: use a complete, clean checkout (including staged and untracked files).' >&2
    printf '%s\n' "$changes" >&2
    printf '%s\n' "$flags" | grep '^[a-zS] ' >&2 || :
    exit 2
fi
mkdir "$out" || exit 2
cd "$out"
mkdir home tmp logs downloads powershell dotnet
echo "Results: $out/result.json"
exec /usr/bin/env -i ENGINE_TEST_FRESH="$fresh" PATH="$out/dotnet:$PATH" HOME="$out/home" CFFIXED_USER_HOME="$out/home" \
    TMPDIR="$out/tmp/" XDG_CACHE_HOME="$out/home/cache" XDG_CONFIG_HOME="$out/home/config" \
    XDG_DATA_HOME="$out/home/data" DOTNET_CLI_HOME="$out/home" DOTNET_ROOT="$out/dotnet" \
    DOTNET_BUNDLE_EXTRACT_BASE_DIR="$out/tmp/bundle" DOTNET_MULTILEVEL_LOOKUP=0 \
    NUGET_PACKAGES="$out/home/packages" NUGET_HTTP_CACHE_PATH="$out/home/http" \
    NUGET_PLUGINS_CACHE_PATH="$out/home/plugins" NUGET_SCRATCH="$out/tmp/nuget" \
    CLANG_MODULE_CACHE_PATH="$out/tmp/clang" DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
    DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 POWERSHELL_TELEMETRY_OPTOUT=1 \
    POWERSHELL_UPDATECHECK=Off LANG=en_US.UTF-8 /bin/sh "$here/bootstrap.sh" "$here" "$material" "$downloads" core "$revision" "$ios"
