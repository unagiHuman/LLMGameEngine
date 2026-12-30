#!/bin/sh
# Private second half, called in a clean environment. Only verified downloads
# get their final names. A missing SDK must not suppress the native probes.
set -eu
here=$1
material=$2
reuse=$3
exec 2>>logs/bootstrap.log
date +%s > started
df -k . > logs/disk-before.log
if [ "$(uname -sm)" != 'Darwin arm64' ]; then
    echo '{"stages":{"host":{"status":"failed","reason":"Requires native Darwin arm64"},"probe":{"status":"skipped","reason":"Unsupported host"}}}' > result.json
    exit 2
fi
echo '{"stages":{"bootstrap":{"status":"failed","reason":"Interrupted, see logs/bootstrap.log"}}}' > result.json
list="$here/downloads.txt"
if [ "${4:-}" = core ]; then
    grep -Ev 'ilcompiler|nativeaot' "$list" > downloads.txt
    list="$PWD/downloads.txt"
fi
while read -r bits hash bytes url; do
    name=${url##*/}
    echo "Checking $name"
    echo "$name" >&2
    # A reused file passes the same size and digest check as a fresh one.
    if [ -n "$reuse" ] && [ -f "$reuse/$name" ]; then
        cp "$reuse/$name" downloads/partial
        fetched=reused
    else
        fetched=downloaded
        rm -f downloads/partial
    fi
    if { [ "$fetched" = reused ] || curl -q --proto '=https' --proto-redir '=https' -fsSL --retry 1 --connect-timeout 15 --max-time 420 -o downloads/partial "$url"; } &&
        [ "$(wc -c < downloads/partial)" -eq "$bytes" ] &&
        [ "$(shasum -a "$bits" downloads/partial | cut -d ' ' -f1)" = "$hash" ]; then
        mv downloads/partial "downloads/$name"
        echo "$name verified ($fetched)" >> logs/downloads.log
    else
        echo "$name failed" >> logs/downloads.log
    fi
done < "$list"

if tar -xzf downloads/powershell-7.6.6-osx-arm64.tar.gz -C powershell &&
    chmod u+x powershell/pwsh && powershell/pwsh -NoProfile -NonInteractive -Command 'exit [int]($PSVersionTable.PSVersion.ToString() -ne "7.6.6")'; then
    if [ "${4:-}" = core ]; then
        exec powershell/pwsh -NoProfile -NonInteractive -File "$here/../core/run.ps1" -Material "$material" -Revision "$5"
    fi
    exec powershell/pwsh -NoProfile -NonInteractive -File "$here/run.ps1" -Material "$material"
fi

# Even without the driver, preserve checks that only require Apple tools.
mkdir native
for lib in libnode libshaderc_shared; do
    case "$lib" in
        libnode) set -- downloads/microsoft.javascript.libnode.*.nupkg ;;
        *) set -- downloads/silk.net.shaderc.native.*.nupkg ;;
    esac
    unzip -p "$1" "runtimes/osx-arm64/native/$lib.dylib" > "native/$lib.dylib" || :
done
tar -xOf downloads/MoltenVK-macos.tar MoltenVK/MoltenVK/dynamic/dylib/macOS/libMoltenVK.dylib > native/libMoltenVK.dylib || :
dep=skipped
gpu=skipped
if xcode-select -p >/dev/null; then
    dep=failed
    if otool -L native/*.dylib > logs/dependencies.log && [ -s native/libnode.dylib ] &&
        [ -s native/libshaderc_shared.dylib ] && [ -s native/libMoltenVK.dylib ]; then dep=passed; fi
    if xcrun clang "$here/devices.c" -o devices && [ -s native/libMoltenVK.dylib ]; then
        gpu=failed
        ./devices "$PWD/native/libMoltenVK.dylib" > logs/devices.log && gpu=passed
    fi
fi
du -sk . > logs/disk-after.log
cat > result.json <<EOF
{"host":"$(sw_vers -productVersion) arm64","chip":"$(sysctl -n machdep.cpu.brand_string)",
"elapsedSeconds":$(($(date +%s) - $(cat started))),"downloads":"logs/downloads.log","disk":"logs/disk-after.log","stages":{
"powershell":{"status":"failed","reason":"See logs/bootstrap.log"},
"dependencies":{"status":"$dep","log":"logs/dependencies.log","reason":"Requires otool and three dylibs"},
"gpu":{"status":"$gpu","log":"logs/devices.log","reason":"Requires clang and MoltenVK, see logs/bootstrap.log"},
"restoreDevPublishAndSigning":{"status":"skipped","reason":"PowerShell 7.6.6 unavailable"}}}
EOF
exit 1
