# GLSL入口の進捗（2026-11-15、未統合）

作業branch `codex/glsl-entry-1`、基点 `dc724c14`、作業場所 `artifacts/worktrees/engine-dev-session`。`engine`へのmerge、pushと公開SDK更新はまだ行っていない。

5演算、条件付きschema 36、自前のGLSL構文解析・型付きGraph変換、明示入力と不透明Material／線形Color出力の接続を実装中。構文の範囲、有限性、座標とLODは [仕様](../spec/shader-glsl-subset-v1.md)。型付きGraphの既存上限と製品契約は緩めていない。

RTX 4070 Laptop GPUのComputeでSin／Cos／Sqrt／Log／Atan2のMathFとの差を記録。負の平方根と対数、未選択分岐およびView・Materialの非finiteを拒否し旧状態と資源回収を確認。Foldにbreak、関数、早期returnを含む小さな数値参照は実GPUで一致。元の5例は入口に必要な差分だけでGraphに変換し、既存のGPU presentation経路で1080p・tick 0の画像を保存。画像の合否閾値は設けずClaudeによる確認を待つ。raymarchのColor passは元条件2.387968ms、1反復目でbreakする別条件2.756608msで各1回、統計的な比較ではない。旧SDKと同じ式例のCook済み5ファイルは同byte。WebGPUは既存CookのWGSL生成のみ確認し、ブラウザ実行は未確認。CPUの構文・型・拒否・出力検査、Catalog出力上限、診断索引inventoryと対応表生成一致も限定確認。

SDK候補の標準export、例2本のStandard Cook、find-api、診断コード・配布入口の指定検査は通過。対応表34行の索引参照も確認したが、ゲーム生成・GPUを含む対応表の全検査ではない。`gl-default`／`gl-sample` は公開中の基点SDKから生成し、基点の `gl-default` はNativeAOT Release・完全検証・ZIPと既定画像hashの一致を確認、基点のskeleton指定検査も通過した。これは新しい候補SDKでの互換検査ではない。

既存の明示合成APIでは、SceneColorを `iChannel0` としてsampleし、ホストが時刻uniformを更新すると画素が変わることを実GPUで確認。現行 `AuthorShaderComposition.Create` はPostのsample mapとuniformを渡さず、同じ入口でSceneColorの任意UV sampleは `COLOR_SAMPLE_BINDINGS`、動的時間uniformは `COLOR_PLAN_UNIFORMS` と実証された。製品配線の変更禁止と要求されたiChannel0／iTimeを両立する方法、ならびに現在公開中の旧SDKで新APIを使うゲームを統合・公開前に検証する方法は、ユーザーへ判断を問い合わせ中。候補SDKでのゲーム検証、ホットリロード、残る指定verify、統合・公開は未実施。実行ログと旧途中記録は共通rootの `artifacts/engine-glsl-entry-1/` に保持する。
