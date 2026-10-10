# 海の集光・屈折境界・細波Temporal（10.77）

2026-10-09の依頼「集光の鮮鋭化 → 屈折境界 → 細波・Temporal」に対応する工程。公開契約の限定397確認、最終Product-v6／Source-v2による固定GPU pair、動くCameraと波のTemporal比較を完了した。10.76の成功済みsuiteを最初から繰り返さず、変更した契約と代表Sceneを確認した結果である。一般Scene／参照全体の画質／安定60の完成とは区別する。

## 1. 有限格子の集光

公開`GridSplatOptions.Filter`へ明示`NormalizedQuadratic`を追加し、旧`LinearTent`の既定・生成経路を保つ。各軸の2 tapを非負・sum1で再構成する。単に照明の強度や露光を上げず、源格子の平均幅に対応する36.08mm Gaussian近似と軸Nyquist制限を選ぶ。`TIDAL_CAUSTIC_QUALITY=Legacy|Sharp`から制作側で選択する。

16m／128²／12.5cm cell、各軸8cellの残差guard、361候補、2 Compute、RGBA32 mapping／densityを維持する。この再構成は光束量を保存するが一次momentを保存しない。約.151cell＝1.89cm以下の重心偏りがあり、画面・移動動画でgrid stickingを評価する。格子で未解像の6cm波や連続photon quadを再現したとはしない。Sharpの限定固定経路は下記で確認し、Legacyを保持する。最終移動画質は未確定である。

## 2. 同じ水底を参照する屈折

従来の53 pebble fieldの範囲外に5個の実Scene岩があり、world fallbackは岩を砂として扱っていた。Sceneの同じimmutable Mesh／World／材質から広域192×96の上面・放射fieldを既存512×256 Atlasの空き領域へ格納する。旧256² detail fieldを優先・blendする。追加Texture／Pass／Historyは作らない。有限静的上面で、overhang／裏面／動的Sceneの完全tracerではない。

公開`WaterSurfaceAppearance.RefractionDonorSurfaceConfidence`は、既存のstrict ray/depth検査を通ったdonor World／UV／texel UV／ViewDepth／device depth／Validを作者へ渡す。`WaterRefractionSurfaceMatchAuthoring.Confidence`で同Snell終点とのworld距離・ViewDepth・UVを照合し、既存confidenceへ乗算する。現在の投影先とworld参照が違う場合は参照へのsoft fallbackを選び、donorの有効性を緩めない。旧callback／null入口を維持する。

`TIDAL_REFRACTION_BOUNDARY=Legacy|SurfaceMatched|DonorOnly|WorldOnly`で切り分ける。診断選択でもstrict donor guardは残る。世界の第一交点・screenの解像度・同三角fieldの誤差まで解消したとしない。

SurfaceMatchedには、参照モデルの適用範囲を明示する制作政策を追加した。同じ5個の大きな石のimmutable Mesh／World頂点から検査済みXZ AABBを求め、現在donorまたは参照終点がその内側なら追加surface matchの倍率を1に戻す。外側0.24mで元のmatchへsmoothstepで接続する。top-heightは側面のfirst hitを表せず、誤った参照との差で実donorを拒否し、二重の輪郭を混ぜ得るためである。元のmatchと全contextのeager有限検査、既存strict Depth／ray／donorの採否は維持し、既存拒否を有効へ戻すものではない。AABB内の正しいtopも保守的に含む。offscreen側面／underside／overhangや動的照明のfallbackは解決しない。v8の固定Captureで輪郭差を見たことは原因やTemporal改善の証明ではなく、後発政策のGPU比較は未完。[政策と原本](../artifacts/ocean-quality-stability/donor-top-reference-policy.md)／[契約](../spec/seabed-refraction-boundary-v1.md#大きな石の側面での参照モデル信頼政策)。

## 3. 制作側が選ぶHistoryの法線

公開`TemporalSurfaceHistoryAuthoring.BuildWithGuideNormal`は同じ既存Pack／Resolveの両方へ作者のunit WorldNormalを渡す。Depth／exact ID／Motionは既存のものを維持し、既存packed Surfaceに選んだ法線を保存する。旧`Build`を暗黙に変更しない。

`TemporalSurfaceAppearanceContext.PreviousGuide/CurrentIdentity`は同じnearest donorの既存式を公開し、追加sampleを行わない。`TemporalAppearanceAuthoring.NormalConfidence`はunit normalの差から旧packed誤差.003を引いた下限を使い、full .01／reject .04のsoft confidenceで選択したHistoryWeightを下げる。

水ObjectId1だけSignalと同clock／同式の細波Normalを使い、非水は旧幾何法線と色confidenceを維持する。2つの既存Shaderへ明示HistoryClockUniformを更新する。法線の採否policyを選択する変更であり、幾何法線だけの旧採否より必ず厳しくなるという意味ではない。通常のDepth／ID／Motion拒否は維持する。追加のPass／Resource／HistoryやSignalの寿命延長は避ける。

`TIDAL_WATER_TEMPORAL=Legacy|FineWave`を提供する。時間品質は静止したCameraで動く波と、Cameraも動く条件を分けて確認する。

## 診断と受入

Liveの明示`--capture-tensors resourceId[,resourceId]`は最後の共有Present queueをdrainした後だけ、最大2 retained buffer／合計16MiBをf32 little endianで取得する。`live.json`に資源・extent／channels・bytes／SHA256・Revision・実readbackを残す。`CompletedGpuFrameCount`はrun全体の成功GPU完了数、`PresentedSequence`は最後の共有sequenceで、資源owner固有のframe番号ではない。submissionはreadback observationへ記録する。FrameTransient・不明ID・重複・容量超過は具体的に拒否する。通常Frameの画像転送へ混ぜず、Capture条件だけで使う。

同Productの固定Scene／Sun／Camera／時刻をそろえ、密度場と最終RGB、GPU Queryの費用、24Pass／4History／既存32Native／4096node／8Resourceと予算維持を確認する。移動時の診断CaptureはFPS測定とは分ける。候補失敗旧owner保持・有限値guard・正常回収を変更したfocused fixtureで確認する。旧Productを使った初回baselineは予備観測として保持し、新Productの同条件pairと混ぜない。

## 結果・Source／Product

原本は`artifacts/ocean-quality-stability/`。途中の拒否と暫定結果を保持し、最終同条件pairを以下へ分けて記録する。

初回CoreCLR Live Buildは警告0／error0、95.19秒。集光の新式に使った`any`がNativeの許可subset外だったため`!all`へ修正し、屈折helperの式の括弧数を既存64以内（62）へ短縮した。Nativeの許可語や上限は増やしていない。修正後の当時の候補Product-v3の増分Buildは警告0／error0、47.09秒。失敗原本`caustic-run`／`surface-run`を保持する。fixture側のStateSha256／Vector4構築／生成器stageの誤りも修正し、productionの実行成功とは区別して記録した。

変更に限った集光163確認と屈折78確認はpassed。旧Productの同callerから取得したdefault-null／LinearTentの完全IR・生成Sourceを照合し、数値oracle・無効入力拒否・候補失敗旧owner保持・通常画像転送0・GPU回収を各fixtureへ記録した。集光fixtureはProduct-v2、屈折fixtureはProduct-v3。v2→v3の描画変更は屈折helperの式短縮で、集光のcodeは同じ。成功済みの集光suiteを再度全実行せず、v3統合Sceneでも集光を確認する。Catalog v78／21契約／ColorPlan27、全7Target32,533bytesは屈折fixtureで確認済み。Target一覧の出力を各TargetのGPU実行認証としない。

Temporalの最終fixture `temporal-run-v4`は60確認passed。旧BuildのIR・生成Source一致、Clock共有・同時刻保持・水以外の幾何法線、packed誤差を考慮したconfidence、法線変化による旧色の拒否、GPU非有限値の候補失敗旧版保持・回収を確認した。ここまでの合計301確認は限定契約の結果で、統合Sceneや一般動画品質の認証ではない。

同Product-v3／Source-v1の集光だけを変えた固定6秒・Static Camera・各120Frame pair `legacy-perf-v3`／`sharp-perf-v3`では、density最大2.973→4.099、p99 1.914→2.195、勾配RMS2.788→4.259/m。出力mass6937.507→6937.093（−.006%）、境界loss .751→.743%、独立CPU scatterとの差最大3.9e-7以下。Filterとsource帯域の複合変更で、強度の単純増幅ではない。Sharpの6cellは材質上限3.4でclipされる。Raw mapping／densityは最後のPresent120後だけ524,288bytes取得した。通常画像転送0・24Pass／4History・同VRAM・全回収を確認。warm20〜120の全GPU中央値19.729→19.946ms、density .671→.721ms、Draw p95 26.478→29.343msで速度改善ではない。Source-v2以降の屈折変更にこの差を合算しない。

屈折統合の `surface-perf-v3`／v4は広域fieldを含むmapping SPIR-V 1,102,528bytesが既存1MiB上限を超えて拒否された。Compact ReflectionもSPIR-V容量を変えないため解決しなかった。v5では広域heightを同じ有限値検査付き式へ集約したが、なお上限拒否。成功描画として数えず、同じfield・補正回数・guardのまま生成計算の重複を整理する。失敗原本は保持する。

高さだけの公開[`SampleHeightOnly`](../spec/world-terrain-height-only-v1.md)は既存4 exact tapと有限値・domain・Clamp／Rejectを保ち、不要な勾配を生成しない。旧入口の完全IR／生成Source一致と、小GPUのexact height bits／CPU oracle・候補失敗保持／全回収を`height-only-run-v5`の43確認で通した。fixtureの初期失敗はGPU診断名が`COLOR_PASS_NONFINITE_RESULT`だったのに`PIPELINE_NONFINITE_RESULT`だけを期待したためで、両方の厳密な拒否名を受けるよう修正した。その時点のProduct-v4 Buildは警告0／error0、28.46秒。Catalogは並行VFXのv79／Plan28を保持し、全7Target32,719bytesを確認した。

この変更と同値fieldの融合後もmapping SPIR-Vは1,081,452bytesで上限を32,876bytes超えた（`surface-final-perf-v7`）。terrain decode48／atlas UV60／triangle12の同じNative関数の展開が残る主因として、公開の選択Native呼出し方針を追加した。Colorは数値Nativeの自動Compute guardを持たないため、height／recordの明示Divide検査を削除する案は採用していない。計算精度・反復回数・明示guardと既存上限を維持する。

公開[`OutlineComputeNativeFunctions`](../spec/compute-native-function-calls-v1.md)は作者が選んだ純式NativeだけをComputeの関数呼出しへ保存し、使用時のみIR28／Capabilityを宣言する。未指定の旧IR／生成Sourceを保持し、Target／Stage／宣言／保存JSONを検査する。Tidalのrich mappingでは`terrainHeightDecode`／`terrainHeightAtlasTapUv`／`terrainHeightTriangle`だけを選び、同owner／同NodeIdのreceiver高さを再利用する。独立した4 march／6 refinementの位置と全fieldのeager検査は保つ。`TIDAL_CAUSTIC_NATIVE_OUTLINING=Legacy|FunctionCalls`を明示し、値の変更だけで同じ生成物とみなさない。小GPU同値・候補失敗旧版保持・通常転送0・回収を含む`native-calls-run-v7`は53確認passed。初回`native-calls-run-v6`のCatalog発見確認失敗は原本を保持し、API自体のGPU失敗と混同しない。

集光163＋屈折78＋Temporal60＋height-only43＋選択Native53の限定397確認がpassed。各fixtureは上記のProductを使った契約確認で、全397をProduct-v6で再実行した結果ではない。現行Product-v6のCoreCLR Live増分Buildは8.25秒、警告0／error0（`build-final-v6.log`）。Catalog v80／21契約／ColorPlan28、全7Target32,695bytesを確認した。32,768bytes上限と既存24Pass／4History／Graph96／Native32／node4096／Shader Resource8／SPIR-V1MiBを維持し、全Target実GPU・一般品質・安定60の受入へ読み替えない。

`surface-final-perf-v8`は当時のProduct-v5／`final-source`でmapping SPIR-V953,636bytesが既存1MiB以内へ収まり、固定120Frameの共有Present・4History・通常転送0・回収を確認した暫定経路である。後発の参照モデル政策や最終FineWave選択を含む結果ではなく、v3の集光pairへ数値を合算しない。原本と単独profileは`comparison-surface-final.json`へ保持する。

### 最終統合Sceneと費用

凍結`final-source-v2`は13 C#＋6 manifestの19file、Product-v6は19file。同じbytes／Source監視hash／Deviceで、Shallows／Clearwater／固定6秒／Static Cameraの`legacy-final`と`new-final`を各120Frame実行した。3設定だけをLegacy→Sharp／SurfaceMatched／FineWaveへ変え、`comparison-final.json`で同条件pairを確認した。producerは1920×1080、共有Swapchainは1440×810へ縮小Presentする。物理scanoutが1080pという証拠ではない。

| warm20〜120の中央値 | 従来 | 新構成 |
| --- | ---: | ---: |
| 全GPU span | 20.080704ms | 19.997408ms |
| 全GPU p95 | 21.078400ms | 21.101280ms |
| host Draw | 23.3630ms | 22.8854ms |
| WaterColor | 1.390592ms | 1.619968ms |
| Temporal Pack | .163840ms | .188416ms |
| Temporal Resolve | .811008ms | .785408ms |
| Native allocation | 858,060,832bytes | 858,060,848bytes |

全GPU差−.4%は1pairの短期観測で、速度改善とはしない。表面照合付きWaterColorは約16.5%増、全GPU p95は微増した。24Pass／4History、通常画像readback・CPU画像転送0、owner／consumer／共有handleの全回収を両runで確認した。新構成は既存資源を再利用し、2つのClock Uniformの追加を含むNative allocation差は16bytes。60FPSは未達。

`new-final/shader-capacity.json`はmapping855node／27Native／4Resource／IR28・SPIR-V953,636bytes、density3256／5／1・868,796bytes、WaterColor554／32／8・678,668bytesを記録する。全Cookの既存4096／32／8とSPIR-V1MiB以内を確認した。高さ・iteration・guardを削っていない。WaterColorはNative32／Resource8の上限に達しており、次の拡張は一般的な構成・共有の整理が必要。

同じ固定時刻の実PNGでは、v8で前景岩の下側に分離した濃い輪郭がモデル信頼政策後に抑えられた。側面を上面fieldで照合しない局所政策の結果で、一般first-hitや画面外の側面を正確に求めた証明ではない。細い集光線の参照品質は未達。

### 動く視点・細波Temporal

`moving-temporal-legacy`／`moving-temporal-new`は同じ最終Source／Product、Sharp／SurfaceMatched／Coherent／PSF Lowを共通にし、Temporalだけを変えた各120Frame。FixedTimeを指定せずAnimationStep1/60、CaptureEvery1、Camera119変更、4History各121、旧480／新720のparameter更新、true NoProfile・通常転送0・正常回収を確認した。毎frameの明示CaptureをFPS測定へ使わない。

[実GPU比較GIF](../artifacts/ocean-quality-stability/temporal-comparison/moving-temporal-comparison.gif)は左従来Temporal／右FineWave。`receipt.json`で240実PNGのSHA／条件／回収と、GIFの出所を照合した。GIFは同じ水面領域を切り出し、偶数frameの60枚を2秒・平均30fpsで表示する。保存されたシミュレーション時計60samples/s、GIF再生、実機のcapture cadenceを区別する。[frame120の全画面](../artifacts/ocean-quality-stability/temporal-comparison/frame120-comparison.png)はnative画素を保持する。

新構成は細波Normal変化に応じて過去色の寄与を弱める。代表動画で実行・Camera／波／Historyの接続を確認した。120組のnative RGB8 PNG差は最大14 code、frame RMSの中央値.1246 code、異なるpixelは最大81,512／2,073,600。実出力が変わる限定観測であり、ground truthのない差分をflicker／ghosting改善率としない。`temporal-rgb-difference.json`へ記録した。視線だけが変わる輝点には旧HDR ColorConfidenceが残り、一般時間品質の解消は未認証。Source／Product／PDB照合は`completion.json`／`verification-summary.md`へ保存し、旧Productを使った397確認の境界も維持する。

`run.ps1 -View Shallows`のSurface通常表示では未指定の3設定をSharp／SurfaceMatched／FineWaveに解決する。明示Legacy指定、他View・Underwater・診断表示の既定と、環境未指定で直接Sceneを制作する旧既定は保持する。各runの`run-conditions.json`には解決した実設定を保存する。

### 固定製品と後発Sourceの境界

最終確認中に別作業が`RenderingAuthoringCatalog.cs`／`MultiScaleBloomAuthoring.cs`を更新し、その後`GpuParticleEffectAuthoring.cs`も更新された。全workspaceがProduct-v6と一致するという集約は通らず、`completion.json`と`final-state.json`のfailed原本を保持した。検証器の不一致条件を緩めて成功扱いせず、全workspace一致の主張を撤回する。

[`frozen-runtime-final.json`](../artifacts/ocean-quality-stability/frozen-runtime-final.json)は検証対象を凍結製品・ゲーム・実測・実Capture・変更した制作基盤へ限定した別記録で、`frozenRuntimeEvidenceVerified=true`／`currentWorkspaceMatchesFrozenProduct=false`。実測原本と240Capture／media、Product19／Game19を再hashし、初期PDBの5製品・362実在文書の一致／345virtual文書を照合した。今回のCore18fileは初期全一致、後発観測時は17一致とCatalog差分。ゲーム19fileは現在Sourceと一致した。後発Bloom／VFXのGPU動作を認証した記録ではない。

以降のSource／文書は他作業で進むため、本工程のGPU20msや動画結果を未測定の新Buildへ移さない。再開時はこの凍結Product／Sourceと、必要な後発差分を区別する。文書の追記は実行時Sourceの変更ではない。

## 後続

次の品質優先は、近景の集光解像度・連続受光面、その後に実描画波面との一致とfirst-hit／動的放射fallback、反射方向／roughnessに応じたTemporalの順。現在の12.5cm格子や二次Filterだけでは細い焦線に達しない。GIFの色量子化・表示縮小をNative画素の品質認証へ読み替えない。成功済み397確認と4runを最初から繰り返さず、次の変更箇所と条件へ確認を絞る。

近景source／receiverの多重解像と連続area integration、実choppy／岸taper／runupとcaustic sourceの一致、全時刻包絡、一般Sceneのrefraction第一交点、広帯域の波と反射方向のTemporal品質、広いGlare／完全owned保存／安定60は別の残務。NativeAOT／SDK／他Target／一般LLM制作評価は本工程の認証範囲に含まない。
