#!/bin/bash
# A finished iPhone app -> an Xcode archive -> TestFlight.
#   testflight.sh <App.app> <output folder> [--upload] [--external] [--version <1.2>] [--build <number>] [--settings <file>]
# Without --upload everything stays on this Mac: the archive is made, checked and exported once with the development signature.
# --upload sends it to App Store Connect, where Xcode makes the distribution certificate and profile it needs in the Apple account.
# Builds are for internal testers only; --external makes one that may also go to external testers and the App Store.
# Signs in with the account in Xcode, or with an App Store Connect API key: ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_PATH in the settings
# file (default ~/.appstoreconnect/testflight.env). Keep that file and the key out of every repository.
set -euo pipefail
app=""; out=""; upload=false; internal=true; version=""; build="$(date -u +%Y%m%d%H%M)"; settings="$HOME/.appstoreconnect/testflight.env"
while [ $# -gt 0 ]; do
  case "$1" in
    --upload) upload=true; shift ;;
    --external) internal=false; shift ;;
    --version) version="${2:?--version needs a value}"; shift 2 ;;
    --build) build="${2:?--build needs a value}"; shift 2 ;;
    --settings) settings="${2:?--settings needs a file}"; [ -f "$settings" ] || { echo "TESTFLIGHT_SETTINGS: $settings is missing" >&2; exit 2; }; shift 2 ;;
    -*) echo "unknown option: $1" >&2; exit 2 ;;
    *) if [ -z "$app" ]; then app="$1"; elif [ -z "$out" ]; then out="$1"; else echo "unexpected: $1" >&2; exit 2; fi; shift ;;
  esac
done
[ -n "$out" ] && [ -f "$app/Info.plist" ] || { echo "usage: $0 <App.app> <output folder> [--upload] [--external] [--version <1.2>] [--build <number>] [--settings <file>]" >&2; exit 2; }
[[ "$build" =~ ^[0-9]+(\.[0-9]+){0,2}$ && ${#build} -le 18 ]] || { echo "TESTFLIGHT_BUILD: up to three numbers with dots, 18 characters" >&2; exit 2; }
[[ -z "$version" || "$version" =~ ^[0-9]+(\.[0-9]+){0,2}$ ]] || { echo "TESTFLIGHT_VERSION: up to three numbers with dots" >&2; exit 2; }
sdk="$(cd "$(dirname "$0")" && pwd)"; app="$(cd "$app" && pwd)"; name="$(basename "$app" .app)"
mkdir -p "$out"; run="$(cd "$out" && pwd)/$build"; [ ! -e "$run" ] || { echo "OUTPUT_EXISTS: $run" >&2; exit 2; }
archive="$run/$name.xcarchive"; mkdir -p "$archive/Products/Applications" "$archive/dSYMs"
cp -R "$app" "$archive/Products/Applications/"; [ ! -d "$app.dSYM" ] || cp -R "$app.dSYM" "$archive/dSYMs/"
inside="$archive/Products/Applications/$name.app"; info="$inside/Info.plist"
read_info() { local value; if value="$(plutil -extract "$1" raw "$info" 2>/dev/null)"; then echo "$value"; fi; } # plutil writes its error to stdout
fail() { echo "$1" >&2; exit 4; }

# The number of this build, then the development signature again over the changed file.
plutil -replace CFBundleVersion -string "$build" "$info"; [ -z "$version" ] || plutil -replace CFBundleShortVersionString -string "$version" "$info"
identity="$(codesign -dvv "$inside" 2>&1 | sed -n 's/^Authority=//p' | head -1)"; team="$(codesign -dvv "$inside" 2>&1 | sed -n 's/^TeamIdentifier=//p')"
[ -n "$identity" ] && [ "$team" != "not set" ] || fail "TESTFLIGHT_SIGNATURE: build the app for a device with a development certificate first"
codesign --force --sign "$identity" --preserve-metadata=entitlements,flags "$inside" 2>"$run/sign.log" || { cat "$run/sign.log" >&2; exit 4; }
codesign --verify --strict --deep "$inside"

# What App Store Connect refuses, seen before the upload.
bundle="$(read_info CFBundleIdentifier)"; version="$(read_info CFBundleShortVersionString)"
[ "$(read_info DTPlatformName)" = iphoneos ] || fail "TESTFLIGHT_PLATFORM: not a device build"
sdk_version="$(read_info DTPlatformVersion)"; [ "${sdk_version%%.*}" -ge 26 ] || fail "TESTFLIGHT_SDK: built with iOS SDK $sdk_version, Apple takes 26 or newer"
[ -n "$(read_info CFBundleIcons.CFBundlePrimaryIcon.CFBundleIconName)" ] && [ -f "$inside/Assets.car" ] || fail "TESTFLIGHT_ICON: the app has no AppIcon in an asset catalog"
[ -d "$archive/dSYMs/$name.app.dSYM" ] || echo "TESTFLIGHT_SYMBOLS: no $name.app.dSYM; crash reports will show addresses only" >&2
"$sdk/check-app.sh" "$inside"
named="$(grep -rlF "$HOME/" "$inside" 2>/dev/null || true)"; [ -z "$named" ] || fail "TESTFLIGHT_LOCAL_PATH: these files name a folder of this Mac, and everyone who gets the app could read it: $named"
[ -n "$(read_info ITSAppUsesNonExemptEncryption)" ] || echo "TESTFLIGHT_ENCRYPTION: Info.plist has no ITSAppUsesNonExemptEncryption; App Store Connect asks about encryption before anyone can test this build"

python3 -I - "$archive/Info.plist" "$name" "$bundle" "$version" "$build" "$identity" "$team" <<'P'
import plistlib, sys, datetime
path, name, bundle, version, build, identity, team = sys.argv[1:]
plistlib.dump({"ArchiveVersion": 2, "CreationDate": datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None), "Name": name, "SchemeName": name,
  "ApplicationProperties": {"ApplicationPath": f"Applications/{name}.app", "Architectures": ["arm64"], "CFBundleIdentifier": bundle,
    "CFBundleShortVersionString": version, "CFBundleVersion": build, "SigningIdentity": identity, "Team": team}}, open(path, "wb"))
P
options() { # <file> <method> <destination>
  python3 -I - "$1" "$2" "$3" "$team" "$internal" <<'P'
import plistlib, sys
path, method, destination, team, internal = sys.argv[1:]
values = {"method": method, "destination": destination, "teamID": team, "signingStyle": "automatic"}
if method == "app-store-connect": values |= {"manageAppVersionAndBuildNumber": False, "uploadSymbols": True, "testFlightInternalTestingOnly": internal == "true"}
plistlib.dump(values, open(path, "wb"))
P
}
if [ "$upload" = false ]; then
  # Xcode reads the archive and packs it. No contact with the Apple account.
  options "$run/check.plist" debugging export
  xcodebuild -exportArchive -archivePath "$archive" -exportPath "$run/check" -exportOptionsPlist "$run/check.plist" >"$run/export.log" 2>&1 || { tail -20 "$run/export.log" >&2; exit 5; }
  ipa="$(find "$run/check" -name '*.ipa' | head -1)"; [ -n "$ipa" ] || fail "TESTFLIGHT_EXPORT: Xcode made no .ipa, see $run/export.log"
  echo "TESTFLIGHT_READY $bundle $version ($build), $(du -h "$ipa" | cut -f1 | tr -d ' ') packed, not uploaded: $archive"; exit 0
fi
login=()
if [ -f "$settings" ]; then
  setting() { sed -n "s/^$1=//p" "$settings" | tail -1; }
  key="$(setting ASC_KEY_PATH)"; key="${key/#\~/$HOME}"
  [ -n "$(setting ASC_KEY_ID)" ] && [ -n "$(setting ASC_ISSUER_ID)" ] && [ -f "$key" ] || fail "TESTFLIGHT_SETTINGS: $settings needs ASC_KEY_ID, ASC_ISSUER_ID and ASC_KEY_PATH of an existing file"
  login=(-authenticationKeyID "$(setting ASC_KEY_ID)" -authenticationKeyIssuerID "$(setting ASC_ISSUER_ID)" -authenticationKeyPath "$key")
fi
options "$run/upload.plist" app-store-connect upload
echo "uploading $bundle $version ($build)"
xcodebuild -exportArchive -archivePath "$archive" -exportPath "$run/upload" -exportOptionsPlist "$run/upload.plist" -allowProvisioningUpdates "${login[@]+"${login[@]}"}" >"$run/upload.log" 2>&1 \
  || { grep -E 'error:|Error' "$run/upload.log" | sort -u | head -20 >&2; echo "TESTFLIGHT_UPLOAD_FAILED: see $run/upload.log" >&2; exit 6; }
echo "TESTFLIGHT_UPLOADED $bundle $version ($build); Apple processes it before it appears in TestFlight"
