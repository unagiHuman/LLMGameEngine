# GLSL入口の進捗（2026-11-15、未統合）

作業branch `codex/glsl-entry-1`、基点 `dc724c14`、作業場所 `artifacts/worktrees/engine-dev-session`。`engine`へのmerge、pushと公開SDK更新はまだ行っていない。

5演算、条件付きschema 36、自前のGLSL構文解析・型付きGraph変換、明示入力と不透明Material／線形Color出力の接続を実装中。構文の範囲、有限性、座標とLODは [仕様](../spec/shader-glsl-subset-v1.md)。型付きGraphの既存上限と製品契約は緩めていない。

RTX 4070 Laptop GPUのComputeでSin／Cos／Sqrt／Log／Atan2のMathFとの差を記録。負の平方根と対数、未選択分岐およびView・Materialの非finiteを拒否し旧状態と資源回収を確認。Foldにbreak、関数、早期returnを含む小さな数値参照は実GPUで一致。元の5例は入口に必要な差分だけでGraphに変換し、既存のGPU presentation経路で1080p・tick 0の画像を保存。画像の合否閾値は設けずClaudeによる確認を待つ。raymarchのColor passは元条件2.387968ms、1反復目でbreakする別条件2.756608msで各1回、統計的な比較ではない。旧SDKと同じ式例のCook済み5ファイルは同byte。WebGPUは既存CookのWGSL生成のみ確認し、ブラウザ実行は未確認。CPUの構文・型・拒否・出力検査、Catalog出力上限、診断索引inventoryと対応表生成一致も限定確認。

SDK候補の標準export、例2本のStandard Cook、find-api、対応表34行と3実GPU画像、skeleton既定・物理、診断コード・配布入口の指定検査は通過。`gl-default`／`gl-sample` は公開中の基点SDKから生成し、基点の `gl-default` はNativeAOT Release・完全検証・ZIPと既定画像hashの一致を確認。候補SDKで新規生成した既定skeletonの実GPU画像も同じhash。旧式のCook済み5ファイルは候補SDKと全byte一致。

再開方針2の許可に従い、標準Post入力を使用時のみ遅延宣言し、`AuthorShaderComposition` でSceneColor・tick÷64秒・実出力寸法を束縛する。共通ホスト経由の実GPUでSceneColor、時刻の0→1秒更新、実寸法と資源回収、時刻変更後の非finite拒否を確認。`gl-sample` は隔離候補SDKで同一PIDの定数更新、GLSL位置付きの構文・while拒否と各旧画像保持、NativeAOT Release・完全検証・ZIPに成功。tick 0・1080pの開発版と製品画像は全画素一致。製品79ファイルと実行fileの文字列検査でRoslyn等の開発道具は見つからなかった。統合・push・公開と、公開後の2ゲーム再束縛・代表再確認はこれから行う。実行ログと旧途中記録は共通rootの `artifacts/engine-glsl-entry-1/` に保持する。
