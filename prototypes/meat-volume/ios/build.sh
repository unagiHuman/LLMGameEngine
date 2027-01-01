#!/bin/zsh
# Compiles the materials on the Mac, then builds the iPhone app with them. Always both: an app with old materials draws new things wrongly.
set -e
root=${0:A:h}/../../..; root=${root:A}; own=$root/artifacts/ios/meat; dll=$own/pack-tool/MeatVolume.dll
source $root/.tools/mac-env.sh
dotnet build "$root/prototypes/meat-volume/MeatVolume.csproj" -c Release --artifacts-path "$own/pack-build" -o "$own/pack-tool" -nr:false -p:UseSharedCompilation=false
new=$own/cooked-$$; rm -rf $new; dotnet $dll pack $new
[[ -d $own/cooked ]] && rm -rf $own/cooked; mv $new $own/cooked
cd $root; CookedMeat=$own/cooked/ eng/ios/run-probe.sh artifacts/ios/meat/app --app prototypes/meat-volume/ios/CampNight.csproj --update-lock --build-only > $own/build.log 2>&1 || { grep -v '^$' $own/build.log | sort -u | cut -c1-280 | tail -25; exit 1; }
app=$(ls -d $own/app/build/bin/CampNight/*/CampNight.app | head -1)
for set in leg fire iron; do for f in pool beads meat; do cmp $own/cooked/$set/$f/fragment.spv $app/meat/$set/$f/fragment.spv; done; done
echo "built $app with materials of $(date)"
