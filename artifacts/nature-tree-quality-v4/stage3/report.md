# 樹木品質 v4・Stage 3（2026-10-28）

## 結果

Stage 2 の主枝→小枝、垂れ、各段の内側房、先細りの梢、木ごとの描画上の高さ・太さ・傾き・色の差を保持した。Vulkan の初回遠景が v3 比 +19.52% だったため、保持側の小房を４三角形から２三角形のねじれ面へ簡略化し、近距離の詳細房は中央で曲げた４三角形を維持した。色 palette は８から３種類に整理。既存の unit-height mesh 半径 .30 を超えた頂点は .298 内へ収めた。既存予算・baseline・閾値は変更していない。

木28の `tree-close` 樹冠は v3 **210,245 px**、Stage 2 **253,257 px**、削減後 **247,632 px**。削減後も v3 比 +17.78%。既存 v2 記録は232,122 px。v3 と最終 v4 は同じ公開 SDK `4395764`、同じ camera／GPU／runtime／照明・露出・時刻で撮影した。各側1920×1080・Tick0・Historyなし。v2 は今回再撮影していない。樹冠画素は見た目の合否ではない。

| prototype | v3 三角形／木 | Stage 2 | 最終 v4 保持／詳細／幹 | 最終合計 | v3 比 |
|---|---:|---:|---:|---:|---:|
| 0 | 415 | 1,696 | 690／216／100 | 1,006 | 2.42倍 |
| 1 | 433 | 1,768 | 726／216／100 | 1,042 | 2.41倍 |
| 2 | 421 | 1,720 | 702／216／100 | 1,018 | 2.42倍 |

Stage 1 の２倍目安は超える。内側の遮蔽房と梢、近景の曲げ詳細を残したためであり、下記の Chrome 遠景の費用未達も残る。指定の「削減後の再測定は一度」を守り、追加の測定で結果を置き換えていない。

## 最終比較（左 v3／右 v4）

- [near](comparison-near.png)／[middle](comparison-middle.png)／[far](comparison-far.png)
- [window-move](comparison-window-move.png)／[tree-close](comparison-tree-close.png)／[tree-side](comparison-tree-side.png)
- 24 Present の [00](comparison-move-00.png)／[06](comparison-move-06.png)／[12](comparison-move-12.png)／[18](comparison-move-18.png)

木28の２ camera は root から水平７m。移動は同じ横移動で Tick `3 × frame`。v3 と v4 は別 process で Capture したが、同一 SDK の engine DLL ７本は同 byte。詳細は [v3条件](conditions-v3.json)／[v4条件](conditions-v4.json)。

## GPU stage 時間

各製品の初期化後10秒、Tick0、同一 process・同一近遠 camera、warmup 4／12 sample。GPU clock・温度・背景負荷は固定していない。値は中央値／p95 ms、全 frame 時間ではない。

| A/B | v3 近景 | v4 近景 | 近景差 | v3 遠景 | v4 遠景 | 遠景差 |
|---|---:|---:|---:|---:|---:|---:|
| Vulkan／CoreCLR・初回、RTX 4070 Laptop 1920×1080 | 2.653／9.535 | 2.948／59.427 | +11.13% | 2.342／2.525 | 2.799／3.019 | +19.52% |
| Vulkan／CoreCLR・削減後１回 | 2.658／61.169 | 2.766／2.999 | +4.09% | 2.385／2.530 | 2.502／2.641 | +4.88% |
| Chrome／WebGPU・削減後１回、Intel gen-12lp 880×424 | 13.304／14.025 | 12.190／14.877 | -8.37% | 12.059／12.321 | 16.384／16.646 | **+35.87%** |

Chrome 遠景は +15% 目安を超え、未達として残す。同条件の主な pass 中央値は shadow 3.080→5.177 ms、common-gbuffer 3.146→4.719 ms、lighting 2.753→2.818 ms。GPU clock と負荷は固定しておらず、変化の全量を形状だけに帰属しない。後続の CPU 検証後と追加10秒後の補助値は初期10秒条件と異なり、表の測定値へ置換していない。[費用要約](cost-summary.json)。

初回 Stage 2 の v4 Scene は **7,229,612 byte** で既存 4,194,304 byte／16 chunk 上限を超え、Scene 検査が拒否した。したがって初回 v4 の Chrome A/B は開始できず、値はない。削減版は **3,992,680 byte**。初回の Vulkan 値と、上限・半径検査および Wasm 長い path／ドライブ表記の失敗は [失敗要約](failure-summary.json) に記録し、許容値を変更せず修正した。

## 検証と保持

- 公開 SDK `4395764` から v3、次に v4 を追加した source-free 検証 SDK。旧 payload 1,491件を同 byte で保持し、v4 15件を追加。従来 v1／v2／v3 preset 45ファイルは旧 v3 SDK と同 byte。旧 Sample と engine source の Git 差分なし。[SDK payload](sdk-payload-summary.json)
- 生成ゲームの CoreCLR／NativeAOT／Wasm は各 Host31／Scene111条件。Windows 両 runtime は各180 Present、renderer 544／544・handle 9／9。GPU 草18,432候補の CPU 参照、移動重複24,320 root、frustum一致・拒否時保持を確認。実 Chrome headless は描画23＋Scene111、終了 GPU資源0・audio closed。[確認要約](verification-summary.json)
- v3 と v4 の全63木 record・草 Population canonical と全 root 固定を CPU 比較。最終形状は代表４時刻の root・culling bounds と退化なし、旧半径制約、弯曲した詳細房を確認した。[population](population-audit.json)／[v4条件](conditions-v4.json)
- v4 用生成・追加 SDK・検証スクリプトを追加し、通常 SDK export に preset を接続。試遊入口は今回の検証済み製品を参照する。所有した `N:` は解除、既存 `V:` は保持。解除後も３ runtime の製品存在・SDK binding と PowerShell 構文を確認した。[入口](play-entry-summary.json)

## 観察・仮説・未確認

**観察**：近景の大きい板は小房へ分かれ、幹周りと梢の量感は v3 より増えた。一方、tree-side の梢下に明るい平面、tree-close の左下に離れて見える房が残る。葉裏は暗く、平面・尖り・穴、遠景の似た段構造も残る。１回の削減後 Capture を目視し、全体の色を変えるだけでは２箇所を安全に個別修正できないため、追加の見た目変更は行っていない。

**仮説**：少数の大きい card の投影、房同士の遮光、単純な葉裏光と３ prototype の反復が違和感に寄与する可能性がある。要因の寄与は未分離。

写実品質、連続した風・ちらつき、全 frame 60 FPS、他 OS／GPU、全旧 suite・clean clone／CI は未受理・未確認。v4 の `--restart-state` 診断に出す `CodeVersion` 文字列は v3 由来のままで、描画や Population の version ではないが表示識別の修正を残す。NativeAOT／Chrome の成功済み確認は繰り返していない。push・engine merge・SDK公開は行わない。
