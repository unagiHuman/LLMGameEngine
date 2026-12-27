#!/bin/bash
exec "$WASM_TOOLS/lima-2.3.2/bin/limactl" shell --workdir "$PWD" wasm env DOTNET_gcServer=0 "$@"
