# Windows Forward の材質拡張

`ForwardPbrMaps.Unlit` は線形の基本色、sRGB 基本画像、明示された頂点色を掛け合わせる。影を受ける側の照明計算を省略し、通常の露出と出力変換を適用する。マスクとアルファブレンド、UV0 の変換、両面描画は標準マップと同じ契約を使う。

`KHR_materials_unlit` は必須拡張としても受理し、既定の glTF Forward アダプターがこの方式を選ぶ。C# で lit 専用のマップを同時に指定すると `MATERIAL_UNLIT_LIGHTING_MAP` を返す。WebGPU の共通 Scene では `TARGET_WEBGPU_STANDARD_UNLIT_UNSUPPORTED` を返す。

Scene JSON では有効時だけ `pbr.unlit` を書き、旧データでは false を使う。SDK では `find-api.ps1 -ThreeJs KHR_materials_unlit` から引ける。

`ForwardPbrMaps.DielectricSpecular` を指定すると、誘電体の正面入射反射率は `((IOR − 1) / (IOR + 1))² × 色 × 強度` になる。F90 は誘電体で強度、金属で 1 を取り、F0 とともに金属度で補間する。式は Three.js r187 の係数と Schlick の近似を採用する。露出、環境マップのプリフィルターと DFG、ライトの距離減衰と影はエンジンの Forward に従う。

glTF の `KHR_materials_ior` と `KHR_materials_specular` の係数は既定アダプターから選べる。specular の画像を指定した場合は `GLTF_FORWARD_SPECULAR_MAP_UNSUPPORTED` を返す。WebGPU では `TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED` を返す。Scene JSON の `pbr.dielectricSpecular` に係数を保存する。

`ForwardPbrMaps.Clearcoat` は F0 = 0.04、F90 = 1 の GGX ローブを上に重ねる。粗さは 0.045 以上とし、幾何法線の画面微分で補正する。ベース層と発光に `1 − 量 × Fresnel(N·V)` を掛ける。ベースマップの法線を使わず、コートには幾何法線を使う。直接光のコートはその光源の影と減衰を受け、環境光のコートは同じプリフィルターと DFG を使う。Scene JSON では `pbr.clearcoat` に保存する。

`KHR_materials_clearcoat` の係数は既定アダプターで描ける。画像を指定すると `GLTF_FORWARD_CLEARCOAT_MAP_UNSUPPORTED` を返す。
