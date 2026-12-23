# Licenses of the files in `libs/`

three.js r174 (`three@0.174.0`) ships these third-party files in `examples/jsm/libs/`; they are kept unchanged here.
They are not under three.js's MIT license (`../../../LICENSE`) but under their own:

| File | Project | License |
|---|---|---|
| `draco/draco_wasm_wrapper.js`, `draco/draco_decoder.wasm`, `draco/gltf/draco_wasm_wrapper.js`, `draco/gltf/draco_decoder.wasm` | Draco 3D Data Compression (Google, https://github.com/google/draco) | Apache License 2.0 (`Apache-2.0.txt`), as three's `libs/draco/README.md` states |
| `basis/basis_transcoder.js`, `basis/basis_transcoder.wasm` | Basis Universal (Binomial LLC, https://github.com/BinomialLLC/basis_universal) | Apache License 2.0 (`Apache-2.0.txt`), as three's `libs/basis/README.md` states |
| `meshopt_decoder.module.js` | meshoptimizer (Arseny Kapoulkine, https://github.com/zeux/meshoptimizer) | MIT, per the file's header ("Copyright (C) 2016-2022, by Arseny Kapoulkine") |
| `ktx-parse.module.js` | ktx-parse (Don McCurdy, https://github.com/donmccurdy/KTX-Parse) | MIT (the minified file carries no header; the license of the ktx-parse package) |
| `zstddec.module.js` | zstddec (Don McCurdy, https://github.com/donmccurdy/zstddec), with zstd compiled to WebAssembly (Meta, https://github.com/facebook/zstd) | zstddec: MIT; zstd: BSD 3-clause (the minified file carries no header; the licenses of the zstddec package and of zstd) |
| `fflate.module.js` | fflate (Arjun Barrett, https://github.com/101arrowz/fflate) | MIT, per the file's header; Copyright (c) Arjun Barrett |
| `utif.module.js` | UTIF.js (https://github.com/photopea/UTIF.js) | MIT; Copyright (c) 2017 Photopea |
| `opentype.module.js` | opentype.js 1.3.4 (https://github.com/opentypejs/opentype.js), with tiny-inflate and the codePointAt polyfill by Mathias Bynens | MIT, per the file's header; Copyright (c) 2020 Frederik De Bleser; tiny-inflate Copyright (c) 2015-present Devon Govett |
| `lottie_canvas.module.js` | lottie-web (https://github.com/airbnb/lottie-web), with parts by Gaëtan Renaudeau (bezier-easing), Ken Fyrstenberg (Transformation Matrix) and David Bau (seedrandom) | MIT; Copyright (c) 2015 Bodymovin; the parts: Copyright (c) 2014 Gaëtan Renaudeau, (c) Epistemex 2014-2015, Copyright 2014 David Bau |
| `chevrotain.module.min.js` | Chevrotain 9.0.1 (https://github.com/Chevrotain/chevrotain) | Apache License 2.0 (`Apache-2.0.txt`) |
| `potpack.module.js` | potpack (https://github.com/mapbox/potpack) | ISC, full text in the file; Copyright (c) 2018, Mapbox |
| `motion-controllers.module.js` | motion-controllers 1.0.0 (https://github.com/immersive-web/webxr-input-profiles, `packages/motion-controllers`) | MIT; Copyright (c) 2019 Amazon |
| `stats.module.js` | stats.js (https://github.com/mrdoob/stats.js) | MIT; Copyright (c) 2009-2016 stats.js authors |
| `lil-gui.module.min.js` | lil-gui 0.17.0 (George Michael Brower, https://lil-gui.georgealways.com) | MIT, per the file's header |
| `tween.module.js` | Tween.js (https://github.com/tweenjs/tween.js) | MIT; Copyright (c) 2010-2012 Tween.js authors; easing equations Copyright (c) 2001 Robert Penner |
| `mikktspace.module.js` | mikktspace-wasm (https://github.com/donmccurdy/mikktspace-wasm), from the mikktspace crate (https://github.com/gltf-rs/mikktspace) | MIT; Copyright (c) 2021 Don McCurdy; the crate: MIT or Apache-2.0 |

`Apache-2.0.txt` is the license text (the same file as `third_party/slang-2026.19/LICENSES/Apache-2.0.txt`).
three's `draco/draco_decoder.js` and `draco/gltf/draco_decoder.js` (the asm.js decoders, used only with
`setDecoderConfig({type: 'js'})`) and the Draco encoders are not included.

Outside `libs/`, `loaders/EXRLoader.js` has its parts' BSD 3-clause notices (Syoyo Fujita; Industrial Light & Magic) in the file,
and `effects/AsciiEffect.js` (jsascii), `loaders/RGBMLoader.js` (UPNG.js, Copyright (c) 2017 Photopea) and `loaders/SVGLoader.js`
(svg-numbers) contain MIT-licensed code, as their comments state.

## The MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
(the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
