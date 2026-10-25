# N2 樹木品質 v1 — 作者所有Mesh・針葉coverage

後続の密度・陰影・保持樹冠の修正は[作者契約v2](nature-tree-quality-v2.md)を参照する。以下のv1契約・Sampleは保持する。

2026-10-25。[作業指示書](../plans/nature-tree-quality-workorder.md)の樹木形状・材質工程。
新しい作者Sampleは`assets/showcase/nature-tree-quality/`。EngineのAPI・ABI・保存schemaの追加ではない。
既存`ForwardMesh`、`MaterialProgramBinding`、masked Surface、`VegetationCoverage`を組み合わせる。
旧`VegetationMeshBuilder.Cards/Trunk`や旧Sampleの式は変更しない。

## 形状・配置・風

`PineMeshV1.Canopy(id,detail,seed)`は単位高さの9層。保持側は各層5本、詳細側は2本の放射状の枝房。
各房は折れた4三角形の面と、垂れる2三角形の葉房で厚みを作る。層・枝の高さ、yaw、長さ・幅・垂れ幅を整数hashのseedから決める。
保持側には3三角形の梢を残し、詳細がfadeしても全層と外側の包絡を保持する。
保持273／詳細108三角形、3種類の共有prototype。個体IDのhashでprototypeと3種の色を決める。
全ての頂点・UV・法線・indexは作者所有で、SHA256を持つ。毎Tickの頂点再生成はない。
生成後にPositionを単位高さの1/8192格子へ焼き付ける。Normalは1/4096方向格子をdouble演算で正規化する。
初回の1e-7以下のRuntime間のMesh差を資産hashやcutout境界へ持ち込まないための作者側の正準化で、Engineの数値・許容値は変更しない。
枝幅は初回の1.1倍で、枝数削減時の面の空きを補う。外側の半径と保持する層は削らない。

幹は10角、6ring、100三角形。単位高さのringは0/.025/.12/.42/.72/.98、半径.037/.026/.021/.015/.008/.0015。
根元の広がり、先細り、周方向の滑らかな法線と縦方向のUV樹皮色差を持つ。幹は枝を含む完全な樹皮モデルではない。

樹木63個体のseed配置、ID・地形高さ・9.5〜15.5mの高さ、yawは従来のまま。
`VegetationPlacement.WindTransform`の64Hz／256秒周期・根元固定affine shearも変更せず、幹・保持・詳細の色と影へ同じmatrixを渡す。
全樹冠頂点の水平半径は単位.30未満、最大風を含む既存の保守半径.6以内。
枝の関節風、木の衝突、変形Motion／Temporalは対象外。

## 葉のcoverage・色・影・LOD

`SurfaceRecipe.PineSpray()`は128×128 Data RGBA8。中央shoot、24組の小枝と各9対の針葉線を整数hash・整数線分で描く。
Rは房の明暗、Aは不規則な針葉のcoverage。針葉内部のAは224〜255の整数hashでばらし、box平均の同値plateauによる閾値の一括増加を避ける。元の`abs(sin(uv.x*91+uv.y*47))`の周期穴は新しいpine Surfaceへ含めない。
Textureはlinear／clamp、既存の面積平均mipを作る。第三者写真をTextureへ転用しない。

色・masked影の両方が同じTexture、UV、world位置、**主observer**を使う。
明示mipは`clamp(log2(max(1,distance*.055)),0,3)`。影解像度やlight視点のderivativeへ依存しない。
各mipのalpha分布のquantileから、元のalpha>=.5の面積を保つ閾値を決め、連続mip間は閾値も補間する。
CPUのtexel中心比較はmip0〜3で元の被覆率から絶対4 percentage points未満を検査する。
これは作者側の面積補正であり、投影した全画素の不変・一般coverage mip生成・subpixelの時間安定性の認証ではない。

UVの内側を暗く、枝先を明るくし、先端の新芽色とTexture Rの房差を加える。物理的な両面透過は追加しない。
保持枝は常在、詳細枝は既存の84〜108mの連続coverageで減らす。色と影で同じUV rankと主observerを使い、108m＋保守半径の外のみ詳細instanceを除く。
Mesh交換による全樹冠の一括切替はない。遠景impostorは未実装。

## 草・保存互換・予算

Population v6、Scene9、Web13、GBuffer package2を保持。
世界固定2window・18432候補、色近32／遠20→12刃、区域・地表・材質・風、近景8刃の影・12〜18m縮小fade、遠景caster除外、private可視bit再利用を変更しない。
草のproxy／根元反復は今回の優先度Dとして保留する。
Shader1MiB、数値64MiB、Web transaction256MiB、配置／影の診断1回4MiBを維持する。

`eng/export-nature-tree-quality-sdk.ps1`は確定済みSDKへ作者presetを追加する。
旧1267 payloadと参照engine Sourceは同byteで保持し、新しい9 C#／Web／profile／検証器と生成wrapperの計15fileを追加する。
通常の`eng/engine.ps1 sdk build`のexportにも新presetを同梱するが、コンパイラー・出力path等によるDLL差をA/Bへ持ち込まないため、今回の配布・実測は既存DLLを使った追加版を採る。
配布生成は`new-nature-tree-quality-game.ps1`、ゲームBuildは同SDKの`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`。
公開C#の最小例・Mesh builderは同SDKの`tools/nature-tree-quality/SceneDemo.cs`、材質とTextureは`SurfaceRecipe.cs`。
試遊は`eng/play-nature-tree-quality.ps1`。

## 今回の通常確認と限界

対象Build、seed再生成・全頂点／法線／三角形・幹の先細り・mip面積・風bounds、既存全root参照を確認する。
Windowsの近／中／遠／横移動、幹から7mの正面・真横、短い移動・風、cutout影・fade・不正候補の旧状態保持と資源回収を確認する。
Sourceなし・空cacheの3 Runtimeと実Chromeを一度確認し、同一Chromeプロセス・Tick0・10秒待機・warmup4／各12sampleで性能工程の最終製品とA/Bする。
近遠のstage中央値増加+15%を目安に判断し、通常run・p95・悪化原本を別に残す。
実測結果と未確認は[進捗](../plans/nature-tree-quality-progress.md)に記録する。写実品質・安定60FPSを受理しない。
