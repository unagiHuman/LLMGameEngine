#Requires -Version 7.5
$ErrorActionPreference='Stop'
$tool="$HOME/UnityProj/LLMGameEngine/.tools/emsdk/upstream/bin"
& "$tool/clang.exe" --target=wasm32-unknown-unknown -O3 -nostdlib -ffp-contract=off -matomics -mbulk-memory -msimd128 -Wall -Werror '-Wl,--no-entry,--import-memory,--shared-memory,--initial-memory=8388608,--max-memory=8388608,--export=skin_contacts,--export=__stack_pointer' "$PSScriptRoot/wild/web/skin-contact.c" -o "$PSScriptRoot/wild-src/skin-contact.wasm"
if($LASTEXITCODE){throw 'contact WASM build failed'}
