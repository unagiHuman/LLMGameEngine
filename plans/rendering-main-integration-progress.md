# 描画機能のmain統合とレンダースレッドの開始点

2026-10-08のユーザー依頼により、このセッションの描画機能をmainへ統合し、その状態からレンダースレッド開発を始める。実装の固定点は10.59、追加文書は[海の参照品質ロードマップ](ocean-reference-quality-roadmap.md)。別チャットで進行中のQ0／Q1実装は今回の統合に含めない。

## 統合範囲

元checkoutは `codex/learning-walk-experiment`／`cdba8f3b09aec8a28ee9fc997b071376f875726c`。元の作業ファイル・通常indexを変更せず、描画依存を私有overlayへ選択コピーし、snapshot `b1a6c150` を作成した。統合作業はmain `85bcd91` から作成した独立worktreeで行う。

- 公開Shader／Pass／Resource／History、Probe／SSR／GI、大気／雲、Compute海面／FFT／泡／Motion、Material fieldと沿岸の湿りを含む描画ソース・制作例・契約文書。
- 描画に必要なConsole、Gameplay.Development、GravityGate Sample／開発template、CLI／起動・検証helper。
- main側の先行7commitを保持する。差分Build、製品検証、Console mirror／cache、入力検査、ゲームとエンジンのBuild分離、独立バイナリSDK、Build操作・スキルは、描画側の古い実装で上書きしない。

`AGENTS.md` と `plans/README.md` の競合は、mainのBuild／SDK記録と描画記録を両方保持して解消する。`DevelopmentBuild.cs` はmainの現在のBuild経路を基礎とし、描画側の必要な修正だけ統合する。

## 固定したソースと除外

選択overlayは472file。`artifacts/rendering-main-integration/overlay/.integration/manifest.json` に選択path・bytes・hash・除外とコピー側の復元処理を記録した。10.59の451file fingerprint中、overlay対象284fileは283fileがhash一致した。未コピーの残り167fileはこの数字による照合済み扱いにしない。

Tidal Coveの `Scene.cs` だけ、`artifacts/ocean-quality-q1/before-source/Scene.cs` の比較用Camera調整を保持する。初期Beach eye `(-7, 1.75, 8)` と移動経路・向きの調整で、旧FFT・材質・雲・光学recipeを使う。期待10.59は14225bytes／SHA256 `34c05848e87f27e97d7c7939d8c73566e79dc51bca40ecfe68a597525bcdde2c`、今回コピーは14222bytes／SHA256 `08c44d2993eb846e04133448fd3aa7769c326c81f89854f5898b9a17b363a89c`。完全に同じ10.59画面や同じSourceとは説明しない。

`Module.cs`／`Pipeline.cs`／Live manifest、run script、FFT authoring、Catalog、Probe dispatch、ShaderCompilerは10.59hashへ復元した。Q0／Q1で追加されたwave RMS／spectrum診断、素材／大気appearance、別視点manifest、Texture footprint／Fragment derivative拡張を除外した。これらの除外APIへのソース参照はコピー時の確認で0件。

LearningWalkのSample／実験／script／進捗、別作業の物理logging skill、rootのproducer／consumerログを含めない。共有READMEのLearningWalk2行と、未追跡物理skillを参照するAGENTSの節はコピー側だけ除いた。mainに既存のBuild skill・SDK文書は保持する。元checkoutで進行中の仕事は変更しない。

## 確認状況と次

統合後のWindows CoreCLRでは、PipelineProbeとGraphicsShowcase.LiveのBuild（警告0／error0）、water-api-probeの92検査passedを確認した。Console開発構成（EnableGameDevelopment=true）のBuildも警告0／error0で成功。統合後GPU全回帰・NativeAOT・SDK全組合せ・CIは未実施。過去の10.59結果は[Material field・沿岸の進捗](material-fields-and-coast-progress.md)にあるが、mainのBuild／SDK更新を合わせた統合結果の証拠として流用しない。結果原本はこのcheckoutの artifacts/main-integration-api.json と artifacts/main-integration-build/、Probe製品は .cache/cli-build/artifacts/coreclr-False/ へ保存した。

統合後は専用の常駐レンダースレッドでRendererの生成・命令実行・GPU待ち・破棄を所有し、容量制限付きキューで確定した描画入力と完了を渡す実装から始める。初回は既存Fence待ちと公開描画契約を維持する。CPU準備のJob化と複数frameのGPU同時進行は後続工程とし、スレッドを追加しただけでGPU時間や安定60FPSを改善済みとしない。
