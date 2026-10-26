# 2026-10-11 ローカル全セッションのmain統合

ユーザーの「全セッションの作業は停止」「いまの時点でfixとしてmainへ反映」という指示時点のソースを確定内容とする。元の作業checkout・indexを変更せず、未コミットのソースを一時indexによるGit snapshotへ保存してから、専用checkoutで統合した。生成ログ・cache・ビルド製品は新たなコミット対象に含めない。

## 統合対象

基点のmainは `7bfc08f`。

| セッション | ソースHEAD | 未コミット更新の最終snapshot | 内容 |
| --- | --- | --- | --- |
| 海・VFX制作 | `7b016f7` | `07db7dc` | 沿岸波、白波・着水泡、夜の焚き火、公開C#・素材・記録 |
| 物理エンジン | `f5bd2ec` | clean | 群衆Lab、米粒形状・持続接触・局所予測・球形CCD、接触準備の再利用 |
| 鹿肉サンプル | `c801e58` | clean | 自由切断・柔らかさ・材質・Jobs・処理再利用、未採用候補のprototype patchと再開記録 |
| ビルド／WebGPU | `3dfcde7` | `bbd7921` | 公開Authoring、Scene、Material、Motion・View History、CLI・WebGPU出力 |

render-thread・VFXのcleanな枝と、checkoutに付いていない17ローカル枝は既にmainの祖先で、未統合commitはない。`graphics-showcase-main/source`のdirty124ファイルは旧受理製品の凍結記録と全hashが一致するため、後続実装を巻き戻す統合は行わない。全セッション停止後のsnapshotも、上記最終snapshotとtreeが一致した。

## 競合・統合修正

- AGENTS、計画索引、制作素材索引は各分野の最新記録を保持し、同文・同IDの重複だけ整理した。
- ForwardFrameはmainの描画処理、鹿肉側の完了済みMesh buffer再利用、物理側の実描画サイズを使うCapture／readback修正を両立した。
- 新しいCampfireEnvironment／CampfireTextureAssetsを既存PipelineProbeのCompile linkへ追加した。
- 既存OceanSurfaceRecipeのdefault結果拒否テストは、戻り型を `OceanSurfaceExpressions` と明示して新Temporal overloadとのCS0121を解消した。拒否条件は維持した。
- 4対象refの変更pathの和集合320件を照合し、ソース・素材の反映漏れはなかった。

## 今回の必要な確認

固定.NET 10.0.401、Windows CoreCLR、既存ローカルpackageと各対象のlocked profileで実施した。

- 共通描画Authoring、PipelineProbe、物理Lab、RiceLab、SoftMeat、GraphicsShowcase.Live、WebGPU ToolのBuild：警告0／エラー0。
- 共通資源宣言・保存互換・不正入力：27項目成功。
- OceanSurfaceRecipe API：14項目成功。SoftMeat：2workersで39項目成功。
- 球形米1,000粒をTick288の保存点から4Tick再開し、従来Capsule米256粒も4Tick実行。各21項目が直前の検証済み版と完全一致、Failureなし・鍋からの退出0。
- 海・焚き火のLive Source Inspect：Compile／instance／Inspect成功、警告0／エラー0、候補回収。
- WebGPU Motion／Historyの出力とbuild-host確認：18項目成功。今回はBrowser GPU再実行なし。

証拠は統合checkoutの `artifacts/integration-*` と `artifacts/integration-build`。初回の通常CoreCLR restore／WebGPUの汎用RID指定によるprofile不一致は、既存の正しいlocked profileで修正した。package lock自体は変更していない。

既に各セッションで成功した長時間・全Runtime・GPU suiteは再実行しない。今回の統合を正式出荷受入、全Target認証、安定60FPS、米1,000粒の64Hz達成とは扱わず、各専用進捗の既知課題を維持する。
