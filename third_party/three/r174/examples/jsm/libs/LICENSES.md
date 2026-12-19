# Licenses of the decoder files (J23)

three.js r174 (`three@0.174.0`) ships these third-party files in `examples/jsm/libs/`; they are kept unchanged here.
They are not under three.js's MIT license (`../../../LICENSE`) but under their own:

| File | Project | License |
|---|---|---|
| `draco/draco_wasm_wrapper.js`, `draco/draco_decoder.wasm`, `draco/gltf/draco_wasm_wrapper.js`, `draco/gltf/draco_decoder.wasm` | Draco 3D Data Compression (Google, https://github.com/google/draco) | Apache License 2.0 (`Apache-2.0.txt`), as three's `libs/draco/README.md` states |
| `basis/basis_transcoder.js`, `basis/basis_transcoder.wasm` | Basis Universal (Binomial LLC, https://github.com/BinomialLLC/basis_universal) | Apache License 2.0 (`Apache-2.0.txt`), as three's `libs/basis/README.md` states |
| `meshopt_decoder.module.js` | meshoptimizer (Arseny Kapoulkine, https://github.com/zeux/meshoptimizer) | MIT, per the file's header ("Copyright (C) 2016-2022, by Arseny Kapoulkine") |
| `ktx-parse.module.js` | ktx-parse (Don McCurdy, https://github.com/donmccurdy/KTX-Parse) | MIT (the minified file carries no header; the license of the ktx-parse package) |
| `zstddec.module.js` | zstddec (Don McCurdy, https://github.com/donmccurdy/zstddec), with zstd compiled to WebAssembly (Meta, https://github.com/facebook/zstd) | zstddec: MIT; zstd: BSD 3-clause (the minified file carries no header; the licenses of the zstddec package and of zstd) |

`Apache-2.0.txt` is the license text (the same file as `third_party/slang-2026.19/LICENSES/Apache-2.0.txt`).
three's `draco/draco_decoder.js` and `draco/gltf/draco_decoder.js` (the asm.js decoders, used only with
`setDecoderConfig({type: 'js'})`) and the Draco encoders are not included.
