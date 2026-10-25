# 作業指示書：水際の洗い波の泡を「密度場＋泡テクスチャ＋泡専用照明」へ方式転換する

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。ユーザー依頼：「泡の方式転換で進めて。まず水際の洗い波の泡から、固定Cameraの近景・遠景で旧版と比較して。」

## 背景と診断（実画像で確認済み）

対象は Tidal Cove の水際の洗い波の泡（ShoreFoamIntegration、最新採用候補 `artifacts/tidal-foam-shape-flow-20261015/candidate-v12`）。約50回の工程で形状（Mesh の形・孔・接触）を調整してきたが、見た目は頭打ちになっている。旧近景 `near-v12-motion/consumer/aureole-166.png` と実写 `artifacts/shoreline-quality-20261012/reference-pexels-waterline.jpg` を比較した欠陥は次の4つ。

1. **泡が白くない（最重要）。** 奥の面が青いシートに見える。`ShoreFoamIntegrationMaterial.cs` は泡を通常の PBR（`MaterialLighting.Direct` ＋ `MaterialEnvironment.Radiance`、BaseColor .84）で照らしている。さらに `tidalIntegratedFoamWetRoughness` で、opacity が低いほど roughness を 0.16 へ下げている。そのため薄い泡が空を鏡面反射して青くなる。本物の泡は多重散乱する白い拡散体であり、視線方向によらず明るい。
2. **模様が均一なヒョウ柄。** `FoamMicroSurface` の 48／173 cells/m の丸孔 Voronoi が全面に同じ大きさで並ぶ。実写にある密な芯、流れ方向に伸びた筋、レース状の縁、大小の混在が出ていない。
3. **長方形の区画の境界が見える。** 近景の奥右（画素 x≈1360〜1750, y≈450〜470）に直線の縁がある。field atlas の UV clamp（`shoreFoamCurrentUv` の範囲外）か、tile Mesh の境界が露出していると推定する。未確定なので原因を特定すること。
4. 遠景では泡がほぼ見えない（細い白片だけ）。今回は 1〜3 を主対象とし、4 は観察と記録だけ行う。

## 方針（方式転換の中身）

形状の作り込みではなく、**見た目を「泡の量の場 × 泡テクスチャ × 泡専用照明」で決める**方式へ切り替える。海や波を描く一般的なゲームの手法に合わせる。

### A. 泡専用の照明（最優先）

- 泡の radiance を専用式にする。`MaterialEnvironment.Radiance` の鏡面環境反射は使わない（使う場合も寄与を ≤5% に抑える）。
- 推奨形：`albedo(≈0.90〜0.95, わずかに暖色寄りの白) × [ Sun放射照度 × wrap lambert(wrap≈0.4〜0.5) × Shadow ＋ Sky拡散放射照度(法線上半球) ]`。
- 厚み・密度による自己遮蔽として、薄い所は明るく、厚い芯の谷は少し暗くする。暗くしすぎて灰色にしない。
- 薄い泡の roughness を 0.16 へ下げる処理は撤去する。鏡面の照り返しが必要なら、濡れた薄膜の微小な寄与だけを別に足す。
- 透過する部分は下の水の色を「透かす」のではなく、coverage（alpha）で表す。premultiplied 合成は維持する。

### B. 泡テクスチャによる coverage（模様の置き換え）

- 丸孔 Voronoi の `FoamMicroSurface` を、**作者側 C# で決定論的に焼いた tileable 泡テクスチャ**に置き換える。owned Texture を Material Binding で渡す。
  - 推奨は 256×256 RGBA8＋mip（約 340KB）。既存の保存・Texture 予算に収まる解像度を選び、上限は引き上げない。
  - R＝泡の「高さ／閾値マップ」：大小の Worley（例 3 octave）＋domain warp した fbm を合成し、密な塊・中間の網・細かい気泡が混ざる分布にする。
  - G＝細かい気泡の陰影（法線や明暗の微細 detail）。
  - B＝別位相の variant（2 層ブレンドの継ぎ目隠し用）。
  - 外部画像や AI 生成画像を使う場合は、出所・tileable 化・linear 取り込みを記録する。基本は C# の決定論的生成を使う。
- **coverage の決め方**：`coverage = smoothstep(t - w, t + w, R)`。閾値 t は密度 C から決め、C が高いほど t を下げる（ほぼ全面が泡）。C が低いほど t を上げ、高い山だけが残って網やレースになる。w は screen footprint（ddx/ddy）で決め、AA を維持する。これで「密な芯→網→散在する気泡」が密度に連続してつながる。
- **サンプリング座標**：既存の流送 material chart（chart0／chart1 とその confidence、2 層の重み）をそのまま UV として使う。流れによる伸長・圧縮はテクスチャの伸びとして自然に出る。テクスチャ用に新しい flow map や History は追加しない。
- 2 スケール（例：約 0.6m 周期と約 0.17m 周期）でサンプルして合成し、タイル反復を隠す。

### C. 長方形の区画境界の修正

- 欠陥 3 の原因を特定して修正する（atlas 範囲外での coverage を 0 に落とす、tile 境界の支持を連続させる、など）。原因と修正内容を記録する。

### 変えないもの

- 流送 State（C／M／age、二つの連続 q 場、epoch）、64m 沿岸・6 tile、Geometry の seat／接触検査、primitive guard は v12 のまま維持する。今回の変更は Material 側（＋必要なら C の修正）に限定する。
- エンジン本体、26 runtime 製品、Native32／nodes4096／resources8／1MiB shader／予算上限は変更しない（EngineBuild0）。作者側だけでは不可能な制約に当たったら、上限を上げずに停止し、具体的な診断を報告する。

## 手順

1. `candidate-v12` を複製して新候補 `candidate-tex1` を作る（`freeze.py` など既存の凍結手順を使い、receipt と SHA を記録する）。旧候補と既存 run は上書きしない。
2. A→B→C の順に実装する。A だけを入れた中間候補（`candidate-tex0-lighting`）でも近景 1 回分を撮り、照明だけの効果を記録する（短くてよい。frame 99／166 だけでも可）。
3. 最終候補で、旧版と同条件の固定 Camera 実行を行う。
   - 近景：`& artifacts/tidal-foam-shape-flow-20261015/run.ps1 -Name near-tex1-motion -Stage candidate-tex1 -ShoreView Close -Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera`
   - 遠景：同じ条件で `-ShoreView Overview`、`-Name far-tex1-motion`
   - GPU run は一度に一つ。
4. 比較画像を作る。旧 `near-v12-motion`／`far-v12-motion` に残る frame（99, 166, 232, 299, 365）と同じ frame について：
   - 旧｜新の左右並べ（native 1920×1080 をそのまま、または 960 幅へ縮小して並べる）を `artifacts/tidal-foam-texture-20261025/compare/` に置く。
   - 近景は泡部分の native 等倍 crop（例 (400,350)〜(1424,990)）も旧新で並べる。
   - 実写参照と並べた 1 枚も作る。
5. 新 run の PNG は比較用の 5 frame（＋必要な代表）だけ残し、残りは削除する。GIF を作る場合は解析用の一時ファイルとし、Git に入れない。
6. 自分で画像を見て、欠陥 1〜4 それぞれについて「改善／変化なし／悪化」を正直に記録する。数値検査の成功を画質の合格に読み替えない。

## 確認（必要最小限）

- 対象 Build／Live Compile の成功（警告・エラー数）。
- 近景・遠景の 375 frame が failure／cleanupFailure なしで終了すること。GPU 資源の正常回収。
- 不正な候補を渡したとき旧状態が保持される確認は、既存の仕組みの範囲で 1 回でよい。新しい拒否 fixture は作らない。
- 全旧 suite の回帰、他 Runtime／SDK、長期性能は不要。GPU 時間は代表 1 回の目安だけ記録してよい（安定 60FPS は主張しない）。

## 成果物

- `plans/tidal-foam-texture-lighting-progress.md`：変更内容、照明の式、テクスチャの生成法、境界不具合の原因、比較結果（欠陥ごとの判定）、残る問題、次の提案。
- `artifacts/tidal-foam-texture-20261025/`：候補の凍結 receipt、比較画像、短い README。
- AGENTS.md の先頭に 3〜5 行の要約を追記する（既存形式に倣い、未受理・残務を明記）。
- 最終報告（`-o` で指定する last-message）：何を変えたか、比較画像のパス、欠陥ごとの判定、残る問題。

## しないこと

- git commit／branch 操作はしない（ユーザーが別途判断する）。
- Geometry の形状調整、孔の追加 Mesh 化、新しい History／Pass の追加、エンジンの上限変更はしない。
- 合格を探すための大量撮影はしない。明確に悪化した場合は記録して、A だけの版や修正版で 1 回だけやり直してよい。
