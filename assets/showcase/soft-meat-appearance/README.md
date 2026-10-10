# 鹿肉の見た目素材

柔らかい肉の切断Sampleで、脂肪の少ない生の鹿肉を表現する素材。外面は縦に流れる筋繊維、切断面は筋繊維の断面と控えめな結合組織を使う。厚い牛肉の霜降りを意図しない。

内蔵 `imagegen` を2回使用して生成した。両方とも `transparent_background=false`、参照画像なし。下記の厳密Promptは1024×1024を要求したが、保存した原本PNGの実寸は両方1254×1254（IHDRを確認）。原本PNGは変更せずに保持する。

## 素材と形式変換

| 用途 | 保存した生成原本 | Runtime素材 |
| --- | --- | --- |
| `outer-meat`：鹿肉外面、縦に流れる筋繊維 | `venison-longitudinal-source.png` | `src/Samples.SoftMeat/Assets/venison-longitudinal.rgba` |
| `fresh-cut`：鹿肉の新しい切断面 | `venison-cross-section-source.png` | `src/Samples.SoftMeat/Assets/venison-cross-section.rgba` |

Runtime素材はオフラインでRGBAへ形式変換し、LANCZOSで512×512へ縮小したsRGB RGBA8。各1,048,576 bytes、全画素alpha=255。色の描き直し、追加生成、画像編集による筋繊維・法線の合成は行っていない。変換手順と記録は `artifacts/soft-meat-appearance/pack-textures.py`／`textures.json` に保存する。

| ファイル | SHA-256 |
| --- | --- |
| `venison-longitudinal-source.png` | `90a506f1f595423c7e3faa18c154780fccc0898f84f015396af4a4e4be7f2f03` |
| `venison-cross-section-source.png` | `d4840a2aed59fe4b5e9453e14bd3109ce09138a995d173ceafb8593e75bfb952` |
| `src/Samples.SoftMeat/Assets/venison-longitudinal.rgba` | `25fa4bc69258f1414fde65625cd7aaf5a5c3e31614a37b655a1f5fe45e65e12b` |
| `src/Samples.SoftMeat/Assets/venison-cross-section.rgba` | `f835da1a20dce27ea781534ef7805d705615911bc96ee931734b19947eec4a44` |

この表はファイル全bytesのhash。寸法・sampling設定・mipを含む `Texture2DAsset.ContentSha256` とは区別する。

## 公開C#への接続

Sampleの `src/Samples.SoftMeat/MeatAppearance.cs` がembedded raw素材を読み、公開 `Texture2DAsset` のsRGB／Linear／Repeat／mip生成へ接続する。`MeatAppearance(buildHash, cooker)` の `Outer`／`Cut`／`Board` をSceneへ供給し、`DefaultPackage`／`Programs` を `ForwardShaderPaths` へ渡す。Cook入口は公開 `ShaderDevelopmentCooker.CookMaterial`、材質入力は `ForwardMaterial`／`MaterialProgramBinding`。

繊維の弱い凹凸はC#で宣言したFragment式と `MaterialNormalMapping.ToWorld` を使う。微細な凹凸はUVの画面上の幅に応じて弱める。濡れた質感の粗さは色textureから弱く変化させる。AI画像自体を法線生成で書き換えない。木製板の256×256色textureもC#で生成する。

UVは現在のworld位置ではなく元の肉のRest／material座標から面ごとに作り、変形・分離に追従させる。法線の接線基底には退化しないUVが必要。肉のtile幅は0.12m。板はboxの各面をUV0〜1へ置く。材質診断の`BoardTileMetres=.40`はbox UVに未適用の公称値で、実world周期として使わない。これらは描画専用で、肉の形状・切断・物理状態へ戻さない。

肉512×512×2枚と板256×256を全mip込みで合計3,145,724 bytes（約3.00MiB）の論理textureとして使用する。GPUの実allocationやHDR attachment、描画時間を示す値ではない。材質式は追加texture／passを要求しないが、HostのHDR描画・既存tone／pack等の費用は別に確認する。

## 厳密な生成Prompt

### 縦繊維・外面

```text
Use case: photorealistic-natural. Asset type: seamless game material albedo texture, raw lean venison muscle. Create one square 1024x1024 edge-to-edge macro texture of fresh uncooked deer meat, viewed directly perpendicular to the cut tissue with fully flat diffuse lighting. Deep natural burgundy red and reddish plum muscle, soft subtle red variation, irregular elongated muscle bundles and fine parallel fibers mostly flowing horizontally, delicate sparse creamy pale connective-tissue threads and tiny sparse fat flecks (lean venison, NOT heavy beef marbling). Clearly visible realistic fine tissue detail and moist flesh, but no baked bright specular highlights or hard shadows because the game provides lighting. No whole meat object, no perspective, no knife, no board, no skin, no blood pools, no labels, no border, no text. Seamlessly repeatable edges, low contrast macro variations, natural photographic material not stylized noise.
```

### 切断面

```text
Use case: photorealistic-natural. Asset type: seamless game albedo texture for freshly sliced lean venison, muscle cross section. Generate a square 1024x1024 edge-to-edge close-up raw deer meat transverse cut surface. Deep natural ruby/burgundy red moist tissue, organic tiny irregular muscle-fiber ends and softly interlocking muscle-bundle cells, delicate sparse thin pale pink/cream connective-tissue networks, almost no fatty marbling (lean venison). The overall pattern should read as rich reddish meat, NOT large white webs, NOT stones, NOT honeycomb. Natural small darker and lighter red mottles. Straight perpendicular view, flat diffuse albedo lighting, no baked bright specular highlights/shadows, no perspective, no objects, no whole steak outline, no blood pools, no board, no knife, no text or border. Seamlessly repeatable edges. Photographic material detail, restrained color and fine scale.
```

## 実描画の確認

現在のSampleは少し柔らかくした係数を保って、面・UV・bufferと物理callbackを再利用する。[最適化と再測定](../../../plans/soft-meat-deadline-progress.md)。この最適化版の実PNG300枚は柔らかさ調整版と全画素一致し、外面／断面の素材と材質式も同じ。安定60FPSは未達。

[実録画](softer-preview.gif)／[柔らかさ調整時の再測定](../../../plans/soft-meat-softness-progress.md)。つかむ・たわむときの物理変形は素材制作時より柔らかい。CPU39確認と資源回収は通過した。以下の`preview.gif`と材質制作時の測定は柔らかさ調整前の原本として保持する。

[実画像](preview.png)と[10秒の実録画](preview.gif)を保存した。素材原本は実描画の証拠とは分ける。録画は同製品`b616408292de7187880cd68bbb103ba0eebb0d1d2cd70869d7aad7dfbed6ad8a`、代表15mmの切断・たわみ・転倒・静止を実1080pで300PNG記録し、960×540へ形式変換した。GIFはsimulation clock再生で、実測wall FPSではない。

Build／CPU39・旧版との物理状態・資源回収、自由grab／cutの実画面、別GPU queryを確認した。[実測と限定範囲](../../../plans/soft-meat-appearance-progress.md)。このPCの録画なし切断〜静止351frameは中央値9.4581ms／p95 18.2182ms、16.67ms超過22で安定60FPS未達。矩形の輪郭、粗い変形境界、全方位の繊維方向と内部散乱は残る。SDK・NativeAOT・他Target・長期性能の認証は含まない。
