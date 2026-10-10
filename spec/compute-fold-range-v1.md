# 公開Compute FoldRange

標準C#の`ShaderGraphBuilder.FoldRange<T>(int count, ShaderExpr<T> seed, Func<ShaderExpr<ShaderFloat>, ShaderExpr<T>, ShaderExpr<T>> step, ShaderSourceSpan? source = null)`は、callbackを一度だけ構築し、GPUで同じbodyを反復する。`T`はFloat／Float2／Float3／Float4、意味はNone、seedとstepは同型。回数は1〜2048の制作時整数。indexは0〜count−1のexact float32整数で、動的Uniform回数ではない。

```csharp
var total = g.FoldRange(1225, g.Constant(0f), (index, accumulated) =>
    g.Add(accumulated, Contribution(index)));
```

`Contribution`はゲームの公開Shader式callback。一般資源・Native・演算を同じbodyへ接続できる。bodyのindex、accumulator、内部結果は外へescapeできず、返したFold結果だけを外で使う。bodyは通常のShader式と同じeager評価で、`Select`は計算を省かない。明示`When`はFoldを内包でき、Foldのbodyにも置ける。Input／Uniformは宣言位置にかかわらずeagerな全体依存。

初回契約はnested Foldを具体的に拒否する。複数の別Foldは許可する。Fold＋Whenの合計lexical depthは16以内。seedのowner／型／countなどcallback前の失敗は無変更、callback開始後の失敗はbuilderをpoisonし、別候補graphを要求する。Buildをcallback内部から呼べない。

使用時だけIR29と`compute-fold-range-v1`を宣言する。FoldIndex／FoldAccumulator／FoldRangeの連続領域、静的count、seed／step／placeholderの参照を保存し、JSON読取は型・所有領域・根・placeholder・非整数回数・scope escape・交差領域・nested Foldを独立に拒否する。未使用の旧Canonical JSON／Slang生成経路は維持する。IR29は既存When・Pair・Numeric成分・View・資源・有限literal proof・選択Native呼出しも保持する。

前View rayのIR30操作も同じgraphへ明示した場合はIR30として保存する。Foldの有無とCapability検査は独立に残し、IR30という理由でFoldの所有領域・回数・Scope検査を省略しない。

生成はCompute、固定`slang-2026.19 / spirv / spirv_1_3`へ限定する。明示Capability profileはFold能力を要する。`[loop] for`で展開を避け、bodyノードのSourceMapとindex／accumulator／loop結果を対応付ける。seed、各accumulator、stepの出力と既存body演算／sampleの有限検査を保持する。inactive Whenのbodyは実行しないが、全体Input／Uniformや既に構築したeager依存の不正値は隠さない。候補失敗時の旧owner保持は既存authoring jobへ接続する。

32Native／4096node／8Shader resource／1MiB生成・packageなどの既存上限を引き上げない。1225回のbody費用やGPU安定60を保証する機能ではない。順次float32 foldは従来balanced treeの和と丸め順が異なるため、光束・数値誤差と性能を実GPUで別に確認する。CPU ShaderEvaluatorは当初Fold bodyの専用解釈を提供せず、独立したCPU数値oracleまたはGPU Captureを使う。

focused fixtureは[実行手順](../artifacts/ocean-quality-followup/fold-focused/README.md)でProductを明示して、小型の型別／最大回数、When両方向、eager不正／inactive不正、旧生成、strict保存、scope、候補失敗旧ownerと回収を確認する。新しい一般GPUatomic／shared memory／break／indirectや全Targetの認証は含まない。
