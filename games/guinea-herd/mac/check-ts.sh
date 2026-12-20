#!/bin/bash
# Type check only; the engine runs src/*.ts as they are. TSC may name another tsc.js.
cd "$(dirname "$0")"; exec node "${TSC:-/Applications/Unity/Hub/Editor/6000.5.5f1/PlaybackEngines/WebGLSupport/BuildTools/Emscripten/emscripten/node_modules/typescript/lib/tsc.js}" --noEmit -p tsconfig.json
