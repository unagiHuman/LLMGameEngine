# 岸際一本の泡：丸棒・近景網・接触と性能

2026-10-15。[前工程](shore-foam-optical-fracture-progress.md)の独立 ShoreFoamLab を継続。[実写比較台帳](../spec/shore-foam-detail-perf-reference.md)。旧 Tidal への全景統合、沿岸部品化、自動画像修正は今回の完了条件に含めない。

## 画質の変更と判断

| 対象 | 実装 | 実画像での判断 |
| --- | --- | --- |
| 大きい塊の丸棒感 | 同じ出生 chart と輪郭を維持し、先端の高さを低い saddle と不等な盛り上がりへ変更。全体を薄く潰す方法は使わない。 | 長い一様な円管は弱まった。密な白 body はまだ雪・クリーム／ゴム状に滑らか。 |
| 拡大時の網模様 | 二帯域の nearest-site Voronoi 線網を廃止。各帯域 4 個の bounded cap、位置／半径の揺らぎ、細帯域 0.4rad 回転、帯域ごとの footprint 平均化へ。光学 H／rho は Geometry の値を維持。 | 太い polygon wire と v1 の格子は弱まった。白い丸斑点が近景に残り、実写の密な小泡接触網は未達。 |
| 微細材質 | unresolved な帯域を Normal／色／光学占有へ共通に filter。最大 micro 高さ proxy 0.70→0.20mm、色の明暗差を縮小。 | v2 の硬い白粒／茶色い谷は弱まった。個々の気泡を解く方式ではない。 |
| 水との接触 | 3mm 水深下限と patch 外の段差を除き、先端から 8cm で連続した水深 taper。泡の座面 bias を 0.3mm へ下げ、同じ実水面を参照。水の反射／opacity も実 depth で fade。 | 水際の硬い浮き境界は局所改善。広い灰青の平滑水と、湿った孔縁・反射水路の一体化は残る。 |

白さの近似は `A=1-exp(-1050*rho²*H*C)`。H は頂点 UV の canonical 光学厚みで、micro の見かけの凹凸と区別する。micro chart は world-XZ から material travel を引く移流近似であり、変形する Guide と厳密に一致する気泡追跡ではない。透明 Water／Foam は一つの Premultiplied mesh を depth sort する従来契約を保持し、交差三角形・急な Camera 移動の 1 frame 遅延という限界も維持する。

実写写真と Pexels 4107141 の 2／7／12 秒を直接観察した。撮影光、物理尺度、Camera、流速は一致しないため、RGB 差や物理速度の一致は認定しない。v1 の格子、v2 の強い白粒は不採用。最終 v3 だけを近景・局所接続・横視点で確認し、丸棒／線網の弱化、水際 taper、局所切断の維持を受理した。参考品質は未完。

## CPU のボトルネックと改善

主負荷は毎 clock の CPU 再 meshing。砂生成と透明 mesh の配列割当も重複していた。

- distance-only の評価から不要な高さ／密度計算を外す。
- grid 列で同じ Front を共有し、隣接三角形で同じ交差 edge の 9 回二分探索を再利用する。
- 砂の静的 Position／Normal／index と Water index を保持し、clock 依存 UV だけ更新する。
- sort 用の source／order scratch を約 0.75＋1MiB 以内で再利用する。公開 Frame の vertex／index 配列は fresh のまま、過去 Frame を破壊しない。比較順は depth→元 triangle ID を維持。

| 限定測定 | 旧 | 新 | 読み方 |
| --- | --- | --- | --- |
| 同形状・Mesh のみ | 45.64ms | 34.43ms | 6 活動 clock の中央値平均、3 warmup＋9 ABBA。8 clock の全 Mesh hash が同 byte。 |
| 同形状・Scene のみ | 75.911ms | 70.697ms | 108 ABBA pair、9 clock。Mesh hash／件数一致。砂 4.797→0.866ms。 |
| 画質＋全最適化 Frame | 65.232ms | 46.668ms | 54 ABBA pair、9 clock、3 warmup＋6 cycle。形状変更も含む。 |
| 同 Frame の割当 | 6.527MiB | 4.831MiB | 6,844,032→5,066,128 bytes／呼出。 |
| 同 Frame の泡生成 | 51.622ms | 37.900ms | 全体の大半がここへ残る。 |

すべて同プロセスの二つの ALC、CoreCLR Release fixture、TieredCompilation=0。各測定は別 run のため旧値を相互に付け替えない。全体比較は candidate-v2 の結果で、最終 v3 の変更は Shader と Inspector 表示だけ、Frame／Model／Mesh 本文は同じ。fixture の値を Live の実 Present 時間へ読み替えない。TryEdit は Sand を含むため内訳を加算しない。

[Mesh 同形状証拠](../artifacts/shore-foam-detail-perf-20261015/cpu-mesh-perf-only/inputs-final.json)／[Scene 同形状証拠](../artifacts/shore-foam-detail-perf-20261015/scene-performance-abba-v2-comparison.json)／[全体比較](../artifacts/shore-foam-detail-perf-20261015/cpu-full-abba-v2/summary.json)。

## GPU／Live の計測

RTX 4070 Laptop、driver 610.78、CoreCLR .NET SDK 10.0.401、Close、producer 1920×1080／共有 Present 1440×810、180 frame の最初 30 を除いた 150 sample。Nsight を付けず内部 Vulkan timestamp query を使用し、通常画像転送は 0。電源・clock・driver 設定は変更していない。

| 測定 | 旧 repeat | 最終 v3 |
| --- | --- | --- |
| GPU completion pass span 中央値 | 13.149ms | 9.248ms |
| 同 p95 | 37.975ms | 34.086ms |
| Forward pass 中央値 | 5.581ms | 4.682ms |
| host input-build 中央値（Debug 作者コード） | 115.720ms | 89.605ms |
| host Present ACK throughput | 8.25/s | 10.39/s |

GPU 値は successive BottomOfPipe の完了区間で、barrier／scheduling を含む。Shader の演算だけの時間ではない。clock は run 内の単発 `nvidia-smi` 観測で旧 P0 1140MHz／新 P0 1125MHz、連続 trace ではない。最初の旧 run は P5 570MHz・GPU 32.741ms だったため、これを新 9.248ms と組み合わせた高速化率は採用しない。ばらつきが大きく、安定 60FPS と物理 scanout は認証しない。

[GPU／host 生データ集計](../artifacts/shore-foam-detail-perf-20261015/gpu-profile-summary-v3.json)／[GPU Source 監査](../artifacts/shore-foam-detail-perf-20261015/gpu-source-audit.md)。micro の候補数は 18→8 だが、実 hardware の命令数や個別 Shader の stall を測定したとは扱わない。

## Live の Debug 実行を選択可能にする

作者 C# の動的 compiler が常に Debug を使っていることを特定した。[最適化の公開契約](../spec/render-live-optimization-v1.md)として `ENGINE_RENDER_LIVE_OPTIMIZATION=release` を追加。既定 Debug／既存 hash は維持し、Release は別 hash、portable PDB／診断位置／失敗時の旧版保持を残す。mode は compiler の constructor で固定する。

受理済み Live DLL と対応する `build-live-foam-v2/source` を基に、compiler 1 file だけ変更して限定 Build **3.10 秒・警告 0／error 0**。Live DLL／PDB の 2 file だけ交換し、他 21 runtime は同 byte。Core／Rendering／Vulkan を広く再ビルドして、別セッションの変更を混入させていない。[Build／集中検査](../artifacts/shore-foam-detail-perf-20261015/build-live-release/completion.json)。既定・空白・明示 Debug と旧製品の hash 一致、Release 別 hash、mode 固定、未知値拒否、Emit 再利用、PDB、CS0103 の同一 file／5 行／27 列、同 compiler の失敗→旧 Module 継続→復旧、6 ALC 解放を確認した。途中の fixture の path 区切り判定と旧 DLL 自動解決の不備は修正し、原本を残した。

同じ最終 v3 Source／新 runtime／Close／0.05 秒刻み、両 180 frame・warmup 30 除外で、mode だけを変えて連続して実行した。

| 実 Live | Debug | Release |
| --- | --- | --- |
| host input-build 中央値 | 85.654ms | 52.372ms |
| 同 p95 | 116.381ms | 113.082ms |
| host Present ACK throughput | 10.86/s | 17.38/s |
| 初回 C# compile | 506.1ms | 520.6ms |
| GPU completion span 中央値 | 7.709ms | 7.510ms |

この測定では通常 CPU 制作時間の中央値が約 38.9% 減った。初回 Compile の高速化ではなく、更新後に生成形状を実行する費用の改善。GPU 時間の僅差は GPU clock／scheduling が変動するため最適化率へ読み替えない。両 run は通常転送 0・全回収。別途、Neck の固定 clock 4 秒・1080p Capture 8 を旧 Debug／新 Release で比較し、PNG／RGB が完全一致した。全 clock の全画素一致という認証ではない。[Live mode 比較と原本 SHA](../artifacts/shore-foam-detail-perf-20261015/live-optimization-summary.json)。

CPU の p95 は依然大きく、動作全体も 60FPS には達していない。shader／pass／resource の検査を省いて速度を作ったものではない。

## 入力と実動作

最終作者入力 candidate-v3 は 7 file SHA256 `0f8f962901fbb12abc2a4bc7ccdfc90783360c8dc839dfede9e44b04652c0a83`。[凍結 receipt](../artifacts/shore-foam-detail-perf-20261015/candidate-v3/receipt.json)。画質の 3 run は前回受理済み runtime 23 file を全て同 byte で再利用した。

- 同 Source の Close 150＋Neck 100＋Side 90 Present。通常画像転送 0、failure／cleanup failure なし、producer／consumer allocation・native object 0、共有 handle 全回収。[閉鎖照合](../artifacts/shore-foam-detail-perf-20261015/quality-completion-v3.json)。
- CPU の 8 clock で活動中 6 clock の indexed 閉鎖、有限／単位 Normal、再生成 hash、425 点の旧輪郭一致を確認。0／9.6 秒の非表示 placeholder は閉鎖判定から除外。極小 triangle 最大 16 件は残る。[結果](../artifacts/shore-foam-detail-perf-20261015/cpu-body-final/result.json)。標本最大は泡単体 23,440 頂点／139,956 indices、H 19.77mm。Water 3,185 頂点／18,432 indices は別。
- [近景 GIF](../artifacts/shore-foam-detail-perf-20261015/close-v3/recording/wave.gif)／[接続部 GIF](../artifacts/shore-foam-detail-perf-20261015/neck-v3/recording/wave.gif)／[横 GIF](../artifacts/shore-foam-detail-perf-20261015/side-v3/recording/wave.gif)／[実写・新旧の比較](../artifacts/shore-foam-detail-perf-20261015/comparison-v3/comparison.png)。実 GPU Capture の crop／縮小だけ。作者 clock の再生であり、測定 FPS の映像ではない。

### 起動と操作

`artifacts/shore-foam-detail-perf-20261015/run.ps1 -Name <新しい名前> -Stage candidate-v3-live-release -View Close -Frames 0 -CaptureEvery 0 -AnimationStep 0 -Optimization release`。wall-clock の連続デモを起動する。WASD／右マウス、Q/E／Shift、F で著者 Camera、Space で停止。デモは書き換え可能な source copy を分け、凍結原本を維持する。Profile を省けば内部 query と通常画像転送は無効。

## 次に残るもの

最優先は、実写のように湿った小泡が接触する密部と透明な排水路を連続させ、滑らかな白 body と近景の丸斑点を仕上げること。性能では CPU 再 meshing が依然最大で、再抽出範囲／更新頻度／実 GPU 生成を別案として比較する。低解像度化で実孔を消して完成扱いにしない。

GPU には等解像度でも残る scale-pass と packed Forward buffer の過大確保が次候補として見つかったが、今回は未実装。作者の Tone／FXAA を暗黙削除しない。これらの速度効果は未測定。
