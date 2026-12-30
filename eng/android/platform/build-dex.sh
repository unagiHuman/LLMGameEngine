#!/usr/bin/env bash
# Build once per runtime. The application's package and label are set at APK assembly.
set -euo pipefail
src=$(cd "$(dirname "$0")" && pwd)
out=${1:?provide an output directory}
diagnostics=${2:-false}
[[ $diagnostics == true || $diagnostics == false ]]
sdk=${ANDROID_HOME:?set ANDROID_HOME to an installed Android SDK}
jar="$sdk/platforms/android-33/android.jar"
if [[ ! -f $jar ]]; then
  jar=$(find "$sdk/platforms" -name android.jar | grep -E '/android-([3][3-9]|[4-9][0-9])/android.jar$' | sort -V | head -1)
fi
d8=$(find "$sdk/build-tools" -name d8.jar | grep -E '/([3][3-9]|[4-9][0-9])\.[0-9]+\.[0-9]+/lib/d8.jar$' | sort -V | tail -1)
test -s "$jar" && test -s "$d8"
echo "Android game DEX: $(basename "$(dirname "$jar")"), Build-Tools $(basename "$(dirname "$(dirname "$d8")")")"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/classes" "$work/dex" "$out"
# Compile diagnostics out of the author's DEX, even for debuggable applications.
printf 'package org.llmgameengine.android; final class EngineBuild { static final boolean DIAGNOSTIC_HOST = %s; }\n' \
  "$diagnostics" > "$work/EngineBuild.java"
javac --release 11 -encoding UTF-8 -classpath "$jar" -d "$work/classes" "$work/EngineBuild.java" "$src"/*.java
java -cp "$d8" com.android.tools.r8.D8 --release --min-api 33 --lib "$jar" --output "$work/dex" \
  "$work/classes/org/llmgameengine/android/"*.class
test -s "$work/dex/classes.dex"
test ! -f "$work/dex/classes2.dex"
cp "$work/dex/classes.dex" "$src/AndroidManifest.xml" "$out/"
sha256sum "$out/classes.dex"
