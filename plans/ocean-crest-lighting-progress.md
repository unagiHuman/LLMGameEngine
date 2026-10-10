# 波頭の方向性と泡照明の制作進捗

2026-10-10、10.86。ユーザーの「つぎよろ」に対応する。10.85の残務から、低いShore視点での波頭形状とB3の泡照明へ進む。[公開C#契約](../spec/ocean-crest-lighting-v1.md)／[前工程](ocean-reference-production-progress.md)。今回の限定API・本Scene実GPU・共有表示と回収は確認済み。

## 変更と確認範囲

- Reference＋Spectralの同clock二点FFT profileから、方向を持つ沿岸crestと整合する勾配／rateを制作する。水平mapping、既存source guard、Proxy／Legacyを保つ。
- 公開`WaterSurfaceAppearance.FoamRadiance`と検査済みatlas samplerの共有を追加。固定泡RGBを同SceneのSun／Sky／geometry Shadowへ接続する。
- 受理済み10.84の231 Vulkan Sourceから今回の三つのhelperだけを差し替えた限定製品を作り、Core／Rendering／Liveは再利用する。並行作業の全workspaceや全root Buildと混同しない。
- 旧nullのGraph／生成Source、値検査と候補失敗時の旧版保持を変更対象だけで確認する。成功済み旧suiteは繰り返さない。

## 結果

[限定Vulkan Build](../artifacts/ocean-crest-lighting/vulkan-build-receipt-v1.json)は231入力中3helperだけを差し替え、警告0／error0、Compile22.02秒。Vulkan DLL／PDB以外の17製品は受理済み10.84とhash一致。新製品は`artifacts/ocean-crest-lighting/build/product-live-v1`。全root Build、他の後発Source、SDK／NativeAOT／他Targetの認証とは区別する。

最終ゲーム入力は[stage-v2](../artifacts/ocean-crest-lighting/stage-v2/freeze.json)の23入力／16C#、10.85から変更5入力。Shore Source SHAは`51d85927ed13f70bbb4da587f0abe1e365a86949627f1597c36b574119096e6e`。CPU Inspectは[Shore](../artifacts/ocean-crest-lighting/inspect-shore-v2.json)、[Reference Runup](../artifacts/ocean-crest-lighting/inspect-runup-v2.json)、[Legacy Runup](../artifacts/ocean-crest-lighting/inspect-legacy-v2.json)がpassed。Runup Cameraの初期高さ6m・後方15mは変更していない。Source SHAはmanifestのModule選択も含むため、ShoreとRunupを同一hashと扱わない。

[独立数値微分](../artifacts/ocean-crest-lighting/crest-profile-checks.json)は包絡2457条件／非identity current mapとsame-world eventのchain400条件を確認。最大空間差1.128e-10／固定world rate差4.231e-10、岸weightの端点差6.422e-6（step1e-6）。Malformed6条件はguard政策の数値モデルで、GPU拒否の証拠ではない。

最終[実画面](../artifacts/ocean-crest-lighting/recording-v2/consumer/aureole-720.png)／[12秒の実録画](../artifacts/ocean-crest-lighting/recording-summary-v2/preview.gif)／[表示と製品の集計](../artifacts/ocean-crest-lighting/recording-summary-v2/summary.json)／[末尾泡field](../artifacts/ocean-crest-lighting/tensor-summary-v2/tensor-summary.json)。集計179項目にはhash／Cook／Capture／回収の確認が含まれ、179個のGPU機能試験ではない。

再現の入口は`assets/showcase/tidal-cove/run.ps1`。SourceDirectoryは`artifacts/ocean-crest-lighting/stage-v2/source`、ProductDirectoryは`artifacts/ocean-crest-lighting/build/product-live-v1`、ShaderDirectoryは`artifacts/ocean-quality-q1/fixed-shaders/a`を明示し、Shore／Reference／SunSkyと[実行条件](../artifacts/ocean-crest-lighting/recording-v2/run-conditions.json)を使う。出力先は新しい名前を選ぶ。凍結したwrapperは出所の証拠として保存し、通常の起動には正規wrapperを使用する。

| 項目 | 最終Shore run |
|---|---|
| 表示 | producer1920×1080／共有Swapchain1440×810 scaled、720実Present／Camera719変更。通常画像readback0／CPU画像転送0 |
| 構成 | 24作者Pass／4History、世代各1。全Shader最大Native32／nodes3256／resources8。水ColorはNative32／nodes716／resources8で、新しいSun Shadowとatlas共有を実受理 |
| 波頭の費用 | Geometry nodes543→726、coast field1120→1303、Nativeと資源数は維持。lag sampleの計算費用は増え、速度改善を主張しない |
| 明示診断 | 720後だけ256×128 RGBA32F、524288bytes／全131072float finite。coverage最大.777376／平均.104091。全frameの全field finite証明とは区別 |
| 回収 | producer804/804／Discovery76/76／consumer25/25、export／NT9/9、outstanding0／ALC0、failure／cleanupFailureなし |
| 性能 | Profileあり、warm30とCapture frameを除く632件。GPU stage合計中央値16.68688ms／p95 17.390304ms、Draw wall中央値20.09945ms／p95 24.1782ms、最大41.5578ms |
| 起動・容量 | firstPresent90.028秒、game Compile1.114秒。診断込みnative peak860223824bytes、全Scene owned8MiBは未再認証 |
| 録画 | 実PNG60枚を960×540／200msへ符号化、GIF5fps／補間0。Capture cadenceを表示FPSへ読み替えない。3水際周期・loop連続は未認証 |

GPU spansは共有publication／Presentを含まない。Capture隣接の影響は残し、異なるCamera／Profile条件の10.85との改善率を算出しない。安定60未達。目視では岸方向のwave profileと泡の変化を確認したが、まとまった砕波、泡の立体感、水平線の灰色帯、丸い岬・素材・雲の仕上げは残る。

## 失敗原本とAPI確認

- stage-v1の最初のSource Inspectはlag側のnullable警告CS8604でCompile拒否。非nullの呼出しへ統一し、失敗原本を保持した。後発のstage-v2だけを実GPUへ渡した。
- checker初回baseline-cpu-v1は共有fixtureのComputePair＋Surface guideをschema19にしたため拒否。同じ公開`OutlineComputeValidation`政策を旧・新fixtureへ明示しschema23を選ぶ。比較条件を緩めず、baseline-cpu-v2で旧実製品を採取した。
- 新checker verified-v2のCPU60項目はpassed、GPU fixtureのCanonicalStateとStateSha256が不一致でFRAME_STATE_HASHとなり、GPU作成前に停止。fixtureの第四引数を正しいUTF8 SHAへ修正し、原本とエンジンを変更していない。
- 最終は[verified-v3](../artifacts/ocean-crest-lighting/verified-v3/report.json)の82項目（CPU60含む）がpassed。[実旧製品のbaseline-cpu-v2](../artifacts/ocean-crest-lighting/baseline-cpu-v2/report.json)と4種のnull recipeのSignal／Color／WithOptions更新ColorのIR JSON／生成HLSL／Uniformを完全比較した。型付きowner／semantic、atlas sampler同参照・資源1件・foreign owner拒否も確認。
- 64×48の小GPUはcoverage0のexact保持、coverage1の黒／HDR radiance、WithOptionsのFoamColourよりcallback優先を確認。負値・上限超、clearに隠れたNaN、構造診断に隠れたInfinityの4候補で旧成功の保存／画面／revision保持を確認した。Discovery76/76と8owner各201/201、live0／allocation0。別範囲のmain runの回収件数へ合算しない。

新APIの三つのhelperは以後変更せず、同じProduct-live-v1を本Sceneとcheckerへ使用した。成功済み確認を再実行して後発Sourceの差分を追わず、凍結ProductとゲームSourceを今回の根拠とする。独立数値fixtureの大量条件数、集計179項目、focused82を合算した「GPU試験数」は出さない。

## 残る品質

次はB3の波頭透過光と水の散乱色を同Sun／Sky・明示した波頭厚さへ接続し、その後に白波の立体形状を仕上げる。今回の方向付きprofileは高さの非対称化で、水平前傾・overturningではない。泡と水のvolume光学、素材・岬・空、遠景Depth／Motion／一般LODは継続。安定60、完全owned8MiB、NativeAOT／SDK／他Targetを今回の結果へ読み替えない。
