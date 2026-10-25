# 作業指示書 v2：砕波の白波 — 未使用資源を外して枠を作る（不足時は Shader 内の泡模様）

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。前工程は [作業指示書 v1](breaker-whitewater-texture-workorder.md)と[進捗](breaker-whitewater-texture-progress.md)。ユーザー指示：「統合シーンで使われていない資源を探して外し、空いた枠で波頭の泡テクスチャを使って。足りなければテクスチャなしの Shader 内の泡模様で作って。エンジンの上限は変えない。」

## 前工程で分かったこと

- 統合シーン（Continuous ＋ 洗い波の泡統合、CoastSun）では、`Pipeline.cs` の `WaterSurfaceAppearance → FoamCoverageWithVisibility → FoamAppearance` が冒頭で coverage 0 を返す。そのため波頭の白波はまったく描かれていない（基準 run の Breaker／Scene 各 375 frame で確認済み）。
- 候補 brk1／brk2 は、波頭の coverage を `IntegratedBreakerCoverage` へ接続し、泡専用の拡散照明を付けたもの。泡テクスチャを水面の描画に加えたことで、合成 Graph が `resourceCount=129 / resourceLimit=128`（passCount 57／64）になり、描画前に拒否された。
- この上限（128）は変えない。

## やること

### 1. 統合シーンで使われていない資源の棚卸し

- brk2 の合成 Graph（拒否されたもの）と、基準 brk0 の合成 Graph の資源一覧を出す（名前、種類、所有者、どの Pass が読み書きするか）。既存の Inspect／診断出力で取れる範囲でよい。
- 統合シーンで**実際には効いていない**資源を特定する。候補の例：
  - 統合時は coverage 0 で使われない旧泡模様（`ShoreFoamPattern`、旧 `ActiveFoamRadianceRelief` の textures など）。
  - `ActiveBreakerFoam`／`OpaqueShoreFoamClumps` を無効にした後も、Graph に登録されたまま残っている資源（足跡 field、landing state、contact など）。
  - 同じ内容を別名で二重に登録している Texture／Buffer。
- 「使われていない」の根拠は、読む Pass がない、読んでも結果に寄与しない（係数 0 などの経路）、のどちらかを Source から示す。
- 外すのは**統合シーンの構成でだけ**とする。統合しない構成（`TIDAL_SHORE_FOAM_INTEGRATION=0` など）では従来どおり登録する。条件分岐で Graph に入れないようにする。

### 2. 枠ができた場合：波頭の泡テクスチャ

- 外した資源で 1 つ以上の枠ができたら、brk2 の方式（洗い波と同じ所有泡テクスチャ、泡専用の拡散照明、密度による閾値化、半透明の縁）で波頭の白波を作る。
- 可能なら、洗い波の泡と**同じ泡テクスチャの内容**を使う。資源の共有ができない場合は、同じ生成関数から作った別の資源でよい。

### 3. 枠が作れない場合：Shader 内の泡模様

- テクスチャを使わず、Shader の中で泡模様を計算する。洗い波のテクスチャ生成と同じ考え方で、整数 hash の Worley を 2〜3 段、domain warp を加える。追加の資源は 0 にする。
- 費用の上限（Native32／nodes4096／1MiB shader）を守る。超える場合は段数を減らす。画質と費用のバランスを記録する。
- 遠景では計算を省いて平均 coverage へ戻す（LOD／footprint で切り替える）。ちらつきを出さない。

### 4. 共通の見た目の目標

- 波頭が崩れ始める lip 付近は密な白、前面を流れ落ちる部分は筋状、後方は網状に崩れること。
- 白さは洗い波の泡と同程度（芯 RGB 220〜235、彩度 ≤ .035）。鏡面の環境反射と Emission は使わない。
- 縁は半透明に移り変わること。灰色の縞（マーブル）や規則的な模様が出ないこと。
- 白波の出る位置・時刻が、波の形（崩れ）と合っていること。崩れていない滑らかな波面に白が乗らないこと。

## 実行と比較

- 中間の確認撮影は合計 3 回まで（Breaker の 65／90 frame 付近）。本番は Breaker・Scene の各 1 回、`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera`。
- 前工程と同じ 5 時刻（40／65／90／120／180）で、**基準 brk0｜新版の 2 列**を作る（Breaker 全景、波頭の native 等倍 crop、Scene 全景）。実写と並べた 1 枚も作る。保存先は `artifacts/breaker-whitewater-texture-20261025/compare-v2/`。
- 数値：波頭の芯の平均 RGB と彩度、黒画素、白飛び。資源の数（外す前と後、新版）、Pass 数、Shader の費用（nodes／Native／SPIR-V size）。
- 自分で画像を見て、白さ、模様の自然さ、縁、崩れとの対応、遠目の見え方を「改善／変化なし／悪化」で正直に判定する。
- 洗い波の泡（tex6）の見た目が変わっていないことを、近景 166 の 1 枚で確認する（外した資源の影響がないこと）。

## 変えないもの・しないこと

- エンジン本体と 26 製品、資源数 128／Pass 64／Native32／nodes4096／resources8／1MiB shader などの上限（EngineBuild0）。
- 統合しない構成の挙動。波の形、水の光学、洗い波の泡（tex6）、海・砂・空・Air・露出。
- Emission で光らせること、合格探しの大量撮影、git commit／branch 操作。

## 確認（必要最小限）

- Live Compile の成功（警告・エラー数）、本番 run の failure／cleanupFailure なし、GPU 資源の正常回収。
- 統合しない構成が従来どおり Compile できること（Compile のみ、1 回）。

## 成果物

- `plans/breaker-whitewater-texture-progress.md` に「v2 工程」の節を追記する（資源の棚卸し表、外した資源と根拠、採った方式（テクスチャ／Shader 内）、変更した式とファイル、数値、判定、残る問題）。
- AGENTS.md の該当要約を更新する。
- 最終報告（last-message）：外した資源、採った方式、比較画像のパス、数値、判定。
