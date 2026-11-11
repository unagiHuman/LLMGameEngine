# 作業指示書：SDK の見た目の部品（水・影・反射・泡・AA）（2026-11-11）

ユーザー指示「1よろ」（見た目の次の手のうち「SDK の標準部品」を選択）。区切り方式で進める。**Codex は 1 区切りずつ行い、報告を書いて止まる。** 実装の並行は最大 2 系統なので、GPU2 既定化かビルド高速化のどちらかが区切りで止まってから始める。

## 背景（根拠）

- [three.js 比較](../artifacts/threejs-comparison/report.md)：B（SDK）の水は「漫画調」「プール調」、泡は「縁の硬いシート」、近景の波頭は「階段状のジャギー」。B は水・影・空・トーン逆算・式のコンパイラを自作した（`games/cmp-B-1/deliverables/source/docs/DESIGN.md`）。
- **調査（2026-11-11、Claude の subagent、engine `e4fba5d`／SDK `20261110-195252-e4fba5d`）：** 水・反射・空・雲・霧・Bloom・TAA の部品の多くは、すでに SDK の公開 C# API にある（`Engine.Rendering`／`Engine.Rendering.Vulkan`、`docs/api-index.md` に掲載）。しかし getting-started・api-authoring・template・作例のどこにも出てこず、Catalog（`RenderingAuthoringCatalog.cs`）にも水・海・空・Bloom の項目がない。B の SDK にも同じ型があったが、B は 1 つも使っていない。**問題は部品の不足より、見つけられないこと。**
  - 水：`OceanFftAuthoring`、`OceanCascadeAuthoring`、`OceanWaveAuthoring`、`WaterSurfaceAuthoring`、`WaterSceneReflectionAuthoring`（水面に地形を映す）、`WaterCausticsAuthoring`、`CoastalRunupAuthoring`、`WaterFilmAuthoring`、`WaterFoamAuthoring`、`WaterCoastComposition`、`UnderwaterAuthoring`（平面・吸収のみ、TIR・変形面・caustics は未対応と明示）。
  - 砕波・白い塊・飛沫・岸の泡は tidal-cove の internal クラスだけ（`assets/showcase/tidal-cove/BreakerFoam*.cs`、`CoastalFoamSheetAuthoring.cs`、`ShoreFoamIntegration*.cs`、`CoastalSpray.cs`）。
  - 影：Forward は毎 frame の `DirectionToLight` で動く太陽に対応。Deferred／authoring の `RenderDirectionalShadow`（最大 4 cascade、`Refit`）は光の向きが Cook 版ごとに固定（`HasSameLayout` が向きの変更を拒否）。
  - AA：FXAA は profile（`WindowsStandard`／`WindowsDeferred`）にある。既定の Forward template には AA が無い見込み（未実行確認）。TAA は `TemporalAntiAliasing`／`CameraJitter.Halton8` の部品だけで、profile の選択肢・template・作例がない。
  - 無いもの：自動露出（grep で見つからず、tidal-cove の sun-v1 の自動露出との関係は未確認）、水中の Snell 窓・全反射・光の筋、平面反射。
  - WebGPU（browser-surface）で水の部品が動くかは未確認。

## 目標

LLM が SDK の文書と作例だけを見て、短い手順で「浅い海と砂浜」を作れること。何もしなくても AA が掛かり、太陽が動いても影が付いてくること。部品は公開の組み立て API の上の便利 API とし、内部の固定 Pass やゲーム固有の分岐にしない（AGENTS.md 描画開発の基本ルール）。

## 区切り（案）

1. **見つけられるようにする（安い）：**
   - getting-started に「見た目の部品」の節、Catalog に水・海・空・雲・霧・Bloom・TAA の項目。各項目に最小例と、未対応の診断。
   - SDK の作例「沿岸の水」：`OceanFft`／`OceanCascade`＋`WaterSurfaceAuthoring`＋`WaterSceneReflectionAuthoring`＋`WaterCausticsAuthoring`＋`CoastalRunup`／`WaterFilm`＋`WaterFoamAuthoring` を `RenderAuthoringComposer` でつなぐ。Native と WebGPU のどちらで動くかを確かめて書く。
   - 既定の Forward template で FXAA を有効にする（既定の絵が変わるので、baseline の扱いを報告して Claude の判断を待つ）。
2. **TAA を profile の選択肢にする：** `anti-aliasing: taa-v1`（`TemporalAntiAliasing`＋`CameraJitter`）。History・Reload・候補失敗時の旧版保持を検査。
3. **Deferred で動く太陽の影：** 光の向きを Cook し直さずに値の更新で変えられるようにし、cascade＋`Refit` を標準部品にする。
4. **砕波・白い塊・飛沫・岸の泡を公開部品へ：** tidal-cove の internal を簡略化した公開版。tidal-cove の既定画像は変えない。
5. **新規（高い）：** 自動露出、水中の Snell 窓・全反射・光の筋、平面反射。区切り 1〜4 の後に優先度を決める。

各区切りで、B の写しを部品で置き換えた版を作り、比較の視点 1・2・5・7・9 を撮って元の B と並べる（画質の受理は Claude が画像で判断。機能動作を画質の合格の代わりにしない）。

## 区切り 1：見つけられるようにして、沿岸の水の作例を作る（2026-11-11、Claude の指示）

上の区切り案の 1 を行う。

1. まず、上の調査の事実（公開されているか、どの Target で動くか）を source で確かめ、違っていたら報告に書く。
2. SDK の作例「沿岸の水」を作る。既存の公開部品（波、水面の屈折・反射、水面に地形を映す反射、コースティクス、遡上・水の膜、泡）を `RenderAuthoringComposer` でつなぎ、浅い海と砂浜と太陽の Scene を、公開 SDK の範囲だけで組む（engine の internal や tidal-cove のクラスを使わない）。部品が公開 API だけでは組めない所は、無理に回避せず、具体的に何が足りないかを報告に書く。
3. 統合した source から隔離した場所へ SDK を出力し（公開しない）、その SDK で作例を Build・Cook・起動し、近景（水際）と全景を撮る。Native で確認し、WebGPU（browser-surface）で動くかを確かめて書く（動かなければ診断と理由）。
4. getting-started に「見た目の部品」の節（水・空・雲・霧・Bloom・FXAA・TAA の部品と最小の使い方、作例への道案内）を足し、Catalog に水・海・空・雲・霧・Bloom・TAA の項目を足す。各項目の未対応は具体的な診断を書く。
5. 既定の Forward template に AA が無いことを実際に確かめる。FXAA を既定で有効にした場合の画像の差と時間（ms）を測り、報告に書く。**template の既定はまだ変えない**（Claude が判断する）。
6. 報告：`artifacts/engine-visual-parts/stage1/report.md`（日本語、撮った画像のパスを含む）。最後のメッセージは `artifacts/engine-visual-parts-last-message-1.md` に、最後にだけ書く。**ここで止まる。**

## 守ること

- [GPU2 既定化](engine-gpu2-default-workorder.md) と同じ（契約・baseline・予算を緩めない、gpu.lock、dotnet の環境変数、共有 worktree・`cmp-*`・`sdk-cmp` に書かない、日本語の commit 題と Co-Authored-By）。
- branch は `origin/engine` から `codex/visual-parts`、worktree は既存の `artifacts/worktrees/engine-standard-parts` を再利用（`git switch -c`）。

## 区切り 1b：SDK の欠けた Shader を直し、沿岸の作例を動かす（2026-11-11、Claude の指示）

区切り 1 の報告（`artifacts/engine-visual-parts/stage1/report.md`、commit `7d2f1f0`／`b73d1a7`）を読んだ。文書と Catalog v94 は良い。沿岸の作例が動かない原因として、**公開 SDK に `geometry-validate.comp.spv`（と `resource-pack.comp.spv`）が入っていない**ことが分かった。これは SDK の配布の不具合で、compute geometry を使う SDK のゲームはすべて同じ所で止まるはず。先にこれを直す。

1. **SDK の配布の修正：** compute geometry の経路（`PipelineDevelopmentSession`／`GeometryComputeGpu`）が要求する Shader を、SDK の export が含めるようにする。ほかにも engine の source が要求するのに SDK に無い Shader があるか、要求する path の一覧と SDK の中身を照合して、全部書く（足すのは実際に公開 API から届くものだけ）。SDK の検査（manifest・integrity）にも入れ、欠けていたら export が具体的な診断で失敗するようにする。採用時の診断が `SPIRV_SIZE` だけで欠けた path を示さない点も、欠けた path を示す診断に直す（既存の診断コードの意味を変えない範囲で）。
2. **沿岸の作例を動かす：** 修正した私有 SDK で作例を Build・Cook・Native 起動し、近景（水際）と全景を撮る。作例側の `COASTAL_SDK_GEOMETRY_VALIDATOR_MISSING` の guard は、修正後の SDK では出ないことを確かめる（guard 自体は古い SDK 向けに残してよい）。
3. **残りの部品：** コースティクス・遡上・水の膜を公開 API でつなぐ。つなげない所は、何が足りないかを書く。波の時間更新（数十 frame の短い Camera 移動か時間経過）で、破綻やちらつきが無いかを見る。
4. **B の写しとの比較：** B の写し（`games/cmp-B-1/deliverables/source` を作業フォルダへ写す。`cmp-B-1` には書かない）の水を、この部品で置き換えた版を作れるなら作り、比較の視点 1・2・5・7・9 を撮って元の B と並べる。時間が掛かりすぎるなら、沿岸の作例の近景・全景だけでよく、B の置き換えは区切り 2 以降に回すと書く。
5. **WebGPU：** Bloom を除いた条件で、Browser の Compile・起動・画像まで進められるか試す。進めない所は診断と理由。
6. **FXAA：** 既定の `ForwardRenderer.CreateDefault` の経路に、FXAA を opt-in で足せるかを調べて、足せるなら足す（既定はまだ false のまま）。その経路の off／on で画像の差と GPU 時間を測る（区切り 1 の比較は別経路どうしだったため）。
7. 報告：`artifacts/engine-visual-parts/stage1b/report.md`（日本語、撮った画像のパスを含む）。最後のメッセージは `artifacts/engine-visual-parts-last-message-1b.md` に、**日本語で**、最後にだけ書く。**ここで止まる。**

## 区切り 1c：沿岸の作例を「海岸に見える」所まで持っていく（2026-11-11、Claude の指示）

区切り 1b の報告（`artifacts/engine-visual-parts/stage1b/report.md`、commit `8e26d1e`／`245f735`）と画像を見た。SDK の Shader の修正は良い。一方、作例の絵は海岸に見えない（黒い空、四角く切れた小さな水面、不透明な灰色の水、硬い岸、256×256）。**「部品はあるので見つけられれば良い」という調査の見立ては甘かった。** 部品が互いにつながらない所と、つなぐ手順の長さが本当の課題。これを具体的に潰す。

1. **部品がつながらない所を直す：** 遡上・水の膜が `SHADER_NATIVE_SIGNATURE`（FFT の位置は `Float3/None`、遡上は `Float3/WorldPosition`）で拒否される。位置の意味型を、公開 API で明示して渡せるようにする（検査を外すのではなく、作者が「これは World 座標」と宣言する形。どの空間かの契約を型で持つ）。同じ種類の不一致がほかの水の部品の組合せにないかも調べて、表にする。
2. **絵を海岸にする：** 出力は最低 1280×720。`AtmosphereSkyAuthoring` で空をつなぎ、水の反射の外側を定数でなく空の放射輝度にする。水面を画面の奥（水平線か地形の端）まで広げ、四角い切れ目を見せない。水を透明にして（屈折・吸収）、浅い所で砂が透ける。砂の地形は自然な起伏にして、水際の硬い線をなくす。遡上・水の膜・泡を水際につなぐ。コースティクスの寄与が弱い（最大 1/255）理由を調べ、受光面の接続を直す。
3. **作者の手間を数える：** 作例の行数と、自分で書いた「つなぎ」のコードの量を報告する。長い所は、部品の上の便利 API（例：`CoastalWaterPreset` のように 1 つの宣言で水・反射・泡・遡上がつながる形。公開の組み立て API の上に置く。内部の固定 Pass にしない）にまとめて、作例を短くする。
4. **既定 Forward の FXAA：** 区切り 1b の設計の課題（色資源の受渡し、GPU 同期、readback／表示、UI の順序、寿命、診断）を実装して opt-in を足す。同じ経路で off／on の画像差と GPU 時間を測る。既定はまだ変えない。
5. **WebGPU：** `surface-game` の Cook が FFT compute で始まる Plan を `GAME_COOK_PLAN_UNSUPPORTED` で拒否する。何を変えれば通るかを書く（この区切りでの実装は不要）。
6. 撮影：近景（水際、Camera を実際に近づけた native 等倍）、全景、短い Camera 移動。B の視点 1・2・5・7・9 のどれかと同じ構図を 2 枚以上入れて、元の B と並べる。**画質の受理は Claude が画像で判断する。**
7. 報告：`artifacts/engine-visual-parts/stage1c/report.md`（日本語、画像のパスを含む）。最後のメッセージは `artifacts/engine-visual-parts-last-message-1c.md` に、日本語で、最後にだけ書く。**ここで止まる。**

## 区切り 1d：海岸らしさの不足を原因ごとに直す（2026-11-11、Claude の指示）

区切り 1c の比較画像（`artifacts/engine-visual-parts/stage1c/final-compare-view1.png`、`final-compare-view2.png`）を見た。空が黒い・256×256 からは進んだ。意味型の宣言、FXAA の opt-in、SDK 固定 Shader の契約は良い。画質は未受理で、B とはまだ大きく離れている。次を原因ごとに直す。

1. **比較の条件：** 今回の撮影は t=0.367 秒で History が 12 frame、B は t=10 秒。泡と水膜は時間で育つ部品なので、まず同じ t=10 秒以上、History を十分進めて撮る。泡が弱い原因が時間不足なのか部品の設定なのかを、それで切り分ける。
2. **水の色：** 灰色の一番の原因を測って直す。深さに応じた吸収（Beer-Lambert）と散乱の色、浅瀬で砂が透けること、遠くで反射が空の色に近づくこと。水の不透明度、屈折の donor、反射の寄与を、それぞれ切って出した画像で確かめる。青緑に塗るだけの固定色で済ませない。
3. **水際の形：** 視点 1 の水際に、折れ線のような角がある。地形の格子の粗さか、地形の関数の形か、水膜の mask かを特定して直す。水際は滑らかな曲線で、波で前後すること。
4. **水平線の黒い線：** 遠くの黒い点線と黒い帯の原因を特定する（遠方の格子の穴、反射 trace の miss の色、depth の精度、法線の反復のどれか）。「可能性」で終わらせず、切り分けの画像か数値で示して直す。
5. **砂と空：** 砂は今の茶色の単色から、明るい色と、粒・起伏の見える detail へ。空は公開の部品の範囲で雲を入れる。既存の部品に無ければ、作者が書ける公開 API で作れることを示し、足りない口を報告する。
6. **波：** 同じ向きに平行に繰り返して見えないこと。FFT の spectrum と方向の広がりの設定を公開の入力で調整する。
7. **部品としての形：** 直した内容は、できるだけ作例の中の調整ではなく `CoastalWaterPreset` などの公開部品の既定値か option に入れる。作例の行数を区切り 1c（278 行）と並べる。
8. **対象外：** コースティクスの弱さ（区切り 1c で原因未特定）はこの区切りでは追わない。WebGPU も追わない。
9. **確認：** 1920×1080 の native 画像を B の視点 1・2 と並べる（t=10 秒以上）。近景へ実カメラを寄せた native 等倍画像と、短い実カメラ移動も出す。既定 template の画像が変わらないこと、資源回収を確かめる。変更に関係するときだけ GPU 時間を短く測る。画質は Claude が画像で判断するので、合格を宣言しない。
10. **報告：** `artifacts/engine-visual-parts/stage1d/report.md`（日本語）。最後のメッセージは `artifacts/engine-visual-parts-last-message-1d.md` に、日本語で、最後にだけ書く。**ここで止まる。** merge、push、SDK の公開はしない。
