# Shader式の入口：区切り2a

2026-11-10。`origin/engine` `ac8107c` を基点に、既存の型付きShader Graphへ式を変換する `ShaderExpressionCompiler` を追加した。構文・境界は[仕様](../spec/shader-expression-compiler-v1.md)、結果と実行条件は共通rootの `artifacts/engine-standard-parts/stage2a/report.md` を参照。文字UI、トーン、動く影は対象外。

入力と2D資源を明示的に束縛し、複数行 `let`、数値演算、比較、eager選択、swizzle、限定builtinを既存nodeへ下げる。意味を暗黙に外さず、Nativeを追加しない。失敗候補ではGraphを破棄する。SDKのAPI index／find-api／Catalog／最小例とNative診断Hintに入口を追加し、既存Graph・Native予算、保存形式、既定描画を維持する。

CoreCLR・NativeAOTの代表CPU条件は各80成功。検証用SDKを専用worktree内に生成し、型名とNative診断コードによるfind-apiを確認した。Bの水面・濡れ履歴の一部をコピーで23個のletへ置換し、固定SlangでComputeをCook、B全体も14製品をCookした。実GPUはSDK例と手組みGraphの128 floatが同bit、失敗候補後に旧rendererと数値出力を保持、110資源を全回収した。GPUロックを取得して実行し、終了後に自分のロックを解放した。

一般HLSL、全builtin・全資源種・全Stage／Target、既定画像baselineの画素比較、画像品質・時間品質、全frame 60FPS、正式受入は対象外。エンジンmerge・push・SDK公開は行わない。
