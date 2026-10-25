# 作業指示書：砕波の頭の白波を「密度 × 泡テクスチャ × 泡専用照明」へ方式転換する

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。洗い波の泡の方式転換（[進捗](tidal-foam-texture-lighting-progress.md)、保存点 branch `codex/tidal-foam-texture` の tex6）に続く工程。ユーザー依頼：「砕波の頭の白波に移る」。

## 背景（Claude の調査）

- 現在の統合シーン（`TIDAL_SURF_PACKET=Continuous`、`TIDAL_SHORE_FOAM_INTEGRATION=1`、CoastSun）では、`Scene.cs` の `if (IntegratedShoreFoam) { ActiveBreakerFoam = false; ... }` により、旧来の砕波の泡 Mesh（BreakerFoamGeometry の閉じた shell 群）は描かれていない。
- 波頭の白さは主に水面の Material 側で作られている。`CoastalRecipe.cs` の whitewater／crest 関連（`WhitewaterCrestBirth`、`WhitewaterCrestRelief`、`WhitewaterCrestLobes`、`movingPacket.CrestFoam` など）と、Continuous crest の泡 coverage・照明（Pipeline／Signal・Color 側）が担っている。正確な経路は未確認なので、最初に特定すること。
- 最後に確認できた砕波の画像 `artifacts/ocean-crest-breakup/coastsun-v2/consumer/aureole-102.png`（2026-10-11 時点）では、波頭が「白い筒に灰色の縞模様（マーブル）」に見え、泡らしくない。洗い波の泡と同じ問題（模様が規則的・平坦な照明・形の切れ目）と見ている。現在の統合シーンで同じかどうかは未確認。

## 進め方

### 0. 現状の撮影と経路の特定（実装の前）

1. 保存点の Source（`assets/showcase/tidal-cove/`、tex6 反映済み）を基に、`artifacts/tidal-foam-shape-flow-20261015/run.ps1` と同じ仕組みで、砕波の候補 `candidate-brk0`（変更なし）を凍結する。
2. `-ShoreView Breaker`（波頭を横から見る既存の Camera）と `-ShoreView Scene`（全景）で、375 frame・`-CaptureEvery 1 -AnimationStep .04 -NoFreeCamera` の基準 run を撮る。波頭が白く崩れている時刻を5つ選ぶ（例：崩れ始め、最大、着水、泡の残留、次の波の前）。
3. 波頭の白い部分を作っている式を、Source とその時刻の画素から特定する。coverage の式、照明の式（鏡面反射・空の映り込み・Sun の色）、模様の元（周期関数・テクスチャ・lobe）、形（Geometry の高さ・lip・relief）を表にまとめる。実写との差（形、白さ、模様、透け）を、自分で画像を見て記録する。参照の実写は `artifacts/shoreline-quality-20261012/` の写真と、Web 上で自由に使える砕波の写真（出所を記録）を使う。

### 1. 波頭の泡を洗い波と同じ方式へ

- **照明**：波頭の泡を、洗い波と同じ泡専用の拡散照明にする。無彩色にした Sun ＋ Sky の拡散、wrap、局所 AO を使い、鏡面の環境反射は使わない。洗い波の泡の式（tex6 の `ShoreFoamIntegrationMaterial.cs`）を部品として共有できるなら共有する。白さの目標は洗い波の泡と同程度（芯 RGB 220〜235、彩度 ≤ .035）。
- **模様**：灰色の縞（マーブル）の元になっている周期的な模様をやめる。洗い波と同じ所有泡テクスチャ（R／B／A の多段 Worley）を、波頭の泡の密度で閾値化する。泡テクスチャの座標は波頭の表面の座標（流れに沿う parametric UV など既存のもの）を使い、新しい History／flow map は追加しない。
- **密度の分布**：崩れ始めの lip は密、波の前面を流れ落ちる部分は筋状、後方は網状に崩れるよう、既存の crest foam の強さ・年齢（あれば）で閾値を変える。
- **縁**：洗い波で効果のあった、半透明の縁と内部の濃淡（厚みに応じた alpha）を使う。
- 水の光学（屈折、色、反射）と波の形（Geometry）は変えない。

### 2. 比較

- 比較画像は `artifacts/breaker-whitewater-texture-20261025/compare/` に置く。選んだ5時刻で、**基準（変更なし）｜新版の2列**を作る。Breaker 視点の全景と、波頭の native 等倍 crop、Scene 全景を用意し、実写と新版を並べた1枚も作る。
- 数値：波頭の芯の平均 RGB と彩度、黒画素、白飛び。
- 自分で画像を見て、(a) 白さ、(b) 模様の自然さ（規則的な縞が消えたか）、(c) 縁と内部の濃淡、(d) 遠目での見え方、を「改善／変化なし／悪化」で正直に判定する。
- 中間の確認撮影は合計3回まで。本番は Breaker・Scene の各1回。明確な退行は、本番前に中間撮影で見つけること。

## 変えないもの・しないこと

- エンジン本体と 26 製品、Native32／nodes4096／resources8／1MiB shader／予算上限、History／Pass 数（EngineBuild0）。上限に当たった場合は式を整理する。それでも無理なら停止して報告する。
- 波の形（Geometry、lip の形状、packet の動き）、水の光学、洗い波の泡（tex6）、海・砂・空・Air・露出の見た目。
- 旧来の砕波の泡 Mesh（`ActiveBreakerFoam`）の再有効化。必要だと判断した場合は、理由とともに提案だけを書く。
- Emission で泡を光らせること、合格探しの大量撮影、git commit／branch 操作（保存点は結果を見てユーザーが判断する）。

## 確認（必要最小限）

- Live Compile の成功（警告・エラー数）、本番 run の failure／cleanupFailure なし、GPU 資源の正常回収。全旧 suite は不要。

## 成果物

- `plans/breaker-whitewater-texture-progress.md`：経路の特定結果の表、変更した式とファイル、比較の判定と数値、残る問題（次の候補：波頭の立体的な roller、飛沫、着水の泡）。
- AGENTS.md の先頭に 3〜5 行の要約（未受理と残務を明記）。
- 最終報告（last-message）：特定した経路、変更点、比較画像のパス、判定、数値。
