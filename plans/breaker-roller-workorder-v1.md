# 作業指示書：砕波 roller の最初の工程（案 C、沖岸 4m の一片、飛沫なし）

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。設計は [breaker-roller-design.md](breaker-roller-design.md)。ユーザー指示：「推奨案 C の最初の工程で、沖岸 4m の roller 一片を実装して。飛沫なしで、Breaker と Scene の固定 Camera で比較して。」

## 範囲

設計書の「8. 最初の実装工程と判定」の 1〜5（と 6 の洗い波の保持確認）を行う。飛沫は作らない（予約 slot は life0 の非表示 placeholder でよい）。比較は静止 5 時刻と、代表の短い連続区間だけ。

基準：現在の作業ツリー（砕波 v3 の `Pipeline.cs`、洗い波 tex6）と 26 製品。新候補は artifacts 内のコピー（`candidate-roller1` 系）で作り、assets と製品を直接変更しない。

## 実装の要点（設計書 7 章に従う）

- 洗い波の泡 Geometry の 1 pair だけを、設計書の表の寸法へ伸ばす（Mesh 65,024 頂点／196,212 index、roller 48 ring × 8 断面＝384 頂点）。同じ pair のもう片方も寸法を揃え、未使用の末尾は有限・単位 Normal の非表示 placeholder にする。
- 既存の洗い波の頂点（先頭 64,512）と index（先頭 193,536）は、旧来の式で同じ値を生成する。間引き・置き換えはしない。
- roller の位置：CPU は位相・固定 seed・REST の範囲だけを決める。最終の位置と Normal は、同じ frame の実際の水面頂点（`OceanGeometryComposition`）を、`SampleRenderedSurface` と同じ三角形・重みで GPU で補間して得る。1 frame 遅れの位置は使わない。
- 3 つの泡 Geometry Shader すべてに、同じ順序・extent・filter で水面 Buffer の sample を宣言し、不変 sampler metadata の共有（Uniform 1 件）を保つ。author Uniform や HistoryClock は足さない。
- 形：一様な白い管にしない。lobe と局所 collapse に従って、太さ・上下の偏心・断面の角・切れ目を変える。半径は初期 6〜12cm 程度。seed は REST の区間と周期番号で固定する。消えるときは連続 alpha と断面の縮小で行う。崩れの位相（立ち上がり・最大・消退）に合わせて出し入れする。
- 材質：同じ Material Program に roller 専用の分岐を足す（新頂点だけ `UV.x = −1 − H` などの明示 tag。tag をまたぐ三角形は作らない）。roller では水際の接触 gate を通さず、厚みからの連続 alpha、法線重みの三面投影で同じ所有泡テクスチャを読む。照明は泡専用の拡散照明（無彩色 Sun／Sky、wrap、AO）。Emission と鏡面の環境反射は使わない。芯 RGB 220〜235 を目標にする。
- Geometry の bounds を roller の半径分広げる。
- 追加の History、Motion attachment、透明深度 Pass は作らない。

## 停止条件（守ること）

- Compile で、材質と Geometry が Native32／nodes4096／resources8、各 Shader 1MiB 未満、Mesh 上限、数値 256MiB、作者 Pass 29／History 5 に収まること。
- 撮影用を含む合成 Graph で、資源 ≤128、Pass ≤64 であること。可能なら完全な Graph 一覧を取得して保存する。
- 129 での拒否、metadata 共有の分裂、Shader 上限の超過のどれかが出たら、失敗の原本を保存して止め、原因と回避案を報告する。上限を上げたり、洗い波を削ったりして通さない。

## 比較

- 停止条件を通過した後に、Breaker と Scene の固定 Camera（1920×1080、`-AnimationStep .04`、同じ History 初期条件）で、各 375 frame を本番として 1 回ずつ撮る。中間の確認撮影は合計 3 回まで（Breaker 65／90 付近）。
- 時刻 40／65／90／120／180 で、**基準（変更なしの brk0）｜砕波 v3｜roller1 の 3 列**を作る（Breaker 全景、波頭の native 等倍 crop、Scene 全景）。roller がある 4m の区間が分かるように、crop の位置を選ぶ。実写と並べた 1 枚も作る。保存先は `artifacts/breaker-roller-20261025/compare/`。
- 代表の短い連続区間（例：frame 55〜100）を連番の縮小シートにして、出現・最大・消退のつながり、水面との隙間・貫通、急な消失を確認する（GIF は作らない）。
- 洗い波の近景 166 が変わっていないことと、変更範囲外の全 6 tile の先頭頂点・index が一致することを確認する。
- 数値：roller の芯の RGB と彩度、黒画素、白飛び、資源数／Pass 数、Shader の費用（nodes／Native／SPIR-V size）、GPU stage 時間（PNG 連続撮影を外した代表条件で短く。目安でよい）。
- 自分で画像を見て、(a) 立体感（塊の厚みが出たか）、(b) 水面との接続（隙間・貫通・浮き）、(c) 白さ、(d) 形の自然さ（白い管の反復、切れ目）、(e) 出現・消退の自然さ、(f) Scene 全景での見え方、を「改善／変化なし／悪化」で正直に判定する。

## 変えないもの・しないこと

- エンジン本体と 26 製品、全上限、波の形、水の光学、洗い波の泡、海・砂・空・Air・露出。
- 飛沫、全幅への拡張、着水の泡の注入、Emission、合格探しの大量撮影、git commit／branch 操作。

## 確認（必要最小限）

- Live Compile の成功（警告・エラー数）、本番 run の failure／cleanupFailure なし、GPU 資源の正常回収（producer／consumer／共有 handle／History）。

## 成果物

- `plans/breaker-roller-progress.md`：実装した契約（寸法、tag、sample 共有）、Compile と資源の結果、比較の判定と数値、残る問題、次の提案（全幅化、飛沫、着水）。
- AGENTS.md の先頭に 3〜5 行の要約（未受理と残務を明記）。
- 最終報告（last-message）：停止条件の結果、資源／Pass 数、比較画像のパス、判定、数値。
