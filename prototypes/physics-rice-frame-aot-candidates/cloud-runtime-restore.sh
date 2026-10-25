set -euo pipefail
export DOTNET_ROOT=/workspace/.tools/dotnet-10.0.401
export DOTNET_CLI_HOME=/workspace/.cache/dotnet-cli
export NUGET_PACKAGES=/workspace/.cache/nuget/packages
rice_source=/workspace/.cache/llmge-rice-frame-aot-20261013/runtime-v3/source
rice_build=/workspace/.cache/llmge-rice-frame-aot-20261013/runtime-v3/aot-build
cd "$rice_source"
"$DOTNET_ROOT/dotnet" restore tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj -r linux-x64 --artifacts-path "$rice_build" -m:1 -nr:false -p:UseSharedCompilation=false -p:PublishAot=true -p:NuGetAudit=false -p:RestorePackagesWithLockFile=false -p:RestoreLockedMode=false -p:NuGetLockFilePath=/workspace/.cache/llmge-rice-frame-aot-20261013/runtime-v3/unused-aot.lock.json > /workspace/LLMGameEngine/artifacts/physics-rice-frame-aot-cloud-20261013/aot-v3-restore.log 2>&1
