#!/bin/bash
# The licenses of everything inside an iPhone app made with the engine, as one text file for the app and its license page.
#   eng/ios/write-notices.sh <new file> ["<title>=<license file>" ...]     (after eng/ios/setup.sh and one restore of the iPhone app)
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"; out="${1:?usage: $0 <new file>}"
[ ! -e "$out" ] || { echo "OUTPUT_EXISTS: $out" >&2; exit 2; }
runtime="$(python3 -I -c 'import json,sys; print(next(d["Microsoft.DotNet.ILCompiler"]["resolved"] for d in json.load(open(sys.argv[1]))["dependencies"].values() if "Microsoft.DotNet.ILCompiler" in d))' "$root/src/Samples.LanternTrail.Ios/packages.ios-arm64-native.lock.json")"
packs="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.nativeaot.ios-arm64/$runtime"
ios="$(ls -d "$root"/.tools/dotnet-ios/packs/Microsoft.iOS.Sdk.net10.0_26.2/*/ | tail -1)"
mvk="$root/.tools/moltenvk-ios-1.4.2/LICENSE"
titles=(
  "The engine (Engine.*) - MIT"
  "Lato, a font inside Engine.Rendering - SIL Open Font License 1.1"
  "three.js r187, area light tables inside Engine.Rendering - MIT"
  "Silk.NET 2.23.0 - MIT"
  "Microsoft.Extensions.DependencyModel 9.0.9 and Microsoft.DotNet.PlatformAbstractions 3.1.6 - MIT"
  ".NET $runtime - MIT"
  ".NET $runtime - software it contains"
  ".NET for iOS - MIT"
  "MoltenVK 1.4.2, with SPIRV-Cross and SPIRV-Tools inside - Apache License 2.0"
  "cereal, inside MoltenVK - BSD 3-Clause")
files=("$root/LICENSE" "$root/src/Engine.Rendering/Fonts/OFL.txt" "$root/src/Engine.Rendering/Ltc/THREE-LICENSE.txt" "$root/third_party/silk.net-2.23.0/LICENSE.md"
  "$root/third_party/microsoft.extensions.dependencymodel-9.0.9/LICENSE.TXT" "$packs/LICENSE.TXT" "$packs/THIRD-PARTY-NOTICES.TXT" "${ios}LICENSE" "$mvk" "$root/eng/ios/licenses/cereal-LICENSE.txt")
for extra in "${@:2}"; do titles+=("${extra%%=*}"); files+=("${extra#*=}"); done
for file in "${files[@]}"; do [ -s "$file" ] || { echo "NOTICE_MISSING: $file" >&2; exit 3; }; done
mkdir -p "$(dirname "$out")"
{
  printf 'THIRD-PARTY SOFTWARE NOTICES\n\nThis app contains the parts below. Their licenses follow the list.\n\n'
  for i in "${!titles[@]}"; do printf '%d. %s\n' $((i + 1)) "${titles[$i]}"; done
  for i in "${!files[@]}"; do printf '\n\n----------------------------------------\n%d. %s\n----------------------------------------\n\n' $((i + 1)) "${titles[$i]}"; tr -d '\r' <"${files[$i]}" | sed $'1s/^\xef\xbb\xbf//'; done
} >"$out.new"
mv "$out.new" "$out"; echo "NOTICES $(wc -c <"$out" | tr -d ' ') bytes, ${#files[@]} parts"
