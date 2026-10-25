# 作業指示書 v2：roller の Shader を軽くして 1MiB に余裕を持って収め、比較まで進める

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。前工程は [v1 作業指示書](breaker-roller-workorder-v1.md)と[進捗](breaker-roller-progress.md)。ユーザー指示：「roller の Shader を軽くして（水面の補間を共通化、近傍は Position だけ、Normal は中央だけなど）1MiB に余裕を持って収め、同じ停止条件で比較まで進めて。」

## 前工程の結果

- `candidate-roller1` の Geometry0（`shoreEulerianGeometry0`）の SPIR-V が 1,050,056 byte で、1MiB（1,048,576 byte）を 1,480 byte 超過し、package 読込で拒否された。2,701 nodes／Native30／資源4（基準 748／18／1）。
- 原因の推定：3 つの近傍それぞれで水面の Position と Normal の補間・REST 曲線を丸ごと作っていること。旧来の洗い波の二出力の式と roller の式を両方とも最後まで計算してから選んでいること。byte の内訳は未測定。

## やること

### 1. 容量の内訳を測る（軽量化の前に短く）

- roller1 から部分ごとに外した試作を Cook して、SPIR-V の byte への寄与の大きい部分を特定する（例：近傍 3 点の補間、Normal、REST 曲線、roller の断面生成、洗い波の旧式）。Cook だけで、GPU 撮影は行わない。結果を表にする。

### 2. 軽量化（ユーザー指定の方針を中心に）

- **水面の補間を共通化**：水面 Buffer からの三角形の選択と重みの計算を、1 つの helper（Native または共通関数）にまとめ、近傍ごとに同じコードを展開しない。
- **近傍は Position だけ**：前方・接線の基底を作るための近傍は Position だけを読み、Normal は中央の 1 点だけで補間する。
- **REST 曲線と anchor の共通化**：REST 曲線、位相、seed の計算を 1 回にする。
- **分岐**：頂点が洗い波の範囲か roller の範囲かで、どちらか一方だけを計算するようにする（両方を最後まで計算して選ぶ形をやめる）。ただし、未拡張の Shader で水面 sample が未使用として落ち、sampler metadata の共有が崩れないこと（3 つの泡 Geometry Shader の Uniform 共有 1 件を保つ）を確かめる。
- 目標：Geometry0 の SPIR-V を **約 900KB 以下**（1MiB に対して 10% 以上の余裕）にする。他の Geometry Shader と材質の Shader も 1MiB に対して余裕があることを確認する。
- 見た目の仕様（v1 作業指示書の「実装の要点」）は変えない。軽量化で roller の形の作り方を変えた場合は、変えた点を記録する。

### 3. 停止条件（v1 と同じ）

- Compile で、材質と Geometry が Native32／nodes4096／resources8、各 Shader 1MiB 未満、Mesh 上限、数値 256MiB、作者 Pass 29／History 5 に収まること。
- 撮影用を含む合成 Graph で、資源 ≤128、Pass ≤64 であること。可能なら完全な Graph 一覧を保存する。
- 129 での拒否、metadata 共有の分裂、Shader 上限の超過が出たら、失敗の原本を保存して止め、報告する。上限を上げたり、洗い波を削ったりして通さない。
- 軽量化の試行（Cook のみ）は何回でもよいが、GPU を使う撮影の回数は下の比較の範囲に限る。

### 4. 比較（v1 作業指示書の「比較」と同じ）

- Breaker と Scene の固定 Camera（1920×1080、`-AnimationStep .04`、同じ History 初期条件）で各 375 frame を本番として 1 回ずつ撮る。中間の確認撮影は合計 3 回まで（Breaker 65／90 付近）。
- 時刻 40／65／90／120／180 で、**基準 brk0｜砕波 v3｜roller の 3 列**（Breaker 全景、roller 区間が入る波頭の native 等倍 crop、Scene 全景）。実写と並べた 1 枚。保存先は `artifacts/breaker-roller-20261025/compare-v2/`。
- 代表の短い連続区間（例：frame 55〜100）の連番縮小シート。洗い波の近景 166 と、変更範囲外の全 6 tile の先頭頂点・index の一致の確認。
- 数値：roller の芯の RGB と彩度、黒画素、白飛び、資源数／Pass 数、各 Shader の nodes／Native／SPIR-V size（軽量化前後）、GPU stage 時間（目安）。
- 自分で画像を見て、(a) 立体感、(b) 水面との接続、(c) 白さ、(d) 形の自然さ、(e) 出現・消退、(f) Scene 全景での見え方、を「改善／変化なし／悪化」で正直に判定する。

## 変えないもの・しないこと

- エンジン本体と 26 製品、全上限、波の形、水の光学、洗い波の泡、海・砂・空・Air・露出。
- 飛沫、全幅への拡張、着水の泡の注入、Emission、合格探しの大量撮影、git commit／branch 操作。

## 確認（必要最小限）

- Live Compile の成功（警告・エラー数）、本番 run の failure／cleanupFailure なし、GPU 資源の正常回収。

## 成果物

- `plans/breaker-roller-progress.md` に「v2 工程」の節を追記する（容量の内訳表、軽量化の内容と前後の数値、停止条件の結果、比較の判定と数値、残る問題、次の提案）。
- AGENTS.md の該当要約を更新する。
- 最終報告（last-message）：容量の内訳と軽量化の結果、停止条件の結果、比較画像のパス、判定、数値。
