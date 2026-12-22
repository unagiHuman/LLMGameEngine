#!/bin/bash
# What Apple and the licenses ask of the finished app: every program that uses a listed function has a privacy manifest with
# its category, and the notices are inside.   check-app.sh <App.app>
set -euo pipefail
app="${1:?usage: $0 <App.app>}"; bad=0
fail() { echo "$1" >&2; bad=1; }
[ -s "$app/THIRD-PARTY-NOTICES.txt" ] || fail "IOS_NOTICES_MISSING: THIRD-PARTY-NOTICES.txt is not in the app"
one() { # <program> <its bundle>
  local program="$(basename "$1")" bundle="$(basename "$2")" manifest="$2/PrivacyInfo.xcprivacy" used; used="$(nm -u "$1" 2>/dev/null || true)"
  need() { # <category> <functions>
    grep -qE "^ *_($2)(\\\$.*)?\$" <<<"$used" || return 0
    [ -f "$manifest" ] && plutil -convert json -o - "$manifest" | grep -q "NSPrivacyAccessedAPICategory$1\"" || fail "IOS_PRIVACY_$1: $program uses it, $bundle/PrivacyInfo.xcprivacy does not say why"
  }
  need FileTimestamp 'f?stat|lstat|fstatat|getattrlist|getattrlistbulk|fgetattrlist|getattrlistat'
  need SystemBootTime 'mach_absolute_time'
  need DiskSpace 'f?statfs|f?statvfs'
}
one "$app/$(plutil -extract CFBundleExecutable raw "$app/Info.plist")" "$app"
for framework in "$app"/Frameworks/*.framework; do [ ! -d "$framework" ] || one "$framework/$(basename "$framework" .framework)" "$framework"; done
[ "$bad" = 0 ] && echo "APP_CONTENT ok"; exit "$bad"
