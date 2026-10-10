# 体積雲の厚み・積分品質と環境光

2026-10-09、10.68。雲が薄い平面状に見える問題への対応。[公開C#・明示環境光と積分契約](../spec/cloud-volume-appearance-v1.md)。元の雲も有限world volumeの3D密度をraymarchしていた。未実装のVolumeを追加する工程ではなく、薄い楕円状の密度と低い光学厚み、粗い積分による見た目を改善する。

## 制作と公開API

候補のBoxは`(-80,16,-180)`〜`(80,56,-20)`m、厚さ40m。9つの重なる丸い3D puff、3段階value noise、侵食した輪郭を同じ公開density factoryで作る。重なったcoreの飽和を抑えてnoiseを残す。消散.18/m、coverage.85、albedo.97、Sun anisotropy.55。可視雲・反射ray・照明LUTが同じ密度とSky／Sunを使う。費用比較後の既定は`Balanced`の半解像度view16step／reflection8step、明示`High`は32／16。共通のRetained照明LUT16×16×32・128KiB・Sun16を使い、Source inspectionから実際のstep数を取得する。

一般`VolumetricCloudShader`／CPU参照／Optionsのview積分は8／16／32へ拡張し、Sun側4／8／16は維持する。Graph4096node／Native32、Pass／History／保存上限は増やさない。明示`ambientRadiance` callback／factoryで、同Sky cubeのsolid-angle平均RGBを遮蔽なしのisotropic fill近似へ渡す。光源項は`sunTerm + albedo*ambient`で、同じ密度・opacity・前区間の透過率を通す。Sunのphase／self-shadow／world Shadowをambientへ掛けない。

ambientなしの旧8／16はGraph式・順序を保持する。旧CLR署名は全引数必須のwrapperで残し、新optional overloadのambientへnullを渡す。callbackは数値RGB／Noneで有限・非負を検査し、既存`volumeFogLinearRadiance`guardを再利用する。CPU参照の不正ambientは`CLOUD_REFERENCE_SOURCE`。専用Cloud Historyや暗黙のSky取得は追加しない。

## 実画面で分かったこと

- `baseline-v1`は旧`source-baseline`／`artifacts/shadow-interpolation/live-v2`、Beach／固定Time6の実GPU1frame。薄い雲の[旧画面](../artifacts/cloud-volume-quality/baseline-v1/consumer/aureole-1.png)を原本として保持した。1920×1080 producer→1440×810共有Present、通常画像転送0、producer709／709・consumer23／23・NT9／9、native peak857,786,768bytes、正常回収。
- `candidate-v1`は同じEngine Productを再利用したC#制作候補。view16／reflection8で、[丸い厚みを増した実画面](../artifacts/cloud-volume-quality/candidate-v1/consumer/aureole-1.png)の描画に成功した。ただし積分の層状の帯が目立ち、厚みを増すだけでは品質を満たさない。1frameの共有Presentと通常転送0、producer709／709・consumer23／23・NT9／9を確認。native peak857,852,304bytes（旧より65,536bytes増）、live／allocation0、failure／cleanup failureなし。[原本](../artifacts/cloud-volume-quality/candidate-v1/live.json)。動くCameraの時間品質や性能の証明には使わない。
- `candidate-v2`はview32／reflection16と明示Sky fillを含む候補を`live-v1`で準備したが、Slangが`0xC00000FD`で終了してCookに失敗した。失敗したCompute製品は3,432node／27Nativeで、既存上限内でもcompiler処理の限界に当たった。Present0、実画像は存在しない。[失敗原本](../artifacts/cloud-volume-quality/candidate-v2/live.json)／[ログ](../artifacts/cloud-volume-quality/candidate-v2.log)を保持し、描画済みと扱わない。
- `candidate-v3`は検査helperの呼出し化後にcompiler処理を通ったが、SPIR-V製品1,081,936bytesが既存1MiB上限を超え、`POST_PACKAGE_SIZE`で候補を拒否した。上限を広げず、生成方法を追加調整した。[失敗原本](../artifacts/cloud-volume-quality/candidate-v3/live.json)／[ログ](../artifacts/cloud-volume-quality/candidate-v3.log)を保持する。
- `candidate-v4`は呼出し化の容量調整後、1frameの実描画・通常転送0とproducer709／709・consumer23／23・NT9／9の回収を確認した。ただし[実画面](../artifacts/cloud-volume-quality/candidate-v4/consumer/aureole-1.png)は滑らかな塊が離れて並ぶ。native peak857,852,320bytes（旧より65,552bytes増）。`candidate-v5`は塊を接続したが[滑らかな丸い輪郭](../artifacts/cloud-volume-quality/candidate-v5/consumer/aureole-1.png)が残り、その後coreを抑えて中・高周波noiseを強めた。これらの原本は保持する。
- 最終Highの`candidate-v6`は帯が減っても帯とsoft contourが残る。新Engine `live-v4`の`balanced-v1`も1frameの実描画には成功したが、16stepの層状の帯が目立つ。部分的な厚み・照明改善と、見た目の品質完成を区別する。

## Compiler候補と費用の判断

Native関数への単純な`noinline`指定だけでは同じcompiler終了を解消しなかった。[途中実験](../artifacts/cloud-volume-quality/noinline-experiment-v1/result.json)。Compute出力のfinite/range検査を8つの呼出しhelperへまとめる別のcompiler-only実験ではexit0となったが、これは受理済みEngine Productや実GPU出力ではない。[compiler-only結果](../artifacts/cloud-volume-quality/validation-call-experiment-v1/result.json)。

一般の公開`OutlineComputeValidation()`は、使用時だけIR23／`computeValidation:"FunctionCalls"`を選び、検査を削除せず生成方法を明示する。未使用の旧IR／Sourceを維持し、対象compiler profileを具体的に検査する。呼出し化では組み込みCheck／Expに加え、scalar／Float2／Float3／Float4のdivideとresource別のraw buffer読取りもhelperへまとめる。作者のNative関数やNative32上限は変更しない。

同じ候補の[compiler-only比較](../artifacts/cloud-volume-quality/validation-read-call-experiment-v1/result.json)ではexit0、SPIR-V1,081,936→752,388bytes、329,548bytes減、1MiBまで296,188bytesの余裕を確認した。CoreCLR Engine `live-v3`の[Build](../artifacts/cloud-volume-quality/build-live-v3.log)は68.82秒、警告0／error0。Checkだけを再びinlineにした[compiler-only候補](../artifacts/cloud-volume-quality/resource-call-experiment-v1/result.json)は`0xC00000FD`で失敗し、GPU実行していない。

同じ`live-v3`でBeach／animationStep1/60／Profile180frame、warmupを除く147sampleを比較した。密度・ambient・LUT・step数も異なるため、費用差を呼出しhelperだけへ帰属させない。[旧Scene原本](../artifacts/cloud-volume-quality/cost-baseline-v1-stats.json)／[High原本](../artifacts/cloud-volume-quality/cost-final-v1-stats.json)を保存する。

| GPU時間 | 旧Scene中央値ms | High 32／16中央値ms |
| --- | ---: | ---: |
| 全体 | 18.484448 | 37.576960 |
| 可視Cloud輸送 | 1.753408 | 16.631072 |
| Reflection | 4.118528 | 9.783296 |

全体p95は18.962096→40.172032ms。両方の通常画像転送は0、native peakは857,786,768→857,852,320bytes。Highを通常表示の既定とする費用ではなく、安定60を達成していない。

最終方針は`Balanced`16／8を既定とし、`-CloudQuality High`32／16を明示選択として残す。Coreの自動IR23は32stepだけに限定し、ambient付き8／16は通常のinline生成へ戻す。High反射の16stepは明示呼出し化で実測済み政策を保持する。`TIDAL_CLOUD_QUALITY`とSource inspectionが選択を示し、候補を異なるasset hash（v11）としてCookする。容量上限や既存Historyを暗黙に緩和しない。

## 最終確認（Windows CoreCLR）

最終Engine `live-v4`は90.11秒、警告0／error0でBuild成功。Probeは変更していない検証DLLを再利用し、最終Engine DLLと完全一致する`probe-v2`で実行した。[focused-v2](../artifacts/cloud-volume-quality/focused-v2/report.json)はCPU19＋GPU11の30確認passed。32stepの直接Colorと半解像度pairを独立したclipped-box Beer–Lambert式へ照合し、直接最大差6.3181e-6、S1.1325e-6／T2.4438e-6、既存許容差内。負値／NaN ambientの候補拒否、旧Revision／画面／所有bytes保持、compiler-free coldの完全bit一致、通常画像転送0、native704／704・live／allocation0を確認。完全owned製品345,541bytesは既存512KiB内。Catalog v66／21契約、CLI出力32,719bytesで32,768bytes内。

最終`source-candidate-v6`で[High実画面](../artifacts/cloud-volume-quality/high-final-v1/consumer/aureole-1.png)と[Balanced移動動画](../artifacts/cloud-volume-quality/clouds-balanced.gif)を確認した。動画は180frame／Camera179変更、1920×1080 producer→1440×810縮小共有Present、4History世代1を保持。通常画像転送0、producer709／709・discovery76／76・consumer23／23・NT9／9、export／process handle・slotを回収した。native peak857,852,320bytes（旧Sceneより65,552bytes増）。16stepの帯と32stepにも残る帯／soft edgeは画面に残っており、UE相当の雲の品質を完成とはしない。

## 最終Balancedの費用

同じ最終Engine `live-v4`、Beach／Coastal／Interpolated、animationStep1/60、各180frame・Profileあり・Captureなし。最初の32frameを除外し、GPU147sampleで比較。雲の形・LUT・ambientも変わる構成全体の比較であり、単一変更の改善率とはしない。

| 時間 | 旧Scene | Balanced |
| --- | ---: | ---: |
| 全GPU中央値 | 18.49344ms | 18.424224ms |
| 全GPU p95 | 19.30718ms | 19.482624ms |
| 可視雲積分GPU中央値 | 1.770624ms | 1.767584ms |
| 反射GPU中央値 | 4.209664ms | 4.051968ms |
| host Draw中央値 | 21.1709ms | 26.6128ms |

GPU費用は短い比較ではほぼ同じだが、host側は悪化した。[旧計測](../artifacts/cloud-volume-quality/cost-baseline-v2-stats.json)／[Balanced計測](../artifacts/cloud-volume-quality/cost-balanced-v1-stats.json)。別runのtrue NoProfile動画はCaptureを除いた143frame、host Draw中央値20.7305ms、p95 24.62275ms、reply区間約41.54FPS。Captureは測定中にも発生するため純粋な無Capture／長期性能とはしない。GPU計測は共有copy／consumer／物理scanoutを含まず、安定60は未達。

[Source499file・Productの照合と全原本索引](../artifacts/cloud-volume-quality/completion.json)。最終Build後のEngine484fileと最終Sourceの差0、最終fingerprintの再確認499file・差0。現在のcheckoutの描画overlayであり、純main／全依存snapshot／正式保存点／全回帰の証明ではない。SDK／NativeAOT全GPU／他Targetは未認証。以前の失敗・compiler-only原本と同Engine High比較を保持する。

## 残る品質

帯とsoft edge、内部ambient遮蔽・多重散乱が残る。明示Sky fillは遮蔽なしの作者近似で、密度は静止world。次の一般公開基盤は、4096nodeへ全区間を展開せず64step以上の要求を扱う型付きbounded Compute loop／early exitと、Blue-noise jitter／reprojectionを優先する。検査・資源依存・Cook／保存／診断を同じ契約へ接続し、TemporalのHistory予算を明示する。既存4Historyの海・泡・Motionを暗黙に削除せず、全体上限を増やすことで代用しない。風・weather、3D texture density、広域Cloud・高度変更、Native／SDK／他Target・参照映像品質は後続。1080p producerと1440×810縮小共有Present、数値guardと一般動画品質の受入も分ける。
