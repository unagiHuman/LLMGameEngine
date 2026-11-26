# Windows Forward の材質拡張

`ForwardPbrMaps.Unlit` は線形の基本色、sRGB 基本画像、明示された頂点色を掛け合わせる。影を受ける側の照明計算を省略し、通常の露出と出力変換を適用する。マスクとアルファブレンド、UV0 の変換、両面描画は標準マップと同じ契約を使う。

`KHR_materials_unlit` は必須拡張としても受理し、既定の glTF Forward アダプターがこの方式を選ぶ。C# で lit 専用のマップを同時に指定すると `MATERIAL_UNLIT_LIGHTING_MAP` を返す。WebGPU の共通 Scene では `TARGET_WEBGPU_STANDARD_UNLIT_UNSUPPORTED` を返す。

Scene JSON では有効時だけ `pbr.unlit` を書き、旧データでは false を使う。SDK では `find-api.ps1 -ThreeJs KHR_materials_unlit` から引ける。

`ForwardPbrMaps.DielectricSpecular` を指定すると、誘電体の正面入射反射率は `((IOR − 1) / (IOR + 1))² × 色 × 強度` になる。F90 は誘電体で強度、金属で 1 を取り、F0 とともに金属度で補間する。式は Three.js r187 の係数と Schlick の近似を採用する。露出、環境マップのプリフィルターと DFG、ライトの距離減衰と影はエンジンの Forward に従う。

glTF の `KHR_materials_ior` と `KHR_materials_specular` の係数は既定アダプターから選べる。`ForwardDielectricSpecular.IntensityMap` の Data A と `ColorMap` の sRGB RGB を各係数に掛ける。WebGPU では `TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED` を返す。Scene JSON の `pbr.dielectricSpecular` に係数を保存する。

`ForwardPbrMaps.Clearcoat` は F0 = 0.04、F90 = 1 の GGX ローブを上に重ねる。粗さは 0.045 以上とし、幾何法線の画面微分で補正する。ベース層と発光に `1 − 量 × Fresnel(N·V)` を掛ける。コートには幾何法線、または `ForwardClearcoat.NormalMap` で独立に変形した法線を使う。直接光のコートはその光源の影と減衰を受け、環境光のコートは同じプリフィルターと DFG を使う。Scene JSON では `pbr.clearcoat` に保存する。

`KHR_materials_clearcoat` の係数とマップは既定アダプターで描ける。Data の R で量、G で粗さを乗算し、法線マップの RGB と `NormalScale` を使う。UV0 の変換と既存の Texture 予算を使う。Scene JSON は画像や法線倍率を指定したときだけ `maps` を書く。Vulkan のディスクリプター上限に達した場合は `MATERIAL_PHYSICAL_DESCRIPTOR_LIMIT`。

## 透過と体積

`ForwardPbrMaps.Transmission` を選ぶと、Windows の単一 View・HDR Forward が不透明色と背景を描き、線形 HDR 色の Vulkan mip を生成する。透過面は不透明 Depth の専用コピーを使い、物体単位で奥から描く。Opaque と Mask は専用 Depth に書き込み、器などの前後面を正しく重ねる。元の ObjectId・Depth は保持する。透過による影色は扱わない。透過面は通常の影を受ける。

r187 と同様に、屈折方向をローカル厚さと軸別モデル倍率で延ばし、投影した座標でサンプルする。mip の選択は粗さと IOR を使う。参照の bicubic に対し、エンジンは clamp 付き trilinear を使う。反射・透過の配分はエンジンの DFG を使う。不透明スナップショットは露出適用済みで、再度露出を掛けず合成する。体積の吸収はチャンネルごとに attenuationColor の「距離 ÷ attenuationDistance」乗。距離が 0 または attenuationDistance が無限大なら吸収は 0。

glTF の transmissionTexture の R、thicknessTexture の G をデータ画像として受理する。UV0 と KHR_texture_transform を利用できる。IOR は既存の KHR_materials_ior と共有する。Scene JSON の transmission で任意の拡張を保存し、無限大の減衰距離は null で表す。

MSAA、複数 View、Temporal、Deferred、および独自材質の透明レイヤーは MATERIAL_TRANSMISSION_TARGET。透過以外の透明面との混在や透過面の明示的な Depth 書き込みは MATERIAL_TRANSMISSION_MIXED_LAYER。画像形式が線形 blit とサンプリングを満たさなければ MATERIAL_TRANSMISSION_MIP_FORMAT。専用 Depth を作れなければ MATERIAL_TRANSMISSION_DEPTH_FORMAT。画像・マップは既存の Vulkan リソース所有と予算検査に従う。WebGPU は TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED。

## 布の sheen

ForwardPbrMaps.Sheen の量と線形色を掛け、Charlie 分布と Neubelt visibility の布用ローブを足す。直接光ローブは各光源の照度と影を受ける。拡散環境光には r187 の半球積分近似を使い、受光角に応じてベースのエネルギーを調整する。環境のプリフィルターと陰影は既存の Forward の方式を使う。sheen の上に clearcoat がある場合、ベース層と同じ係数で減衰させる。

glTF の KHR_materials_sheen は係数を線形色と粗さに写し、sheenColorTexture の sRGB RGB と sheenRoughnessTexture の A を読む。UV0 と KHR_texture_transform を使える。Scene JSON の sheen に係数とマップを保存する。WebGPU は TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED。

## ヘアラインの異方性

`ForwardPbrMaps.Anisotropy` は `ForwardAnisotropy` の強さとラジアン単位の回転を使う。異方性マップは Data の RG を接線空間の方向、B を強さの乗数として読む。`KHR_materials_anisotropy` は既定のアダプターで受理し、Scene JSON の `anisotropy` に保存する。

頂点接線があればその向きと符号を使う。接線が無い場合は UV0 と world 座標の画面微分から基底を作り、UV0 を持たず定数になる場合や縮退三角形では等方性を使う。r187 と同じ余接基底の向きと軸長の比を使う。法線マップ、クリアコート法線マップ、元の UV0 の順で微分に使う UV を選ぶ。

直接光は r187 と同じ接線・従接線の異方性 GGX 分布と Smith correlated visibility を使い、各光源の影を受ける。環境光は r187 と同じ従接線から反射法線を曲げ、エンジンのプリフィルターと DFG を使う。値が範囲外なら `MATERIAL_ANISOTROPY_FACTOR`。WebGPU は `TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED`。

## 薄膜干渉

`ForwardPbrMaps.Iridescence` は量、膜の IOR、厚さの範囲（nm）を指定する。厚さマップの G が範囲を補間し、マップ省略時は最大厚さを使う。量マップは R を乗算する。どちらも Data 画像で、`KHR_materials_iridescence` が既定でこの契約を使う。Scene JSON の `iridescence` に保存する。

r187 と同じ Belcour 薄膜モデルを使う。Snell の法則で膜内の角度を求め、光路差に対する 2 次までのフーリエ項を線形 RGB に変換する。直接光はこの Fresnel を混ぜ、環境光は正面 Fresnel へ換算して既存の DFG に渡す。厚さ 0 は薄膜なし。`MATERIAL_IRIDESCENCE_FACTOR` は量、IOR、厚さの範囲の不正値を示す。WebGPU は `TARGET_WEBGPU_PHYSICAL_MATERIAL_UNSUPPORTED`。

## lit GLSL の物理出力

Windows HDR Forward で `ShaderGlslCompiler.CompileLitPhysicalMaterial` を選ぶ。標準の lit フィールドに加えて、`materialClearcoat`、`materialClearcoatRoughness`、`materialClearcoatWorldNormal`、`materialAnisotropy`、`materialAnisotropyRotation`、`materialIridescence`、`materialIridescenceIOR`、`materialIridescenceThickness`、`materialIOR`、`materialSpecularIntensity`、`materialSpecularColor`、`materialSheenColor`、`materialSheenRoughness` を出力できる。GLSL でサンプリングした値を各出力に渡す。コートの法線は world 空間、色は線形 RGB、回転はラジアン、薄膜の厚さは nm。異方性の基底は world 座標と UV0 の微分を使う。

物理フィールドは Shader IR schema 56 が既存の Surface とノード対応を包む。範囲検査は、量と色が [0,1]、IOR が 1 以上、膜の厚さが 0 以上、全て有限であることを要求する。HDR の不透明と GLSL の discard を使える。画面空間透過・体積、著者の深度出力、Deferred、WebGPU には対応しない。
