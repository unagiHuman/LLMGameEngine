#!/bin/sh
set -eu
umask 077
unset CDPATH
here=$(cd -P "$(dirname "$0")" && pwd)
store="$HOME/Library/Application Support/LLMGameEngine/SDK"
downloads=
while [ "$#" -ge 2 ]; do
    case "$1" in
        --root) store=$2 ;;
        --downloads) downloads=$(cd -P "$2" && pwd) ;;
        *) exit 2 ;;
    esac
    shift 2
done
[ "$#" = 0 ] && [ "$(uname -sm)" = "Darwin arm64" ] || { echo 'Requires native arm64 macOS. Use --root DIR and/or --downloads DIR.' >&2; exit 2; }
case "$store" in /*) ;; *) store="$PWD/$store" ;; esac
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true DOTNET_NOLOGO=1 POWERSHELL_TELEMETRY_OPTOUT=1 POWERSHELL_UPDATECHECK=Off
[ "$(shasum -a 256 "$here/distribution.json" | cut -d' ' -f1)" = '__DIST__' ] || { echo 'SDK_DISTRIBUTION_HASH: extract the matching archive again.' >&2; exit 1; }
echo 'User install, no sudo. If missing: Microsoft .NET SDK 10.0.403 (231 MB), PowerShell 7.6.6 from GitHub (71 MB), NuGet shaderc 2.23.0 (21 MB).'
mkdir -p "$store/tools"
store=$(cd -P "$store" && pwd)
tmp=$(mktemp -d "$store/tools/setup.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
fetch() {
    bits=$1 digest=$2 size=$3 url=$4 exe=$5
    base=${url##*/}
    dest="$store/tools/$base.dir"
    if [ ! -d "$dest" ]; then
        echo "$url ($size B)" >&2
        if [ -n "$downloads" ] && [ -f "$downloads/$base" ]; then
            cp "$downloads/$base" "$tmp/archive"
        else
            curl -q --proto '=https' --proto-redir '=https' -fsSL --max-time 420 -o "$tmp/archive" "$url"
        fi
        [ "$(wc -c < "$tmp/archive")" -eq "$size" ] && [ "$(shasum -a "$bits" "$tmp/archive" | cut -d' ' -f1)" = "$digest" ] || exit 1
        mkdir "$tmp/tool"
        tar -xzf "$tmp/archive" -C "$tmp/tool"
        chmod u+x "$tmp/tool/$exe"
        mv "$tmp/tool" "$dest"
    fi
    echo "$dest/$exe"
}
pwsh=$(command -v pwsh || :)
valid_shell() { [ -x "$pwsh" ] && "$pwsh" -NoProfile -NonInteractive -Command 'exit [int]($PSVersionTable.PSVersion -lt [version]"7.5" -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne "Arm64")'; }
if ! valid_shell; then pwsh=$(fetch __PWSH__ pwsh); valid_shell || exit 1; fi
dotnet=$(command -v dotnet || :)
valid_sdk() { [ -x "$dotnet" ] && "$dotnet" --list-sdks | grep -q '^10\.0\.403 ' && DOTNET_CLI_UI_LANGUAGE=en "$dotnet" --info | grep -Eq 'RID: +osx-arm64'; }
if ! valid_sdk; then dotnet=$(fetch __DOTNET__ dotnet); valid_sdk || exit 1; fi
"$pwsh" -NoProfile -NonInteractive -File "$here/install.ps1" -Store "$store" -Dotnet "$dotnet" -Downloads "$downloads" -Expected '__DIST__'
