# three.js r174

npm の `three@0.174.0`（https://www.npmjs.com/package/three/v/0.174.0）から、改変せずに置いた一部の file。
license は MIT（`LICENSE`）。各 file の SHA-256 は `SHA256SUMS.txt`。

- `build/three.module.js`、`build/three.core.js`：本体（ES module）。
- `examples/jsm/controls/OrbitControls.js`：`three/addons/controls/OrbitControls.js` として読む。
- `examples/jsm/controls/PointerLockControls.js`（J23）：`three/addons/controls/PointerLockControls.js`。pointer lock で視点を回す。
- `examples/jsm/loaders/GLTFLoader.js`、`examples/jsm/utils/BufferGeometryUtils.js`（J9b）：GLTFLoader と、それが import する util。glTF の読み込みの確認（`j9b-check`）に使う。
- `package.json`：元のまま。Node は `exports` と `"type": "module"` でこの package を解決する。

使い方：`src/Samples.ThreeJs` の build が、出力の `js/node_modules/three/` へ写す。Engine.Js は入口の module を
Node の ES module の読み込み（`import()`）で読み、`'three'` と `'three/addons/...'` は Node の通常の解決で解く
（bundler・resolve の hook なし）。この folder の file を書き換えない。版を変える時は folder を増やす。
