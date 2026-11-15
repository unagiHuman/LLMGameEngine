# GLSL入口の進捗（2026-11-15、未統合）

作業branch `codex/glsl-entry-1`、基点 `dc724c14`、作業場所 `artifacts/worktrees/engine-dev-session`。`engine`へのmerge、pushと公開SDK更新はまだ行っていない。

5演算、条件付きschema 36、自前のGLSL構文解析・型付きGraph変換、明示入力と不透明Material／線形Color出力の接続を実装中。構文の範囲、有限性、座標とLODは [仕様](../spec/shader-glsl-subset-v1.md)。型付きGraphの既存上限と製品契約は緩めていない。

RTX 4070 Laptop GPUのComputeでSin／Cos／Sqrt／Log／Atan2のMathFとの差を記録。負の平方根と対数、未選択分岐およびView・Materialの非finiteを拒否し旧状態と資源回収を確認。Foldにbreak、関数、早期returnを含む小さな数値参照は実GPUで一致。元の5例はGraphに変換したが、指定された1080pゲーム画像は未実施。旧SDKと同じ式例のCook済み5ファイルは同byte。WebGPUは既存CookのWGSL生成のみ確認し、ブラウザ実行は未確認。CPUの構文・型・拒否・出力検査、Catalog出力上限、診断索引inventoryと対応表生成一致も限定確認。

現行 `AuthorShaderComposition.Create` はPostのsample mapとuniformを渡さない。SceneColorの任意UV sampleは `COLOR_SAMPLE_BINDINGS`、動的時間uniformは `COLOR_PLAN_UNIFORMS` と実証された。製品配線の変更禁止と要求されたiChannel0／iTimeを両立する方法、ならびに現在公開中の旧SDKで新APIを使うゲームを統合・公開前に検証する方法は、ユーザーへ判断を問い合わせ中。指定ゲーム・1080p画像・Release・verify群・統合・公開は未実施。実行ログと旧途中記録は共通rootの `artifacts/engine-glsl-entry-1/` に保持する。
