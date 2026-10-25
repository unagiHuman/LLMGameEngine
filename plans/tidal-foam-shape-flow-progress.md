# 統合エンジンでの泡の流送密度・支持面・接触の改善

2026-10-15。ユーザー指定の広い白面・角張った孔縁・細片を対象にする。採用エンジン統合後の26製品を固定し、標準C#の作者入力だけを変更する。基準は [統合版保存点](../artifacts/engine-adopted-integration-20261015/candidate-engine-v2/receipt.json)で、泡v8の画質未受理を継承する。

## 最終v12の実行結果（2026-10-16）

採用する実装保存点は [candidate-v12](../artifacts/tidal-foam-shape-flow-20261015/candidate-v12/receipt.json)、32入力のSHAは `20c1c082883f80c06b02b0dea67da5c93ec11e98691ce97f99495949dc0c9029`。統合済み26runtimeを全byte再利用、今回EngineBuild／componentBuildは0。作者変更はShoreFoamIntegrationのAuthoring／Geometry／Materialの3fileのみ。Native／予算／検査を緩めず、診断用zero guardは本番へ入れていない。

同Sourceの近景375＋遠景375＋距離移動250Presentがfailure／cleanupFailureなしで終了。[最終集約](../artifacts/tidal-foam-shape-flow-20261015/final-run-summary.json)は全passed。実1920×1080 PNGを全frame記録し、共有1440×810、通常表示の画像readback／CPU転送0、5History各376／376／251、終了3runのGPU資源・共有handle全回収。近遠の最終Atlasとtile4 Geometryは全byte一致。四slotのraw qは全域有界、featureWeight和1、全State clockは要求15秒に一致した。これらは自然な画質の受理や全GPU所有量256MiBの証明ではない。

実PNGを欠番・間引き・補間なしで符号化した [近景15秒](../artifacts/tidal-foam-shape-flow-20261015/near-v12-motion/motion-review/wave-continuous.gif)／[遠景15秒](../artifacts/tidal-foam-shape-flow-20261015/far-v12-motion/motion-review/wave-continuous.gif)／[距離移動10秒](../artifacts/tidal-foam-shape-flow-20261015/distance-v12-motion/motion-review/wave-continuous.gif)を保存した。縮小連番全期間とnative代表をレビューし、[近景観察](../artifacts/tidal-foam-shape-flow-20261015/near-v12-motion/visual-review.md)／[遠景観察](../artifacts/tidal-foam-shape-flow-20261015/far-v12-motion/visual-review.md)に改善と欠陥を分けた。作者clock25Hzの記録であり、NoProfileのGPU時間・安定60FPSは未認証。

局所受理は、直線的な孔の丸み、滑らかな白板の一部を孔のある低い網へ変えたこと。全体の画質は未受理。近景には薄いレース網、青灰の下面・布面、181〜191付近の細いfin、211〜240付近の均一白筋が残る。遠景にも鋭い長片・細い断続線・似た横帯の繰返し印象がある。実写の厚い先端、低い連結泡層と自然な切断・引き波には届いていない。最終残留の消散が終わる前に15秒記録は終了するため、その後までの自然さを認めない。

[距離移動の観察](../artifacts/tidal-foam-shape-flow-20261015/distance-v12-motion/visual-review.md)でも全250frame列を確認。Camera全体の明瞭な跳ねは認めなかったが、移動開始前の36→37で泡patchが急に弱化し、中距離には鋭い薄片、遠景には断続白筋が残る。epoch切替前の変化であり、原因をphase resetと断定しない。水面遮蔽・浅水適用・光学の寄与切り分けは残務。

最終Sourceの `demo-v12-window` を常駐起動し、FreeCameraを有効にした。追加のcapture.requestが消費され、初期10から2803Presentへ進んだ実画像（空・海・砂浜・太陽）を確認、failure／cleanupFailureなし。[実行中の証拠](../artifacts/tidal-foam-shape-flow-20261015/demo-live-proof.json)を保存。WASD／右ボタン＋mouse、Space停止、F作者Camera。常駐中の資源を終了済み3runの全回収へ含めない。

次は別の微細texture調整を繰り返す前に、薄片／finの支持面と水接触、先端・孔壁の実厚み、後方の排水と破断を同じ流送場から生成する部分を詰める。良い静止画だけで完成扱いにせず、近遠と全期間の未達を保持する。操作・再現入口は [artifact README](../artifacts/tidal-foam-shape-flow-20261015/README.md)。

## 原因と制作範囲

現行のC／M／age momentは同donorを受動スカラーとして読むため、面積の膨張・圧縮に伴うpacking変化がない。birthと残留chartの座標混合は折返しを作り、Materialの歪みfilterがその部分を平均coverageへ戻す。支持格子と現在のseatの補間差、三角形全体のguardによる格子状欠落も残る。

今回の候補は、流送量の共通面積補正、密度境界へ寄せた共有支持点、既存primitive guardを保った追加の水面接触検査を制作する。全水際64m・6tile・同じ流送Stateを保持する。現行の2.5D topmost water queryで、巻き波の多重面や独立3D飛沫を扱ったことにはしない。

面積補正はbounded semi-Lagrange近似であり、厳密な有限体積保存ではない。Cの飽和に伴う量の損失を明記し、Geometry／光学が同じ現在C／Hを読む契約と既存数値拒否を保つ。細孔のpixel表現を実Geometry孔壁の完成と呼ばない。

## 実行と受理

凍結入力・製品・clock／History条件を記録し、実近景と遠景、短い距離移動を確認する。固定Cameraの進入→着水→引き波→残留を毎frameの作者clock列で観察し、native代表で孔縁・厚み・水接触を確認する。明確な退行があればその候補を不採用とし、大量撮影で良い一枚を探さない。

記録先は `artifacts/tidal-foam-shape-flow-20261015`。新しい候補ごとに入力を凍結し、前候補と採用runtimeを上書きしない。機能・数値・回収・性能・画質を分け、NoProfileの作者25Hz記録を実測FPSと呼ばない。

## 候補の区別

- v1：面積補正・共有境界支持点・局所Normal・追加接触検査。近景375frameは終了したが、100／175／375のnativeで白面が増えたため画質は不採用。最終一時刻の近景C>.32面積は小さくなっても、高密度部は増えた。[診断](../artifacts/tidal-foam-shape-flow-20261015/v1-diagnostic/result.json)を画質得点と解釈しない。
- v2：同じ流送C／M／Worldのまま、C*q momentと残留raftの座標継承を追加。近景375frameは終了し、slot0／Worldはv1と同byte、chartCとstateCの差0。35／100／175／375では白板・角片・多角形網が残り、[画質レビュー](../artifacts/tidal-foam-shape-flow-20261015/v2-visual-review.md)は未受理。[chart診断](../artifacts/tidal-foam-shape-flow-20261015/v2-diagnostic/result.json)でも折返し・伸長が残る。
- v3：細孔のscreen footprintによるAAを維持し、chartの圧縮・異方性を平均へ戻す範囲だけ変更した試作。実近景の全期間は別runに保存し、v2の証拠へ付け替えない。
- v4：dry depth=0でcarrier速度を即時ゼロにする分岐だけを除き、既存pressure wet gateとdry摩擦6/sで減速する入力を凍結。単独GPU runは行わず、v5へまとめる。
- v5：v4へ、小孔の可視metricを直線的なVoronoi差から半径の異なる丸い孔へ変更。二帯域を48／173cells/mとし、phase・State・clockを貼り替えず、既存のpixel AA／未解像時の平均を維持する。近景・遠景・動きの評価前に受理しない。
- v6：v5へ前成功速度場の8substep追跡を追加し、同じ最終donorへ全量を揃える。微細Normal relief上限.60mm／H30%とし、既存slope／pixel filterを維持。動作確認後に局所差と未解決を分けて記録する。
- v7：二つの流送座標群へ分け、出生と残留を一つのchartへ集約しない試作。Atlas4slotへ拡張、論理payload+6MiB、Pass／History／Resource個数は同じ。Field Native32を既存宣言の共用で保つ。GPUを空けている間のSource準備であり、Compile／実行結果は再開後に記録する。
- v8：v7のorigin時刻検査だけ、C*origin/Cの丸めを許容する数ULP相当の時刻依存marginへ変更。二つのraftが残る限り若いslotへ出生を加え続けるため、任意の新世代を保持する方式ではない。v7／v8とも、この追記時点ではGPU未実行。
- v9：v6の三slotへ戻し、圧縮packingを撤去した候補。C／M／ageは同じ8step donorの受動スカラーとして運び、出生・排水を適用する。v1の面積補正による高密度peakと、v8の二群による白面増加を不採用とする。丸孔／共有境界支持点／局所Normal／追加接触検査／dry慣性は保持。厳密な質量保存とは呼ばない。

v9近景は375Presentでfailure／cleanupFailureなし。ただしnative35／175／375では後方の泡が薄くなりすぎ、残った先端のsmooth白面も解消しないため、全体の画質を採用しない。密度を減らして見えなくしたことを白面の解消とは扱わない。次候補は物理C／M／ageを維持し、小さい位相から交替する微細形状の更新を試す。

v10はv6の物理Stateを保ち、古い微細coverageから若いphaseへ `clamp(2+2*abs(div),2,12)/s` で移送する。小phaseが残留量の1%以下になった場合だけ現在座標へ更新する。実PrepareはNative式の括弧総数上限64で初期拒否（Weights119、Advance74）、GPU Present0。上限を増やさず、既存Nativeを複数modeで段階評価するv11へ分割している。

v11は式分割後375Presentを完走し、数値停止は解消した。ただしnative100／175／375でも広い白面・布状の薄片を確認し、画質は不採用。v12はCに重み付けしない二つの連続q場を、泡がない場所でも保持／流送する。全域共通epochでzero-weight側だけを更新し、隣接cellの出生・局所phase交換による座標の混合を除く。物理Stateは維持し、実近遠の結果を別に記録する。

v4の乾燥側処理は残留薄膜のcarrier慣性近似で、実水量・水膜運動量のsolverではない。理想的に全域dryのままなら速度は6/sで減衰するが、実Sceneの濡れ変化・圧力と分離した解析上の性質である。砂上の漂流や前線の詰まりが軽減するかは実画像で判断する。

丸孔の校正は[有限CPU分布](../artifacts/tidal-foam-shape-flow-20261015/rounded-pore-calibration/result.json)に基づく近似であり、GPUのsin丸め・AAを含む厳密面積保存ではない。[9近傍の比較](../artifacts/tidal-foam-shape-flow-20261015/rounded-pore-calibration/neighbor-continuity-result.json)は実際に可視となるrawC>.32の範囲で25近傍と比較したCPU限定検査。Shader実行や画質の代用にしない。

## GPU実行の時間調整

調整解除後のnear-v8-motionは51Present／52GPU時に `RENDER_GEOMETRY_GPU_INVALID`（tile0／vertex49627）で停止。terminal drainのcleanupFailureも記録し、成功・回収完了とは扱わない。最後の成功51frameを別runで取得するとAtlas4slot／tile0は有限。限定CPUの次donor予測にも違反を再現しなかった。原本を保持し、制作Sourceを変更しない診断用コピーでGeometryへの接続だけを外し、同producerの次時刻を取得して原因を調べる。この診断は画質・Geometryの受理とは区別する。

診断の続き：unbound版はBinding必須で、constant producer版は実Graph130資源／上限128で初期拒否。上限は変更していない。二つの新raft guardだけをzeroへ置き換えた明示診断コピーは53frameを通過し、失敗をそのpredicate側へ限定した。CPUとGPUの補間演算差の正確な再現は未完で、これを本番修正や正規なStateの受理とはしない。さらに実native35ではv6より孔が埋まり白面が増えたため、v8そのものを不採用とし、制作Sourceをv6由来のv9へ戻した。診断変更は制作Sourceへ入れていない。

2026-10-16 JST。別チャット「エンジンのビルド高速化を検討」で、ユーザーが本チャットへ計測時間を分ける連絡を許可したことを読み取り確認した。依頼どおり実行中のnear-v6を375frameで終了し、failure／cleanupFailureなし、consumer終了を確認。以降の新規GPU実行・常駐demoと重いCPU検査／Build／符号化は、比較完了と再開連絡まで待つ。Sourceの軽量編集と文書整理のみ継続する。

[調整状態](../artifacts/tidal-foam-shape-flow-20261015/gpu-coordination.json)に現在地を保存した。近景v6終了は、遠景・距離移動・操作可能demoまで完了したことを意味しない。画質はなお未受理であり、作業全体の完了扱いにはしない。相手のファイル／実行プロセスは変更していない。
