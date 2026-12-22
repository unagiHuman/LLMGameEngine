#!/bin/bash
# Publish one C# project with NativeAOT on this Mac.
#   eng/mac/publish-native.sh <project.csproj> <output folder> [--rid osx-arm64] [--update-lock]
# NativeAOT adds the ILCompiler packages, so it cannot share packages.osx-arm64.lock.json with the normal build.
# Every project of the closure uses packages.<rid>-native.lock.json beside it instead. The name is passed here, not
# chosen in Directory.Build.targets: the Windows build caches accept only the fixed lock conditions in that file.
# Restore is locked; --update-lock writes the lock files, only for an intended dependency change or a new project.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
rid=osx-arm64; locked=true; project=""; out=""
while [ $# -gt 0 ]; do
  case "$1" in
    --rid) rid="${2:?--rid needs a value}"; shift 2 ;;
    --update-lock) locked=false; shift ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) if [ -z "$project" ]; then project="$1"; elif [ -z "$out" ]; then out="$1"; else echo "too many arguments: $1" >&2; exit 2; fi; shift ;;
  esac
done
[ -n "$project" ] && [ -n "$out" ] || { echo "usage: $0 <project.csproj> <output folder> [--rid osx-arm64] [--update-lock]" >&2; exit 2; }
# Other runtime identifiers need their own link settings; refuse instead of failing late in the linker.
[ "$rid" = osx-arm64 ] || { echo "NATIVE_RID_UNSUPPORTED: $rid (only osx-arm64 has been verified)" >&2; exit 2; }
[ -f "$project" ] || { echo "no such project: $project" >&2; exit 2; }
lock="$(dirname "$project")/packages.$rid-native.lock.json"
# NuGet creates a missing lock even in locked mode, so a new project must be asked for by name.
[ "$locked" = false ] || [ -f "$lock" ] || { echo "NATIVE_LOCK_MISSING: $lock (run once with --update-lock and review the new files)" >&2; exit 3; }
command -v dotnet >/dev/null || . "$root/.tools/mac-env.sh"
mkdir -p "$out"; out="$(cd "$out" && pwd)"
restore=(-p:RestoreLockedMode=$locked)
[ "$locked" = true ] || restore+=(-p:RestoreForceEvaluate=true)
dotnet publish "$project" -c Release -r "$rid" -p:PublishAot=true "-p:NuGetLockFilePath=packages.$rid-native.lock.json" \
  "${restore[@]}" --artifacts-path "$out/build" -o "$out/publish" -nologo -v q
echo "$out/publish"
