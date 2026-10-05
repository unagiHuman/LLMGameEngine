# 公開Temporal AO・SSR — 実装進捗

2026-10-04の「よろしく」。[標準C#制作ロードマップ](llm-rendering-authoring-roadmap.md)のS5について、公開MotionからAO / SSRを別々に時間方向へ蓄積する限定実装を追加した。[契約・標準C#制作例](../spec/temporal-screen-space-effects-v1.md)を参照する。元[AO / SSR](screen-space-effects-progress.md)・[Motion / TAA](temporal-rendering-progress.md)は各時点の成果として保持する。

## 公開APIと構成

- `RenderMotionShader.SurfaceIdentity` / `SampleSurfaceIdentity`で現在のR32_UINT ObjectIdを`(low16, high16, 0, valid)`へ正確に分割し、数値Historyへ保存できる。既存Motion descriptorを再利用し、新しいGPU attachmentやbindingを増やさない。この操作だけIR11を使用し、MotionのみのIR10 / source / ABIとPlan8を維持する。汎用CPU evaluatorではハードウェアidentityを具体的な診断で拒否する。
- `TemporalScreenSpaceEffects.Reproject`は前UVを同じNearest donorへ揃え、Depth・World Normal・exact ObjectIdとMotionの登録世代を検査する。Decision / HistoryUv / HistoryAcceptedを公開し、数値Computeでも履歴を拒否した場所を確認できる。
- `SurfaceGuideRecord`、`AmbientOcclusionRecord`、`ReflectionRecord`とAO / SSR別のResolveを追加。現在の有効3×3近傍へ旧信号をclampし、効果ごとのweightで蓄積する。SSRのcurrent missは即0とし、旧hitを残さない。
- Guide / Identity / AOの数値HistoryとSSRの色Historyの計4枠、公開Compute / Color Pass / 明示Storeで構成する。`ApplyAmbientOcclusion` / `AddReflection`で保存信号を最終色へ合成し、alphaを保持する。通常の制作例に独自Shader文字列や固定Pass列の変更を要求しない。
- `RenderAuthoringJob`からCook・所有候補・値更新・診断・DPV3保存へ接続する。候補失敗時は旧warm History / Motion / Revisionを保持し、再起動は所有製品からcold開始する。GPU結果をSimulationの権威あるStateへ戻さない。

## 確認結果

Windows x64 / NVIDIA GeForce RTX 4070 Laptop GPU / Vulkan 1.4.341。CoreCLRは[新機能run-v4](../artifacts/temporal-screen-effects/run-v4/report.json)と[Motion / TAA回帰](../artifacts/temporal-screen-effects/regression-core-v1/report.json)、NativeAOTは[統合run-v2](../artifacts/temporal-screen-effects/integration-native-v2/report.json)。[集計](../artifacts/temporal-screen-effects/summary-v1/report.json)はraw結果から作成したderived資料である。

|確認|CoreCLR|NativeAOT|
|---|---:|---:|
|新機能CPU / 実GPU検査|76成功|76成功|
|既存Motion / TAAの関連回帰|50成功|50成功|
|新機能正常Renderer / 別PID復元|7 / 1|7 / 1|
|関連回帰正常Renderer / 別PID復元|6 / 1|6 / 1|
|全15 Rendererのlive / allocationBytes|0 / 0|0 / 0|

実AOとray-marched SSRを入力にし、既存の独立world-space参照とのAO visibility / SSR confidence一致を維持した。静止・jitter / 物体移動・遮蔽変更の独立Motion最大差は`1.1920929E-07`、同じdonorを使うDecision最大差は`5.9604645E-08`。独立AO / SSR Resolveとの最大差は0。固定float許容差0.003は変更していない。

同じDepth / Normalに別ObjectIdがいた場合、World Normalの変更、同じuint IDの登録世代変更、cutに対する履歴拒否 / cold化を確認した。`0x80000000` / `0xffffffff`を含む整数identityが前frameの保存後も正確に一致する。画面内の反射元が移動してcurrent missになった場合に旧反射を落とし、型付き合成のalphaを保持する。

制御した静止信号に空間checkerと交互noiseを与えた8frame fixtureでは、後半6frameのフレーム間差の二乗量は入力に対してAO `0.04000000596047031`、SSR `0.040000035762792256`。これは限定信号に対する蓄積効果の確認であり、一般的な動画画質、ghosting抑制や実シーンのSSR品質の認証ではない。

保持Preview→fullは同じ完了frameをcopyし、Historyを二度進めない。通常Drawの画像readback / CPU画像copyと新規native資源は0。weight1.1 / Normal閾値1.1のcold候補は`COLOR_PASS_NONFINITE_RESULT`で拒否し、旧4HistoryとMotion / Revisionを保持した。AO weight0.7 / SSR weight0.6への更新はCook / native資源再作成なし。現在値を含むowned DPV3は397,363 bytesで、512KiBの保存予算を維持。元C# / authoring参照のない所有Rendererと別PIDのcold色は一致した。

Catalog v5は17契約・32,508 UTF-8 bytesで32KiBを維持する。`screen-space.effects`から新API / 契約 / 制作例を取得できる。最大4History / 16 user Pass / 32 Native関数等の既存予算は増やしていない。

## 初回失敗と日常確認

初回BuildはfixtureのCapture型が`PipelineFrameCapture`になっていたCS1503で失敗し、実際の`ForwardFrameCapture`へ修正した。[run-v1](../artifacts/temporal-screen-effects/run-v1/report.json)はcompact JSONへ空白付き置換を行ってschema偽装を作れていなかった確認コードの失敗で、JsonNodeによる変更へ修正。[run-v2](../artifacts/temporal-screen-effects/run-v2/report.json)は新しいidentity helperが制限されたNative式で未対応の`any`を使っていたため拒否され、明示ORへ変更した。checkerも標準の浮動小数演算で構成し、Native式の許可リストを広げていない。失敗原本は保持する。

73項目の[run-v3](../artifacts/temporal-screen-effects/run-v3/report.json) / [Native統合v1](../artifacts/temporal-screen-effects/integration-native-v1/report.json)成功後、ゲーム側の合成も型付き公開APIへ接続し、alphaの3確認を加えた完成Sourceを上記76項目で確認した。確認後の文書変更は差分確認とし、実GPUを繰り返していない。

通常確認は`eng/verify-temporal-screen-effects.ps1 -OutputDirectory <new> -Gpu`。両Runtimeを逐次Build / GPU実行し、直接関係するMotion / TAAと各別PID復元 / 回収を確認する。今回CoreCLRは完成build-v5の新機能と関連回帰を直接実行し、NativeAOTのみ完成Sourceのscriptを実行した。共有objを触るBuildとGPUは排他。全旧回帰 / clone / CI / 正式保存点の監査は追加していない。

## 限定範囲と次の依存

単一View・不透明rigid・Nearest donorの限定実装。現在 / 前World Normalを直接比較するため回転時は保守的に拒否し得る。反射を受ける面のMotionを使用し、反射元 / hit位置のMotionは扱わない。照明・roughness・反射元の急変は作者がResetを選ぶ。DecisionまたはResolve Recordの有限出力検査で不正構成を拒否し、BoolのHistoryAcceptedだけの可視化をvalidationの代替にしない。旧TAAへ新しいNormal / exact donor ID検査を自動追加していない。

次は公開Resource / Pass上のHi-Z、SSR refinement、空間denoiseと必要なmaskを検討する。GPU validation layer / 1080p性能・安定60 / Console・SDK / 他Target / skin・deformer・透明 / 複数View / TAAU・TSR / 広範囲動画画質 / LLM制作成功率は今回未認証である。
