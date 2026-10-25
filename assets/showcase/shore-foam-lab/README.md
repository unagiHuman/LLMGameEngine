# 岸際の一本の波と実形状の泡

`Samples.ShoreFoamLab.ShoreFoamLiveModule` は、単一の寄せ・滞留・引き波を **水際 16m 全幅**へ生成する標準 C# の比較用 Scene です。旧 Tidal Cove へは統合していません。入口は `ShoreFoamModel.cs`／`ShoreFoamMesh.cs`、描画は公開 Scene／Material／Shadow／Pass API です。Camera／Capture の範囲に泡の生成領域を合わせません。[全域の契約](../../../spec/shore-foam-fullshore-v1.md)。

初期形状には、Eleana Melidis の [Pexels 実写写真 #19487606](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/) から制作した 256×128 の density／edge 推定を使います。写真の白さと作者が与えた尺度による Guide であり、測定した厚みや泡密度の復元ではありません。`FoamReferenceGuide.cs` の数値を CPU 形状生成へ使い、写真を表面 Texture として貼り付けません。[今回の実写比較台帳](../../../spec/shore-foam-detail-perf-reference.md)に観察・対応関係・限界を記録します。

## 形状と光学

全 x の現在の水際から、幅と肩が不均等な低い fresh 泡を供給します。写真の Guide は連続した mirror／warp chart で全幅の後方へ接続し、density、局所 age、edge から排水・neck 侵食を生成します。Life は後方の退役へ使い、現在の先端の泡を全消去しません。0／9.9 秒でも全幅の供給を保持します。毎 clock の再抽出であり、二相流体や気泡 identity の完全な追跡ではありません。

孔は実開口で、内外の壁と底を閉じた Geometry にします。cm 尺度の厚みは実形状、頂点 UV は `(実局所光学厚み H メートル, density ρ)` です。opacity は `A = 1 - exp(-1050 ρ² H × microCoverageFactor)` の制作近似で、同じ H／ρ を使います。Topology が変わるため `FixedTopologyMotion=false`、History／Temporal は使いません。

微細な光学には、従来の最短 Voronoi 距離による白い wire を使わず、149／367 cells/m の二帯域で、不等な位置・半径・強さを持つ四近傍の cap を重ねます。細帯域の chart は 0.4 rad 回し、各帯域の Fragment footprint で未解像部分を平均占有へ移します。最大 **0.20mm の bounded Normal proxy** は光学的な細部であり、cm の実 Geometry や孔を置き換えません。座標は world-XZ から material travel を引く移流近似で、CPU の変形 Guide chart と完全一致するものではありません。

## 水と砂への接続

水際は最低 3mm の水深を保ったまま急に落とす段差を外し、約 8cm の範囲で水深を連続的に砂へ落とします。泡座面は共通の砂／水高さから決め、bias は両方とも 0.3mm、閉泡の底は支持面へ沈めます。水の opacity も 1.5mm 以下で連続的に弱めます。砂は共通 Wetness で albedo と roughness を変え、現在の Front、過去 2 秒、4.1 秒の到達先を絶対 clock から再評価します。

Water と Foam は一つの Premultiplied mesh／instance・Identity World にまとめ、CastShadow=false。水の UV.x は `-1-depth/.35m`、泡は非負で、tag を跨ぐ三角形は作りません。泡は固定 world の 320×24 前線追従格子、Water は同じ沿岸列の 321×13。全幅で同じ生成条件を使います。合計上限は 65,536 頂点／196,608 indices です。

透明三角形は centroid の投影深度で奥→手前へ安定 sort し、元の Geometry Normal と View から下面の二重寄与を抑えます。OIT／厳密な volume 積分ではなく、交差時の誤差が残ります。Live の最終 Camera 通知は Frame の後なので、急な Camera 移動の sort は 1 frame 遅れます。著者 Camera は別に保持します。

## 全域の確認

最新は `artifacts/shore-foam-fullshore-20261015/candidate-v1`、作者 7 入力 SHA256 `2b00c0929cb37404b3387c158307afa3052b278219c1b3c11c4a721f3b89eace`。実 indexed Geometry と補間 H／rho を、13 時刻×801 沿岸地点で検査し、10,413 地点すべてで前線付近の泡を確認しました。左右・中央も各 100%、検出した欠落区間 0m。Camera 変更でも頂点／UV／三角形集合は同一です。[比較と検査条件](../../../artifacts/shore-foam-fullshore-20261015/cpu-coverage/comparison.json)。

標本最大は水込み 31,355 頂点／184,344 indices。前工程の runtime 23 file を全て再利用し、今回 Engine Build は 0。全幅 Overview 90、左右各 20、Top 12 Present、通常画像転送 0・終了後全回収。[最新進捗](../../../plans/shore-foam-fullshore-progress.md)。全域の存在確認は、近景の微細品質や 60FPS の認証とは分けます。全幅へ同じ予算を配るため、旧 2m 局所の格子密度は維持していません。

## 前工程（中央約 2m）の費用と確認範囲

距離だけを使う grid／二分探索では厚み用 Noise を評価せず、同じ grid edge の交点は一度だけ求めます。grid 列の二つの Front も再利用します。Scene は静的 index／砂の基礎値を再利用し、Wetness の同一列の Front を一度だけ計算、透明合成時の一時配列を減らします。

- 最適化だけを分離した旧形状の比較は、8 clock の Mesh hash が一致。Release・Tiered JIT 無効、旧新交互の warm 9 反復で、活動 6 clock の中央値平均は 45.64→34.43ms。これは同じ画質を保つ CPU mesh 生成の限定比較です。
- 品質変更も含む全 Frame の [Release fixture v2](../../../artifacts/shore-foam-detail-perf-20261015/cpu-full-abba-v2/summary.json) は、9 clock・3 warmup・54 組の A/B/B/A で、中央値 **65.232→46.668ms、割当 6.527→4.831MiB**。v3 はこの v2 と同じ Frame 実装で、Inspect／Shader だけが異なります。品質変更を含むため全 candidate の Mesh／画像一致は主張しません。GPU 時間・既定 Live compiler の速度・実 FPS へ置き換えない値です。
- 同じ Model／Mesh の CPU 8 clock では、活動 6 clock の indexed 閉鎖、有限／単位 Normal、同 clock の再生成 hash を確認。標本最大は泡単体 23,440 頂点／139,956 indices、厚み約 19.77mm。別の Water は 3,185 頂点／18,432 indices です。非表示 placeholder 2 clock の open-edge 例外と、極小 triangle 最大 16 件は残ります。

この前工程の描画候補は `candidate-v3`、7 入力 Source SHA256 `0f8f962901fbb12abc2a4bc7ccdfc90783360c8dc839dfede9e44b04652c0a83`。[凍結 receipt](../../../artifacts/shore-foam-detail-perf-20261015/candidate-v3/receipt.json)。以下も中央約 2m の旧 Scene の測定値で、最新全幅 Scene の値へ付け替えません。

Live compiler に [Release opt-in](../../../spec/render-live-optimization-v1.md) を追加しました。同じ最終 Source／新 runtime の実 Live 180 frame、warmup 30 除外で、Debug→Release の host input-build 中央値は **85.654→52.372ms**、host Present ACK throughput は **10.86→17.38/s**。固定 Neck 4 秒の 1080p PNG は Debug と同 byte でした。[実比較](../../../artifacts/shore-foam-detail-perf-20261015/live-optimization-summary.json)。Live DLL／PDB だけを限定 Build し、他 21 runtime は再利用しています。CPU p95 と再 meshing の負荷は残り、60FPS には達していません。

## 見る・残務

`SHORE_FOAM_VIEW=Overview|Top|Left|Right|Close|Side|Neck` を選択できます。既定 Overview と Top は全幅、Left／Right は中央から ±5.4m、Close は近景です。どの Camera でも生成範囲は同じです。Free Camera は WASD／右マウス／Q/E／Shift、F で著者 Camera、Space で停止。絶対 clock の 10 秒イベントを明示的に繰り返します。影の診断は `SHORE_FOAM_SHADOW=Off`、通常は `On` です。

`artifacts/shore-foam-fullshore-20261015/run.ps1 -Name <新しい名前> -Stage candidate-v1 -View Overview -Frames 0 -CaptureEvery 0 -AnimationStep 0 -Optimization release` で、凍結製品から wall-clock の操作可能なデモを起動できます。

大きな body のクリーム／白ゴム感、拡大時の白い grain、灰色の水と濡れ面の混ざり方、自然な破断は未完です。全域の供給を保ちながら改善します。[最新の全域進捗](../../../plans/shore-foam-fullshore-progress.md)／[前工程の性能測定](../../../plans/shore-foam-detail-performance-progress.md)。画面に映る一部だけで完成を判断しません。
