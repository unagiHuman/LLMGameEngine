# 完全owned Deferred保存の容量診断 v1

2026-10-09。公開`DevelopmentPipelinePackage.InspectDeferredCapacity`はSave writerと同じfile集合を構築し、圧縮前の容量を取得する。Cook／GPU／出版を実行しない。固定Shaderの読取りとPackage exportコピーを伴うため、毎Frameの操作には使わない。

static入口はMaterial、settings、固定paths、effectsPath、ColorPipelinePlan、任意MaterialProgramLibraryを受ける。loaded Packageのinstance入口は完全ownedの製品だけを使い、元Source／Shader directoryを参照しない。

型付き`DevelopmentDeferredPipelineCapacity`はfile数、payload／framing／logical expanded bytes、8MiB超過量、最大file、分類別bytes、exact重複量と候補を返す。分類はfixed／IR／SPIR-V／Texture／Cube／Slang／reflection／metadata。SHA-256は候補探索に使い、全bytes一致で重複を確認する。候補表示は最大20 group。

重複量を予算から差し引かず、fileの完全bytesを所有し続ける。8MiB展開、512KiB圧縮、768file、1MiB/file、96 UTF-8 bytes/file名の上限とDPV5 encoding0／1・file順・reader・未使用file検査を変更しない。Inspectorは新形式aliasの許可ではなく、不要な実製品や宣言の複製を減らすための診断である。

展開容量の失敗Codeは`DEV_PIPELINE_EXPANDED_SIZE`を維持し、`Exception.Data[DevelopmentPipelinePackage.DeferredCapacityDiagnosticKey]`へ同じ型のreportを付与する。Liveは明示Save時の`ownedPipelineCapacity`へ記録し、候補失敗時に公開／旧版交換を行わない。診断取得・Build・Save成立・compiler-free cold再開・GPU表示は別の確認とする。

## 明示Compact Reflection Cook

`new ShaderDevelopmentCooker(root, output, cache, ShaderCookReflectionEncoding.CompactJson)`は、コンパイラが成功して出力した1MiB以内のReflection JSONを完全なtreeのままcompact化する。property順・全値・数値tokenを保持し、変換後bytesからReflection hashとPackage keyを発行する。IR／生成Shader Source／SPIR-Vの省略・変更は行わない。

旧3引数constructor／static Cookは`CompilerJson`と既存bytes・recipeを維持する。`ReflectionEncoding`／`CookRecipe`をInspectでき、compactは専用`-reflection-compact-v1` recipeでin-memory／persistent cacheを分離する。旧owned readerの検査・hash照合を通す通常Packageで、DPV新schemaを追加しない。

Liveは`--reflection-encoding compact`、Tidal wrapperは`-ReflectionEncoding CompactJson`で選ぶ。保存専用の抜け道ではなく、通常Cook製品の情報を保つencoding選択である。単独で8MiBへの完全保存成功を保証しない。

結果とSource／Product条件は[進捗](../plans/water-shading-sharing-progress.md)へ記録する。
