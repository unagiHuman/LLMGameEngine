# 描画のLLM制作性レビューと修正 — 2026-10-17

## 判定と基点

PR #2を統合したmain `3a3d5b5a5a4fdc4c9c8debaa6fdb34b16ce882f9` の公開制作API・利用例・診断を確認した。**低水準の表現力は残されているが、部品を選び、必要な入力を接続し、失敗した部品を特定する制作層は不足している。** APIレビューによる判定であって、LLM制作成功率や画質の実測ではない。

ユーザーからPR #3のテストに問題がなかったとの報告を受けた。今回の描画変更はその未マージPRに依存しない。PR #3・ECS・物理・固定Tick・既存保存codecは変更しない。

## 確認した経路と設計判断

|制作上の問い|既存の状態|今回の判断|
|---|---|---|
|Sceneをコードだけで編集できるか|`RenderSceneBuilder.Authoring.cs`のtyped handle、Revision、`TryEdit`がある|維持。CPU Scene編集とGPU候補反映を同じtransactionだと説明しない|
|独自の材質・照明・演算に進めるか|MaterialSurface／ShaderGraph、公開ComposerのMaterial／Compute／Color／Graph／Resourcesがある|維持。プリセット専用の閉じたレンダラーを新設しない|
|機能の制約を探せるか|`RenderingAuthoringCatalog`にInputs／Outputs／Stages／Capabilities／Limits／Unsupportedがある|既存の全体探索は活用。全C# APIの自動索引ではない|
|選んだ部品に何を渡すか分かるか|`RenderColorFeatureContract`はID／Version／Descriptionのみ|型付き`RequiredInputs`と機械可読説明を追加|
|新しい候補へ安全に配線できるか|完成したShaderDefinitionを部品が保持する入口のみ|現在のcontextから宣言を作る`ShaderColorFeature.FromFactory`を追加|
|表示を比較・組み替えできるか|`Use`置換と`Remove`だけ。並びは登録順|`SetEnabled`／`MoveBefore`を追加。置換は順序と有効状態を維持|
|どの部品を修正すればよいか|Build失敗は最後のComposer.Subjectが中心。前の部品を指す可能性がある|入力検査と部品callbackの失敗に論理slotを付け、元Code／Source／Node／Hintを維持|
|各機種で同じ画質になるか|Target宣言・既存バックエンドの対応範囲がある|このラッパーで対応済みとはしない。入力型だけでGPU能力や画質を認証しない|

## 修正した構造

複数Target向けの主入口は既存の **Engine.Rendering.RenderAuthoringBuilder → RenderAuthoringPlan → 各backend adapter** とする。共通BuilderにはRenderAuthoringColorのColorSpace、owner、RequireFeature等が既にあり、新規実装と重複させない。

新しいRenderFeatureInput／RenderFeatureBindingsはEngine.Renderingの共通層へ置く。一方、今回拡張するRenderColorFeatureStack／ShaderColorFeatureは既存のVulkan adapter側に残る。共通Builder向けのfeature executorは今回未実装であり、このstackをWebでも直接使える共通SDKとはしない。後続で共通宣言へ接続する際も、既存のShaderProgram／RenderAuthoringSample／Material宣言と型・owner検査を再利用する。

`RenderColorFeatureStack`をそのまま拡張する。新しい競合する描画エンジンや、機能名だけで内部設定を推測する仕組みは導入しない。

**Scene／Materialの制作 → 現在のComposerでproducerを作る → 型付き入力を束ねる → 有効な部品の入力を事前検査 → 公開APIで各部品を構築 → 既存GraphでCompile → 既存TryApplyでGPU候補反映**

`RenderFeatureInput<T>`は部品が公開する入力token。必要な値やRenderColorなどの既存handleを、そのまま型付きで渡す。入力の名前だけから存在しないDepth／Normal／Historyを作ったことにしない。ゲーム独自のデータ型も使用でき、組み込みの有限なeffect一覧に閉じ込めない。

`RenderFeatureBindings.Empty.With(token, value)`は新しいmapを返す。同じtokenの再指定はそのmap上の値を置き換える。既存mapは不変。同じ名前の別tokenを同じ入力として扱わず、所有の不一致を診断する。共有入力は同じtokenを共有する。名前は既存slotと同様に小文字英数字・`-`・`_`、24文字まで。

`RequiredInputs`の配列は内部でcopyし、取得時もcopyする。個々のtokenは不変。Bindingsの値自体をdeep-copyする機能ではなく、作者は可変objectを並行変更しない。最大32入力／16feature、既存GraphのPass・Resource予算は変更しない。

### 公開C#例：元のColorを、独自部品へ明示して渡す

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var sourceColor = new RenderFeatureInput<RenderColor>(
    "source-color", "Current view's linear color before this effect");
var feature = new SourceBloom(sourceColor);
var looks = new RenderColorFeatureStack().Use("bloom", feature);

// 既存RenderAuthoringJob.Build／TryApplyのcompose callbackへ渡す。
RenderColor Compose(RenderAuthoringComposer c)
{
    var view = c.Forward("world", "scene", "view");
    var inputs = RenderFeatureBindings.Empty.With(sourceColor, view.Color);
    return looks.Build(c, view.Color, inputs);
}

// 次のcandidate構築に適用。現在のGPU表示を直接変更する操作ではない。
looks.SetEnabled("bloom", false);
Console.WriteLine(looks.DescribeJson());

sealed class SourceBloom : IRenderColorFeature
{
    private readonly RenderFeatureInput<RenderColor> source;
    public RenderColorFeatureContract Contract { get; }
    public SourceBloom(RenderFeatureInput<RenderColor> source)
    {
        this.source = source;
        Contract = new("source-bloom", 1, "Bloom using an explicitly selected source")
        { RequiredInputs = [source] };
    }
    public RenderColor Build(RenderColorFeatureContext c, RenderColor input)
        => c.Composer.Resources.Bloom(c.Id("bloom"), c.Input(source));
}
```

この例は意図的に指定したsourceから分岐する。通常の直列効果はBuildの`input`を使用する。**各効果が常に元のsourceを返すと先行効果を捨てるため、直列入力と補助入力を区別する。** 既存GraphのCompileと実表示で確認する。

Depth／Normal等が必要な部品も、実際に利用する公開型のtokenを同様に宣言する。今回、それらを自動生成・自動共有するproducer resolverは実装しない。別composerのhandleや不正なresource構成の検証は、既存Graphのowner／producer／Target検証に委譲する。

### シェーダーを現在の入力から作る

`ShaderColorFeature.FromFactory(contract, context => shaderDefinition)`は、有効な部品のcandidate構築ごとにfactoryを実行する。現在のcontext.Inputから設定やhandleを受け取り、既存RenderShaderBuilderで作る。毎描画frameにcompilerを起動する仕組みではなく、実際のCookは既存cacheを使用する。

既存の`new ShaderColorFeature(contract, definition)`も維持する。ただし、別のComposerに属するresourceを捕捉したdefinitionを再利用しない。factoryでも外側の古いhandleを捕捉すれば誤用になる。sandboxや完全な静的所有証明ではない。

### 順序と見た目の試行

`looks.Use("look", replacement)`は既存slotの位置とEnabledを保って差し替える。`SetEnabled`は登録を消さずに無効化する。`MoveBefore("outline", "tone")`は両slotが存在する場合だけ順序を変える。未登録名・不正名では旧構成を保持する。

効果名から実行位置、色空間、合成式を推定しない。現在のAPIはColorの直列構成であり、Material登録やGeometry／Deferredの前後関係を自由に入れ替えるAPIではない。効果のON/OFF・並び変更は構造変更として次の候補をBuild／TryApplyする。失敗なら旧GPU表示が維持される既存経路を利用する。

同じIR／ABIのUniform値だけを変える場合は既存`WithParameter`／`SetParameters`を使用できるが、SetParametersは任意式の出力領域をGPU再評価しない。除算等の定義域や構造を変える試行はTryApplyへ進める。特定のlookを適用すれば画質が保証されるとは扱わない。

### 診断と探索

入力不足は**すべての有効部品について最初に検査**し、不足があればfeature callbackをひとつも実行しない。無効な部品の入力は要求しない。宣言にない入力をcontext.Inputで読むことも拒否する。

診断例はCode=`AUTHORING_FEATURE_INPUT_MISSING`、Subject=`feature:fog`、ConnectionPath=`feature:fog → implementation:<id> → input:depth`、Expectedに入力型、Actual=`unbound`、Hintに接続方法。元Shader診断のCode・Source・Node・Hintは維持し、知らないsource位置は推測しない。

`RenderingAuthoringFailure`は既存Jobのrecoverable境界に認識される構造化例外。callback例外の型を直接捕捉する利用者は、元例外がInnerExceptionになる点に注意する。Build結果の元エラーCodeは維持する。キャンセル・非recoverable例外を一般featureエラーへ書き換えない。

このslot帰属は事前入力検査とfeature callback内の失敗に適用する。**callback終了後のGraph全体CompileやGPU検査の全エラーへ、完全なfeature source mapを追加したものではない。** 後者は既存のPass／Resource／Source診断を使用する。Composer自体のretentionを防ぐ隔離機能でもない。

`Describe()`／`Find()`／`DescribeJson()`で、部品の順序・Enabled・実装ID／version・必要な入力型と説明を取得できる。JSONは診断メタデータで、描画定義の保存形式ではない。既存の`eng/shader.ps1 catalog`／`capabilities`と併用する。今回は全SDKの自動索引や、新しいCLI subcommandを追加しない。

## 検証入口と状況

既存の`tests/RenderColorFeatures/Program.cs`の条件を削除せず、新しい`RenderFeatureAuthoringChecks`を呼ぶ1行を追加する。入力の型・owner・不足・不変性、全事前検査、current-graph handle、並び・有効化、factoryの評価／kind拒否、Source診断、寿命・thread・再入を確認するテストを用意した。

```powershell
pwsh -File eng/verify-logic-authoring.ps1 `
  -OutputDirectory artifacts/logic-authoring/render-feature-review-new-run `
  -BuildRendering
```

この入口は既存ロジックと描画CPUテストを実行する。新規テストはShader Cookを要求せず、実GPUを使用しない。shader factoryの正しいColor shaderのCook・描画、TryApplyでのGPU候補失敗・資源回収は別途代表環境で確認する。

初回の編集環境には固定.NET／PowerShellがなく、ネットワーク名前解決にも失敗していたため、当時の新規C#のCompile・実行は未実施だった。その後、2026-10-17にWindows CoreCLRで次を確認した。

- PR単独の対象Buildは警告0／エラー0、ロジック44条件・描画141条件が成功した。初回描画テストは、種別拒否fixtureの`wrong-kind`が先に`SHADER_IDENTIFIER`で拒否されて失敗した。合法名`wrongKind`へ直して`AUTHORING_SHADER_KIND`まで到達させ、失敗時に実際の診断を表示するよう修正した。失敗runは保持した。
- PR #3と既存の未コミット変更を含む現在の作業ツリーでも、対象Buildは警告0／エラー0、ロジック94条件・描画141条件が成功した。入力バッチ・Captureの独立12ケースも成功した。
- 同じ統合作業ツリーのDLLを使い、RTX 4070 Laptop GPUで代表13条件を確認した。正しいColor factoryのSlang Cook、現在Graphの型付きcolor入力、Uniform変更時のIR cache再利用、GPU候補2回の適用と実画素差、不足入力・不正出力拒否時の採用済みrevision／保存物／画像保持、通常Drawの画像転送0／再Cook0、初期・旧候補・最終の3 ownerの全資源回収を確認した。GPU fixtureの初回Scene／Camera ID不一致も原本を保持して修正した。これはPR単独checkoutのGPU実行や海Sceneの画質受理ではない。

証拠は`artifacts/pr34-integration-20261017/`の`pr4-baseline-v1`（初回失敗）、`pr4-repaired-v2`、`combined-v1`、`independent-host-report.json`、`gpu-factory-v1`（fixture失敗）と`gpu-factory-v2/report.json`に残す。NativeAOT／Web／他Target／性能／LLM成功率は今回未認証。既存依存lock・workflow・数値／描画予算は変更せず、commitは`[skip ci]`とする。

## 次に必要な設計（今回未実装）

1. Material featureとSurface／Lightingの差し替え口を整理する。Color stackをMaterialの登録順制約を隠す汎用stackに拡張しない。
2. 共通Builderに既存のColorSpace／Sample／History／RequireFeature検査をfeature契約・executorへ接続する。HDR／LDRと表示stage等の不足する意味契約を補い、明示した要求を実producerへ接続する。既存の検査を新規実装扱いにせず、物理状態へfloatを戻さない。
3. Scene・材質・カメラ・照明を含む調整済みrecipeと、最終Pass／Resource→部品／制作sourceの対応を用意する。
4. 同じScene／Camera／入力／時刻を固定したA/B画像比較と性能取得を既存captureへ接続し、画像なしのCompile成功を見た目の成功としない。

この段階でも独自表現には公開Material／Shader／Composer／Graphへ進める。目的は選択肢を減らすことではなく、選択・配線・修正に必要な情報を局所的に取得できるようにすること。
