# 大きな GLSL shader の診断と作例

## 第5回：最終出力の数値検査

`ShaderNumericChecks.PerNode` は既定のままとし、GLSL の単一出力に限って `FinalOutput` を明示選択できる。途中の非有限値は最終値に届かなければ検出しない。uniform Binding、最終値の frame 拒否と候補失敗時の旧版保持は維持する。既定 IR・canonical JSON を変えず、明示選択は schema 38 の envelope に保存する。旧 reader は新形式を拒否する。有限な演算の結合差を抑えるため、選択時の数値 node に `precise` を付ける。

Windows の CoreCLR／NativeAOT 各26条件で最終 NaN・範囲外の拒否と旧版保持、保存復元、未使用非有限値、texture／View の代表経路を確認。PerNode の95 program の生成関数と存在する wrapper 全文、代表4 IR は一致し、B-2 再 Cook の IR／source／SPIR-V／reflection／package も byte 一致。4,096 node 超の直線 fixture と B-2 は分割なしの O2 Cook が成功し、catalog は32,725 byte。B-2 の固定撮影条件では 30 秒・1,790 frame の user-post が平均8.618／p95 9.251 ms。第4回画像とは882画素・最大6/255の差がある。第2回 uniform の WebGL 比較、失敗原本・回帰・統合・公開結果は共通 root の `artifacts/engine-glsl-large/report.md` を参照する。画質、他 GPU、長時間の性能は受理していない。

2026-11-17。大きな post GLSL に対して、Standard の node 上限と DeviceBudget の入力 byte を診断し、`ShaderGlslCompiler.LastCost` と `SHADER_GLSL_COST` で関数・ループの lowering コストを確認できるようにした。関数の数値は呼び先を含む。失敗した candidate は破棄する。検索語と DeviceBudget を使う 96 回 raymarch 作例を追加した。

単一 accumulator の既存 FoldRange を保持し、複数 accumulator と GLSL 実関数化は今回実装しない。入力予算・node 上限・保存形式は変更していない。Fold の CPU evaluator は公開動作を従来の拒否に保ち、比較用の内部入口に分けた。

Standard／DeviceBudget の B-2 コピーの計測、既存 shader の IR 比較、CPU／GPU の Fold と強制展開の比較、CoreCLR／NativeAOT の描画 authoring 検査と SDK 作例を実行した。詳細、失敗原本、未確認、統合・公開の結果は共通 root の `artifacts/engine-glsl-large/report.md` を参照する。画質・全 Target・長時間安定性は受理していない。

B-2 の実体コピーは DeviceBudget で GLSL compile まで成功するが、標準 Cook では固定 Slang compiler が `0xC00000FD` で停止した。C# に固定カメラ・uniform 値を与えた撮影版も同じ失敗で、B-2 の GPU 実行・性能は未確認。原因の切り分けと標準 Cook 対応は残る。

Backlog: 4 float を超える持ち回りや入れ子 loop を扱う一般化、GLSL 関数の実関数化は別途設計と互換性評価が必要。既存上限を上げる代替としない。

## 第3回：標準 Cook と大きな生成関数

固定 Slang の単独比較で、B-2 は O2 の `0xC00000FD` を再現。有限値検査のインラインを抑制し、4,096 node を超える program の連続した式を bounded な関数に分割した。既に Compute の検査を関数化済みで制御フローを持たない program は従来 source を維持する。小さい program の生成経路、IR・保存形式・上限・通常 O2 と有限性検査を保持する。stack overflow の診断と空の展開 loop 表示も修正した。

B-2 の実体コピーは DeviceBudget で通常 Cook 成功。固定 uniform の初回値では非有限値で描画拒否されたため、別コピーで `uSim.y=0.7`、`uWave.y=0` とし、GLSL を変えず 1920×1080 の描画と30秒計測を実行。GPU user-post は7 frame 平均 4,798.598 ms、p95 4,847.164 msで、実用速度は未達。CoreCLR／NativeAOT の合成 GLSL 分割前後と Fold／強制展開は実 GPU で完全一致した。詳細、失敗原本、残る検証・統合・公開は共通 root の `artifacts/engine-glsl-large/report.md` を参照。画質・長期速度は受理していない。

## 第4回：大規模 GLSL の GPU 時間

4,096 node 超の生成に限り、Fold と直線区間が一定の大きさ以下なら分割関数のインラインを許可し、それ以外では固定 O2 compiler を守る従来の noinline を保持する。これは生成方式の選択であり、受理上限・予算・既定・IR・有限値の検査と frame 拒否は変えない。小さい program を含む95 program の source は旧版と byte 一致。長い直線の4,909 node fixture は従来生成を保ち O2 Cook が成功した。

同じ B-2 GLSL と固定 uniform の1080pは V0 と全 byte 一致、user-post 平均4,798.598→585.905 ms（約8.19倍高速、51 frame）、p95 600.960 ms。第2回の非有限条件は従来どおり frame 拒否。CoreCLR／NativeAOT の合成 GLSL GPU 検査は各17条件成功し、shader／rendering authoring、既定 skeleton・tidal・coastal-water 22枚を確認した。同一 GPU の WebGL2 は平均9.444 msで、目標の2倍以内には未達。Nsight の counter 権限不足により register・spill・occupancy は未取得。V5 の局所集約試作は非有限拒否が一致せず採用していない。条件・失敗原本・画像・統合と公開の結果は共通 root の `artifacts/engine-glsl-large/report.md` に残す。画質・全 Target・長期速度は未受理。
## 第6回：RenderShaderBuilder の最終出力検査（作業中）

`RenderShaderBuilder` の opt-in overload と診断を追加し、G-buffer lighting の非対応入口は `SHADER_NUMERIC_CHECKS_SCOPE` で拒否した。PerNode の95 source・4 IR・B-2 保存5 file、B-3 の旧 SDK／変更後 DLL の DPV は byte 一致。CoreCLR／NativeAOT の実 GPU 対象 fixture と authoring 本体検査、catalog 32,725 byte を確認した。B-3 の実測・画像差、entry 一覧と失敗原本は共通 root の `artifacts/engine-glsl-large/report.md` 第6回に記録。

出力先の追加指示に従い、既存検査を維持して候補 SDK を作業 worktree 内に export し、SDK_BINARY_FULL_VERIFICATION に成功した。今回の FinalOutput IR と DPV は旧 reader がともに拒否。正式 GPU wrapper は shader authoring 両 Runtime 各108条件・rendering authoring 各186条件で成功。skeleton、tidal、coastal-water 22枚は既存基準と一致。統合・push・公開・公開ゲーム確認は未実施。WebGL 2倍目標は同一時刻固定の比較では未判定。
