# 公開AO / SSRの空間・時間統合 v1

2026-10-04の「順番によろしく」による工程1。既存の画面効果・Hi-Z・空間filter・Temporalの公開契約を一つのC#制作構成へ接続する。結果は実行後に専用進捗へ記録し、ここでは完成を先取りしない。

`ScreenSpaceEffectsAuthoring.Build`は公開Shader / Compute / Color / Resourceだけで組み立てる便利テンプレート。作者がScene、prefix、明示StorageBufferBudgetと値・step・Temporal有効性を指定する。内部の固定Pass列やSample分岐を追加せず、所有候補・検査・保存へ同じ制作Jobで接続する。

```csharp
var scene = composer.Forward("scene", "world", "view");
var screen = ScreenSpaceEffectsAuthoring.Build(composer, scene, "screen",
    new ScreenSpaceEffectsOptions(256L * 1024 * 1024)
    {
        Temporal = true,
        HierarchyLevels = 3,
        AmbientOcclusionSamples = 16,
        ReflectionSteps = 16,
        ReflectionRefinementSteps = 4
    });
return screen.Output;
```

順序はRender相対Hi-Z → Surface Guide / exact Identity → AO / refined SSR → 同Surface 3×3空間filter → 効果別Temporal resolve → 合成。Temporalは現在の空間処理済み信号から近傍Clampを作り、前回のresolve済み信号を蓄積する。AOを前回の最終色へ重ね掛けしない。SSR current missは空間・時間とも0を維持する。

Guide、Identity、AO、SSRの4 Historyを作者の宣言で同じ完了frameへStoreする。Camera cut・Simulation branch・Tick後退は既存Reset、照明や効果設定の不連続は作者の`TemporalResetReason` / `ResetTemporalHistory`を使う。設定値の更新でhelperが暗黙Resetすることはない。

返却値はraw / spatial / resolvedのAO・反射、Guide / Identity、Hi-Z、4 History、全Passの実ID / Shader定義 / typed Parameterを公開する。独自のAmbient合成や追加Passには中間producerを再利用できる。テンプレートの最終合成は明示的な全色AO乗算＋confidence付き反射加算であり、一般BSDFや自動Ambient分離の完成とはしない。

3階層・Temporal有効では8数値Buffer、12制作Pass。TargetのToneを加えた13 Passと4 Storeが現在の上限に収まる。診断専用ComputeやTAAを常設追加する余裕はなく、未許可の暗黙削除をしない。必要時Tensor / History取得と、別の診断構成を使う。設定はCook前に有限値・範囲・所有を検査する。値変更は同IRのParameter更新で再Cook / GPU再確保を要求しない。

1080pの数値8本は209,433,600 B、Historyは別枠の二重bufferで265,420,800 B。数値Bufferの明示256MiB上限を総VRAM予算と混同しない。Image・Motion・共有slot・stagingを含むピークは実行時に記録する。

単一View・不透明rigid・Nearest donor・現在World Normal比較・現在可視Surfaceの再投影という既存の限定を維持する。反射元のMotion、壁越し漏れ防止、一般変形・透明、階層ray traversal、TAAU / TSRや広範囲動画品質は別の工程。所有製品の保存は512KiB / 展開8MiB / 各製品1MiBを維持し、GPU History pixelsは含めず別Rendererはcoldで再開する。

確認対象は空間の独立参照→Temporalの独立参照、移動 / jitter / 世代 / current miss / cut、保持診断の非advance、無効候補の旧warm保持、値noCook、所有保存・別PID cold一致、実1080p Present・通常画像転送ゼロ・資源回収。長時間性能や全旧回帰を日常の完成前提へ追加しない。
