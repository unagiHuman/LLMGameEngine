# e5 の影の読み取りと投影物体の選別

基点は `ee572cc8623657970718098ee8d771db50f66bbc`、基準 SDK は `20261203-212700-ee572cc`。作業用の B-4 は `shadowcost-b4` と `shadowcost-b4-shafts`。基準版では SDK の参照だけを変える。光の筋の版では transcript の 2249、2267、2403 行を使い、8 段の積分、3 カスケード、2048²、半径 0 の実深度参照を復元する。

transcript の 2258・2277 行は開発ホストの `user-post` が 8 段で 52.70 ms、1 段で 15.12 ms。報告値 5.4 ms はその差を 7 で割った値。水面光の深度参照は両側に残る。この差には積分の算術も含まれるため、独立した texture 読み取りの GPU 時刻としては使わない。

基準製品は CoreCLR、1920×1080、GPU1、フレーム枠 1 で比較する。固定刻みの画像と、最初の描画を除いた定常の GPU timestamp を採る。画面上の 1 画素あたりの読み取り回数を変える比較では、同じ座標・同じ加算で読み取り先を変える。回帰の対象と採否は共通 root の [作業指示書](../../../../plans/engine-shadow-cost-e5-workorder.md)、画像・ログ・計測の条件は [報告](../../../shadow-cost-e5/e5/report.md) を参照する。

光の筋の復元版は基準 SDK でコンパイルと cook を通過した。通常製品の初回フレーム検査では、TAA 履歴の設定で書かれた Color plan schema 42 の named Forward shadow が `COLOR_PLAN_JSON_FIELD` で拒否された。基準 SDK のデコーダーはこの入力を schema 41 でだけ認識する。

## 実装と照合

Color plan の既存 schema 42 で Forward shadow を復元できるようにした。同一の 1080p 製品で影用 SPIR-V の `DontInline` だけを切り分けると、光の筋の post 中央値は O0 で 35.135 → 2.464 ms、O2 で 8.362 → 2.726 ms。TAA 設定を同じ schema 42 に固定した O2 比較では視点 1 の PNG が一致した。

`CullWithVertexDisplacement` は GLSL の既存 `displacementBound` を影にも適用する。B-4 の視点 1 で太陽の近段は 4,853 → 1,036 instance、遠段は 4,853 → 3,252 instance。視点 1・4・9 の既定画像は候補で一致し、カリングを有効にした場合も同じ画像を得た。通常のテクスチャと比較する独自の草の作例、監査の入口、残りの測定・検証・SDK の証拠は [作業報告](../../../shadow-cost-e5/e5/report.md) を参照。
