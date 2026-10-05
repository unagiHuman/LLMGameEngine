# 公開Render GraphとTarget別構成 — メインセッションへの引継ぎ仕様案

作成: 2026-10-04。状態: サイド会話で整理した設計提案。今回の変更は本書の保存のみで、API名・CLI例・Target構成は未実装の提案である。メインセッションへの伝言用であり、本文の工程一覧を一括実行許可として扱わない。着手範囲はメインセッションの最新指示で決める。

## 目的

LLMと人間が同じ公開C# APIで描画全体を組み立て、ゲームのScene・Material・Shaderを共有したままTargetに応じた描画構成を選べるようにする。

GPU Pipelineと描画実行計画は必要である。ただし、エンジン内部の固定Pass列を制作の唯一の入口にしない。公開宣言から検査・生成する実行計画を中心とし、Forward、Deferred等は公開契約上の再利用可能な構成テンプレートにする。現在のPipelineを破棄せず、既存Forwardを最初の実行方式として利用する。

## 参照と現在地

- [計画書索引](../plans/README.md)
- [長期描画設計](llm-rendering-development-architecture.md): 特に§2の交換可能な描画方式、Capability、共通MaterialとGraphの責務。
- [UE機能対応表](ue-rendering-capability-roadmap.md): R02/R03/R06、D2/D3/D5/D7/D8/D11。
- [公開描画構築API](render-composition-v1.md)、[Surface契約](material-surface-v2.md)。各文書の初期制限は最新の進捗・ソースと照合する。

2026-10-04の読み取りでは、Scene Builder、型付きShader/Surface、Color DAG、Sampling、History、Plan保存、候補失敗保持、CLI/Inspectの基盤がある。`RenderGraphCompiler`は依存・access・Barrier・寿命を検査する。現在のScene描画はForward中心で、Color Graphが存在することを任意のGeometry/Lighting Passを公開制作できる証拠とはしない。

主な接続点は `src/Engine.Rendering/RenderGraphContracts.cs`、`src/Engine.Rendering.Vulkan/ColorPipelineBuilder.cs`、`src/Engine.Rendering.Vulkan/ForwardRenderer.cs`、Shader/Material authoringと既存Development Sessionである。並行して進むMaterial Program/Binding等の最新変更を着手時に確認し、古い制限の記述を根拠に重複実装しない。

## 責務の分離

|層|責務|
|---|---|
|制作宣言|Scene/View/Geometry/Material/Light、Shader式、Pass/Resourceの入出力をゲーム側が構築する|
|表現要求|必要な表現、必須/任意、許容する代替方式・品質をゲーム側が宣言する|
|Device Capability|Backend・Deviceが実際に利用できる形式、usage、Stage、limits、XR等を報告する|
|Target Profile|公開テンプレートと品質方針。要求とCapabilityに従い構成を生成する|
|Graph Compiler|構成を検査し、順序・同期・寿命・GPU実行設定を生成する|
|Runtime|Cook済み計画を実行し、Present、候補交換、資源回収、必要時診断を行う|

Target名だけで能力を決めない。Capabilityの有無、Backend実装済み、対象実機で検証済みを区別する。Profileもゲーム側C#で構築・変更・保存でき、LLMが生成された構成をInspectして修正できる。

## 公開契約

### PassとResource

- Passはstable ID、Shader/Packageの由来、入力・出力、access、要求Capability、実行種別を持つ。Resourceは形式、extent、色空間/意味、usage、所有権、external/history区分を宣言する。
- 最初の公開Geometry Passは現在のForwardを包み、Scene/View/Material入力からHDR ColorとDepthを出力する。独自Fog/Postへ公開ハンドルで接続する。
- 初期実装は対応する形式・Stage・accessを限定してよい。未対応を具体的な診断で拒否し、任意Shaderや任意dispatchが完成したように見せない。
- Shader式Graph、GPU Pass Graph、制作Jobは分離する。Native Shader/Passと新Backend能力の追加は拡張経路を持つが、通常の表現制作には固定Shader原本やSample分岐の編集を要求しない。

### 表現要求と選択

- 必須要求を満たせなければcompileを失敗させる。任意要求の省略や別方式への置換は、制作側が宣言した許容範囲に限定する。
- 例: Reflectionという要求にProbe/SSR/RT等の実装候補を登録する。これらは同じ画質ではないため、適用範囲・品質差を報告する。現時点で未実装の候補は選択できない。
- 独自PassをProfileが無断で削除・置換しない。移植不能ならPass ID、要求能力、Targetの不足、修正可能な選択肢を返す。
- 共通Materialの意味を保持する。新方式へ表現できない属性やClosureは拒否または明示許可された代替にする。任意Materialを無損失にG-bufferへ変換できると仮定しない。

### Compile、保存、切り替え

- 正規宣言、Profileの版と設定、選択結果、Shader/Package/ABI、Backend条件を区別して保存する。実行中Uniformも既存の所有保存契約に従う。
- Cook/Cache identityへ実行結果に影響するProfile・Backend・ABI・Variantを含める。Uniform値だけの更新で全Cookをやり直さない。
- Target選択はまず起動/Cook時、同Deviceの品質Profile切り替えは候補compile→検査→公開のtransactionとして扱う。別OS/Deviceへの変更を同一process内の切り替えと混同しない。
- 候補の失敗時は旧Plan、Uniform、warm Historyを保持する。成功時のHistory保持/Resetは互換条件を定義し、単なるProfile名の一致で保持しない。
- GPU完了を確認して旧資源を回収する。通常表示へ診断readbackやCPU画像転送を追加しない。診断用画像と表示解像度の予算は分離する。
- ShippingはCook済み実行とNativeAOTを維持し、描画結果を権威あるSimulationへ直接戻さない。

### CLI / Inspect

機械可読の診断に、要求、検出Capability、採用方式、許可された代替と理由、非対応Pass/Resource、実行順、同期、資源寿命、出所を含める。性能予算は目標と実測を分け、Profileの選択だけで達成としない。

将来の操作の意味は「Target/Profileを指定してcompile」「構成と選択理由をinspect」「候補Profileをapply」。既存CLIとの整合を確認して名前を決める。本書はCLI実装済みの証拠ではない。

## Target方針

|Target|設計候補・扱い|
|---|---|
|Windows標準/軽量|最初の実装対象。両方とも既存Forwardを使い、Post構成や解像度等の明示差で切り替えを成立させる。新方式なしでも共通制作と選択契約を確認できる|
|Quest 3 standalone|Forwardを基準に、必要に応じClustered Forward、Multiview、固定Foveation、MSAA、少数Passを検討。能力と実機計測に従う。PC接続VRは別Profile|
|Switch 2|Clustered/Visibility Buffer/限定RT等は候補。公開ハード仕様だけでSDK/API対応や性能を認証しない。対象Backend・SDK・実機検証後に利用可能なProfileとして登録する|
|Windows高品質の発展|Clustered、Deferred、Visibility Buffer、限定RT等を同じ公開契約へ追加する。方式の新しさだけで既定を選ばない|

Quest向け推奨の根拠は[Meta Forward/Forward+推奨](https://developers.meta.com/vr/documentation/unity/unity-best-practices-intro/)、[固定Foveation](https://developers.meta.com/horizon/documentation/unreal/os-fixed-foveated-rendering/)、[タイルGPUとMSAA](https://developers.meta.com/horizon/documentation/unity/unity-openxr-settings-quest/)。GPU内部のTile-Based Deferred RenderingとエンジンのDeferred Shadingは別の概念。

Switch 2のRT Core/Tensor Core/DLSSの公開説明は[NVIDIA公式](https://blogs.nvidia.com/blog/nintendo-switch-2-leveled-up-with-nvidia-ai-powered-dlss-and-4k-gaming/)。ReSTIR/RTXDI/MegaLightsの対象機対応や60FPSを意味しない。

## 実装順と最小受入

1. **Capability・要求・Profile・選択診断**: 対応済みWindows能力を報告し、必須不足・許可なし代替・非対応独自Passを拒否する。データ型の追加だけで完了としない。
2. **公開Forward Pass**: 現行Rendererと保存/Inspectを再利用し、ゲーム側だけでScene→Forward→独自距離Fog→Tone/Presentを構築する。既存経路との画像比較を行う。
3. **最小の一般Pass/Resource**: 上記の実GPU入出力を扱える範囲から公開する。未宣言access、依存不整合、形式/色空間/所有権違反を検査する。全面的なRHI公開は初回の必須条件にしない。
4. **Windowsの2 Profile**: 同一Scene/Materialを変更せず標準/軽量構成へ切り替える。生成Graphと選択理由をCLIで示し、保存/別Runner復元、失敗保持、成功時のHistory方針と旧資源回収を確認する。
5. **新方式・他Target**: 複数Lightなどの依存を満たしてClusteredを追加する。QuestではXR Backend/Multiview/Foveation等、Switch 2ではSDK/Backendを別受入にする。

初回の完了条件は「公開APIのみの制作例」「Windowsの実GPU実行・Present」「2 Profileと理由のInspect」「保存・復元」「失敗時の旧版保持」「切り替え後の資源回収」。画像差・CPU/GPU時間・メモリは明示したfixture/条件で測定し、安定60や他Targetへ拡大解釈しない。変更に必要な確認へ絞り、重複した全面検証で後続開発を止めない。

## メインセッションへの短い伝言

現行Pipelineを廃止せず、公開Render Graphを中心に一般化してください。Forwardを最初の公開Geometry Passとし、Scene/Material/Shaderを共通に保ったまま、表現要求とDevice Capabilityから公開Target Profileが構成を生成する形を目指します。まずWindows標準/軽量の2 Profileで、実GPU接続、Inspect、保存/復元、失敗保持まで成立させます。独自Passの暗黙置換を禁止し、許可された代替と理由を診断します。Clustered/Deferred/Visibility BufferやQuest/Switch 2は、この共通契約の上へ段階的に追加してください。本書は提案であり、着手範囲はメインセッションの最新指示で決めてください。
