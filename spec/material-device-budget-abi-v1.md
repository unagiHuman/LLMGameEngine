# Material の DeviceBudget ABI v1

明示した `RenderBudgetPolicy` と `material-device-abi-v1` capability を持つ Material は `engine-material-device-v1` ABI を使う。既定と旧 preset は旧 ABI、旧上限、旧保存形式のままである。新旧 Material は同一 Scene で利用できる。

新 ABI の Uniform は名前順の 16 byte slot に配置し、その後に Texture と Field の metadata を置く。生成 Slang、reflection、CPU packing は同じ offset を使う。UBO サイズは入力予算と実 device の `maxUniformBufferRange` で検査する。Texture・Field の descriptor は可変で、共通 set と自動追加される Light、影、sampler を含む最終 pipeline layout を実 device の stage 別／全 set 上限で検査する。Light は 16 byte header と 64 byte stride の storage buffer を使い、入力・native 予算と `maxStorageBufferRange` を検査する。各 fragment は全 Light を走査するため、`MaterialShaderAuthoring.InspectDeviceAbi` に件数と警告を出す。

明示予算の Program 数と Material 数は入力・native 予算で制約する。旧 ABI の固定 16 Uniform、Texture 4、Field 4、Program 8、Light 16 は保持する。Shader IR schema 35、Material package schema 3／4、Material Library schema 8、Deferred schema 6 と DPV7 の明示予算付き closure は新 capability を記録する。旧 reader は新形式を拒否する。Scene binding と Light の新形式にも ABI／予算を記録し、読込側の予算を超える場合は拒否する。

候補の予算または device limit 超過は診断して旧 owner を保持する。Shadow cascade、透明 layer 数、push constant の ABI は今回変更しない。DeviceBudget を指定した Deferred の独立 layer は Program 数に同じ予算を適用する。新 ABI の実装範囲と検証結果は[進捗](../plans/engine-limits-phase2b-progress.md)を参照する。
