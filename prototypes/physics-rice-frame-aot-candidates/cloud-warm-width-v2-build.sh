set -euo pipefail
export DOTNET_ROOT=/workspace/.tools/dotnet-10.0.401
export DOTNET_CLI_HOME=/workspace/.cache/dotnet-cli
export NUGET_PACKAGES=/workspace/.cache/nuget/packages
rice_root=/workspace/.cache/llmge-rice-frame-aot-20261013/width-v2-runtime
rice_raw=/workspace/LLMGameEngine/artifacts/physics-rice-frame-aot-cloud-20261013
cd "$rice_root/source"
rice_args=(-m:1 -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false -p:RestorePackagesWithLockFile=false -p:RestoreLockedMode=false "-p:NuGetLockFilePath=$rice_root/unused-aot.lock.json")
"$DOTNET_ROOT/dotnet" restore tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj -r linux-x64 --artifacts-path "$rice_root/managed-build" -p:PublishAot=false "${rice_args[@]}" > "$rice_raw/width-v2-runtime-managed-restore.log" 2>&1
"$DOTNET_ROOT/dotnet" build tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj -c Release -r linux-x64 --no-restore --artifacts-path "$rice_root/managed-build" -o "$rice_root/managed-product" -p:PublishAot=false "${rice_args[@]}" > "$rice_raw/width-v2-runtime-managed-build.log" 2>&1
