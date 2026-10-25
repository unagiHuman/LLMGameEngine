# Shader部品の制作診断とLive Game View V1

Shaderを公開C#で組み立てた後も、部品の入力・出力・実resource・呼出し元を辿れるようにする。[部品契約](shader-components-v1.md)と[resourceを持つ海部品](ocean-resource-shader-components-v1.md)を使う。診断はIR・Cook依存・GPU資源から独立した制作metadataであり、表現や実行上限を変更しない。

## 公開API

`ShaderGraphBuilder.InspectComponentDeclarations()` は各Composeの明示port名、GPU型／semantic、actual node IDとSource、resource portからShader binding名への接続、Compose呼出し行、既存の構造費用を返す。既存`InspectComponents()`の構造receiptも維持する。値の型とsemanticが同じ入力の意味の取り違えは自動証明できない。

`ShaderProgram.HasComponentAuthoringMetadata` はfresh C# Buildでtrue、canonical IRのcold ParseJsonでfalseになる。freshで部品数0と、coldのreceipt欠落を区別する。`ShaderAuthoringInspection.InspectComponents(program)` はBuild時snapshotの独立した配列を返す。配列や入れ子配列の変更はProgramへ戻らない。Graph owner、作者callback、GPU objectはsnapshotに含まれない。

Build／BuildSurface／BuildComputePairは成功した部品receiptをIR外に保存する。入力と返却root、allowed Stageと実Program.Stageを区別する。ComposeのCallerFilePath／CallerLineNumberはmetadata専用であり、IR nodeのSourceSpanを置き換えない。Shaderのcanonical JSON・hash・生成Sourceにこのmetadataは追加しない。cold保存から部品名や組立て方を推測しない。

`RenderAuthoringBuildResult.ShaderInspections` はComposerへ渡した元ProgramをCook前に収集する。Color／Compute／ComputePair／Material、Deferredのprimary／追加output／layer lighting、default surfaceをsubject別に示す。通常ShaderDefinition.Samplesではbinding名からproducer resource ID・filter・addressへの二段接続をコピーする。Cube／Shadow／Deferred lighting固有Bindingのproducer詳細はこの配列から推測しない。既にCook済みPackageを`c.Resources`／`c.Graph`へ直接接続した経路の作者receiptはこのcollectorの対象外である。全Planの部品網羅を保証するものではない。

回復可能なBuild失敗では、それまで収集したShaderと構造化diagnosticを返す。失敗したComposeの部分Graphを有効なProgramとして保存しない。`ShaderInspections`を取得して変更してもBuildResult内部のsnapshotへ戻らない。構造費用は全Surface／Temporal／ComputePair rootを含み、未到達式のeager検査とDCEなしを維持する。入れ子部品の費用は重複するため単純に合算しない。

## Liveから確認する

Live hostは候補Compile／Compose後のsnapshotを収集し、受理時だけActive revisionを入れ替える。拒否候補はLatestCandidateとして診断を残し、ActiveのSource／revision／部品構成を保持する。DeltaでRendererを再利用しても、新候補の制作metadataを受理する。旧Planやcold Packageから回収し直さない。

Live出力の`component-inspection.json`はActiveとLatestCandidateを分けて保存する。専用source生成serializerを使い、独立した2MiB診断上限を設ける。上限超過や保存失敗は`ComponentInspectionFailure`として報告し、描画候補の受理を診断保存だけの都合で取り消さない。`component-inspector.txt`と表示textは最大65,536文字のpreviewで、超過を明示して完全JSONへの参照を示す。毎frameのGraph走査・snapshot生成・完全metadata転送は行わない。

Live Game Viewで **I** を押すと、選択・コピー可能な読取り専用のShader部品一覧を開く。独立したowned Windowを使い、GPU画像のextentとSwapchainを変更しない。一覧を閉じてもGame Viewは継続する。受理構成、直近候補の失敗、subject／Shader／Stage／IR hash、部品の型付きport、実Texture・Buffer接続、C#呼出し行、構造費用を確認する。これは専用Live Game Viewの制作診断であり、一般DebugConsoleの全profileへ接続したものではない。

```powershell
# 受理構成と直近候補を取得。停止済みrunの記録も読める
pwsh -File eng/render-components.ps1 -OutputDirectory <Live出力> -Json
# subjectを限定してLLMへ取得
pwsh -File eng/render-components.ps1 -OutputDirectory <Live出力> -Subject pass:user-tidal-water-signal -Json
# 起動中のLive Game Viewに一覧を表示
pwsh -File eng/render-components.ps1 -OutputDirectory <Live出力> -Show
```

一覧UIには比較SessionのA/B操作、構造GPU差分、永続Session復元、部品signature保存は含めない。これらは別の制作工程として維持する。GPU時間・参考画質・60FPS、全Targetや実LLM制作課題の成功率は別に計測する。
