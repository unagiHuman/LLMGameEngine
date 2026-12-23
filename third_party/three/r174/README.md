# three.js r174

npm の `three@0.174.0`（https://www.npmjs.com/package/three/v/0.174.0）から、改変せずに置いた一部の file。
license は MIT（`LICENSE`）。各 file の SHA-256 は `SHA256SUMS.txt`。

- `build/three.module.js`、`build/three.core.js`：本体（ES module）。
- `build/three.webgpu.js`、`build/three.tsl.js`：`three/webgpu` と `three/tsl`（`WebGPURenderer`、TSL）。`engine/compute` のページが使う。
- `examples/jsm/controls/OrbitControls.js`：`three/addons/controls/OrbitControls.js` として読む。
- `examples/jsm/controls/PointerLockControls.js`（J23）：`three/addons/controls/PointerLockControls.js`。pointer lock で視点を回す。
- `examples/jsm/loaders/GLTFLoader.js`、`examples/jsm/utils/BufferGeometryUtils.js`（J9b）：GLTFLoader と、それが import する util。glTF の読み込みの確認（`j9b-check`）に使う。
- J23：worker と WebAssembly の decoder。`examples/jsm/loaders/DRACOLoader.js`、`KTX2Loader.js`、`examples/jsm/utils/WorkerPool.js`、
  `examples/jsm/math/ColorSpaces.js`（KTX2Loader が import する）、`examples/jsm/libs/` の `draco/`（wasm の wrapper と decoder、
  既定と `gltf/` の 2 種）、`basis/`（transcoder の js と wasm）、`ktx-parse.module.js`、`zstddec.module.js`、`meshopt_decoder.module.js`。
  `libs/` の file は three の MIT ではなく、各々の license（Draco・Basis は Apache-2.0、meshopt・ktx-parse・zstddec は MIT、zstd は BSD）。
  一覧は `examples/jsm/libs/LICENSES.md`、Apache-2.0 の本文は `examples/jsm/libs/Apache-2.0.txt`（この 2 つは three の file ではない）。
  asm.js の `draco_decoder.js` と encoder は置かない。
- J29：`examples/jsm` の `libs/` 以外は全部置く（js 330 個）。`libs/` は次を足した：`fflate`・`utif`・`opentype`・`lottie_canvas`・
  `chevrotain`・`potpack`・`motion-controllers`（他の file が import する。`three/addons` の一括の import にも要る）、`stats`・`lil-gui`・`tween`・`mikktspace`（ページが直接使う）。
  tarball を npm の integrity（sha512）と照合してから写した。
- 置かない物：`ammo`（640 KB の物理。engine の物理は cannon-es の形）、`rhino3dm`（2.7 MB、Rhino の CAD file 専用）、draco の encoder と asm.js
  （書き出し用と、wasm の無い環境用）、`ecsy`・`surfaceNet`・`demuxer_mp4`（three.js の例だけが使う）。
- `package.json`：元のまま。Node は `exports` と `"type": "module"` でこの package を解決する。

使い方：`src/Samples.ThreeJs` の build が、出力の `js/node_modules/three/` へ写す。Engine.Js は入口の module を
Node の ES module の読み込み（`import()`）で読み、`'three'` と `'three/addons/...'` は Node の通常の解決で解く
（bundler・resolve の hook なし）。この folder の file を書き換えない。版を変える時は folder を増やす。
