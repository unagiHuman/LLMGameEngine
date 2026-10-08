# SSRの投影追跡・反射先filter・Temporal

2026-10-06の後続: [roughness対応GGX filter](screen-reflection-ggx-v1.md)／[代表確認](../plans/screen-reflection-ggx-progress.md)。以下のBilateral／Temporal契約は維持し、GGXは作者の明示選択で追加した。全反射点のMotion／材質・照明変化の検査は後続。

2026-10-06。公開C#から反射信号を構築し、材質応答・Probeとの合成は作者が選ぶ。[実Sceneの合成契約](screen-probe-hybrid-v1.md)、[追跡・空間filter](screen-space-quality-v1.md)、[Historyと再投影](spatiotemporal-screen-space-v1.md)を継承する。[主要結果・限界](../plans/screen-reflection-quality-progress.md)は実装の範囲と区別して参照する。

## 投影追跡

`ScreenSpaceReflectionProjected.Trace`は従来の`TraceRefined`とは別のopt-in入口で、同じ型付きColor／Depth／Normal／Roughness、World距離・thickness・maxRoughnessを受け、`ShaderScreenReflection`を返す。stepsは8〜64、精密化は1〜8。既定32／4。旧式と既存Shader ABI・保存形式は変更しない。

正常なfrustum内のray区間を12回の二分探索で切り、投影UV上の等間隔sampleをprojective補間でWorld rayへ戻す。front→backの最初のbracketを異なるtexel間でも精密化し、各midで実Depthを読み直す。最終候補をDepth差・thickness・自己交差条件で再検査し、無効なら条件を満たすcoarse hitを使う。設定・数値・所有権は既存の候補拒否へ接続する。

固定回数のscreen-space marchであり、全pixelのDDAやHi-Z階層探索ではない。薄面・Depth不連続・隠れ面・画面外・一度frustumを出たrayの再進入を保証しない。誤bracketで先の有効面を見落とす可能性も残る。steps増加と追跡方式を同時に変えた比較を、同じGPU予算での方式単独改善としない。

## 公開の反射信号recipe

```csharp
var reflection = ScreenReflectionAuthoring.Build(composer, scene, "reflection",
    new ScreenReflectionOptions(64L * 1024 * 1024)
    {
        GuideStorage = ScreenSurfaceGuideStorage.Buffer, // Deferred同frame guide
        Steps = 32,
        RefinementSteps = 4,
        Spatial = true,
        FilterReflectedSource = true,
        Temporal = true,
        ValidateReflectedSource = true,
        HistoryWeight = .8f
    });
// reflection.Resolvedを作者Color Passで読み、SpecularWeightを一度掛ける。
// BlendShadedで同じ反射項のProbe fallbackと交換し、base/direct/diffuseへ合成する。
```

`IRenderScreenOutputs`の同owner／Linear HDRを検査する。Buffer guideはDeferredに限定する。Image guideも公開選択肢だが今回の代表GPU確認はBufferである。返す`ScreenReflectionCompositionPlan`にはRaw／Filtered／Resolved、Guide／Identity／ReflectedSource、Historyと実Pass／typed Parameterを保持する。filter／Temporalを個別に無効化でき、旧追跡も`Trace=Refined`で明示選択する。AOや最終色の加算を自動生成しない。RGBAのRGBは入射HDR、alphaはconfidenceでありopacityではない。

反射先を使う構成では、既定の`ShareHitInformation=true`が一つのCompute Traceのhit recordをRaw／sourceへ共有する。[共有契約・費用](screen-reflection-hit-sharing-v1.md)を参照。Trace settingsは`Passes["hits"]`へ集約し、現在値を一度更新する。falseの従来経路では両Passを同じ値へ更新するか、構造候補を再authoringする。History weightはresolved Passの`weight`へ更新でき、再Cook・native新規確保を必要としない。無効値は旧Revision／描画を保持する。

## filterとHistoryの反射先検査

`ReflectionHistoryValidation.SourceRecord`は現在のhit UVからexact ObjectId low16／high16、source motion-valid、hit-validをFloat4／Noneへ保存する。missは全zero、valid IDは非zeroの16bit整数2成分、zは0／1。Graph所有権と非finite／不正recordを検査する。新登録はmotion-validが0の合法recordとなり、Temporalの利用だけを拒否する。

`ReflectionSignalFilter.Reflection`は既存3×3のreceiver ObjectId／view depth／World normal検査に、centreとtapの反射先ObjectId一致を加える。信号をconfidenceで重み付けし、current missは埋めずzeroを返す。source motion-validはfilterの一致条件に使わない。これで異なる反射先の色混合を抑えるが、同じObjectId内の色境界、サブpixel形状やGGX convolutionを解決したとはしない。旧`ScreenSpaceDenoise.Reflection`は維持する。

Temporalは既存receiver rigid Motion・Depth／Normal／exact IDでprevious donorを検査し、`RequireSource`で同じdonorの反射先ID一致と現在sourceのmotion-validを追加検査する。前RGBをcurrent 3×3 hit範囲へclampし、RGBとconfidenceを別にblendする。current missは即zeroになり、最終合成がProbeへ戻る。新しい登録が同じuint IDを使ってもsource motion-validが0となり古い色を拒否する。

Guide・receiver ID・反射・反射先IDの最大4 Historyを使い、既存上限を変更しない。Scene instanceの登録を毎frame作り直すとMotionが一致せずHistoryは使われない。照明／材質変更、Camera cutは作者が`ResetTemporalHistory`または`TemporalResetReason`で明示する。この検査は同じ反射点のMotion・normal／depth、材質・照明の同一性まで証明しない。全ゲームの状態移行や新Console操作は別工程である。

## 発見と比較

Catalog `screen-space.effects`から新Trace・recipe・filter・History検査を取得する。公開Scene／Material／Deferred／Color／Computeで組み立てた最小比較は`ScreenProbeQualityChecks.cs`。

```powershell
eng/engine.ps1 render probe ssr-quality --probe artifacts/screen-probe-hybrid/gpu-core-v10/room.spb --output artifacts/my-ssr-quality --shaders artifacts/render-resources/shaders-v1/a
```

outputは新directory。固定Shader製品と保存済み同RoomのSPBを使う。SPBのSource最新性を再証明したとは扱わない。比較用4出力は既存Extended Resource Profileを明示し、Standard／DPV512KiBなどの上限は維持する。mode PNGは実GPU中間HDRのCPU Tone preview、`gpu-final`は実GPU最終Capture。要求時の画像取得と通常Drawの転送を区別する。
