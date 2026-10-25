# 明示予算で128資源を超える最小例

`new-game.ps1 -Template scene-window -Name BudgetDemo` で生成し、ゲームの `Program.cs` をこのファイルへ置換する。`../state-checkpoint/StateCheckpoint.cs` もゲームへコピーする。SDKの `build-game.ps1 -Project <game>` でBuildし、生成DLLへSDKの `shaders` と新規出力先を渡す。NativeAOTも同じC#を使用する。

16×16の独立した組込Bloomを130件宣言し、完成Graphの資源数が128超であること、旧presetの拒否、実device／native所有量の取得、DPV7保存、全回収を確認する。描画結果の品質・60FPSを測る例ではない。

別processで同じ引数の後ろへ `--restore <最初の出力>/pipeline.dpv` を追加すると、呼出側の8MiB読込予算で復元する。両reportのcolorSha256を比較する。旧constは互換presetの値として保持され、新しい制作品には `RenderBudgetPolicy` と `RenderBudgetSupport.Query` を使う。WebGPUへのDeviceBudget指定は拒否される。
