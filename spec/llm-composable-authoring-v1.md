# LLM向け・差し替え可能な制作SDK — 第一段階

2026-10-17。「ECSの内部構造は隠すが、独自ロジックや描画表現の選択肢は隠さない」という方針の、追加型の実装。既存の物理、ECS格納形式、描画バックエンド、Snapshot codecを置き換えない。

## 実装した入口

- `Engine.Simulation.Authoring`：型付き状態、Actor、同じ`ILogicRule`による標準／独自ルール、名前付きslotの差し替え、明示依存順、読み書き契約、論理名のInspect／JSON Catalog。
- `Engine.Rendering.Vulkan`：`RenderColorFeatureStack`と`IRenderColorFeature`。標準Color shaderと独自の複数Pass処理が、同じ公開`RenderAuthoringComposer`を使う。既存のGraph／Resources／Shader APIを隠さない。
- CPU検証用の独立したConsole testと`eng/verify-logic-authoring.ps1`。新しい外部package依存は加えない。

## ECSを知らずにロジックを書く

```csharp
using Engine.Simulation.Authoring;

var motion = new LogicState("game.motion");
var position = motion.Int64("position", unit: "raw-position");
var displacement = motion.Int64("displacement", unit: "raw-position-per-tick");

var recipe = new LogicRecipe(motion)
    .Use("movement", LogicRules.AddPerTick(position, displacement));
var world = recipe.Build(seed: 42);
var player = world.Spawn("player", "Player",
    motion.Create(position.Value(10), displacement.Value(3)));
world.Step();
// player.Read(position) == 13

// 同じslotの標準実装だけを、独自ロジックへ置き換える。
recipe.Use("movement", new LogicRule(
    new LogicRuleContract("game.double-movement", 1,
        reads: [motion], writes: [motion]), frame =>
    {
        foreach (var actor in frame.Query(motion))
            actor.Write(position, checked(actor.Read(position) +
                checked(2 * actor.Read(displacement))));
    }));
// recipe.Build()で新しく作るWorldへ適用する。既存Worldへ暗黙の変更はしない。
Console.WriteLine(recipe.Describe().ToJson());
```

これは整数の移動例であり、物理Controller、実時間の速度積分、描画への接続ではない。原点や単位、物理入力の適用境界はゲーム側で明示する。floatをSimulationへ流し込むAPIは追加しない。

`LogicState`のfieldは最初のCreate／Build／Describeで固定する。keyは表示名でなく永続IDの元なので、後から改名して同じ状態とみなさない。独自データはInt64／Boolean／String／EntityReferenceの既存ECS primitiveへ宣言する。任意C# objectを保存する機能ではない。

## 競合・寿命・失敗の契約

`Use(slot, rule)`は置換であり二重登録ではない。置換時に`after`を省略すると元の依存を維持する。別slot間のread/writeまたはwrite/write競合は、同じState全体を単位として検出し、明示した依存経路を要求する。

```csharp
recipe.Use("clamp", clampRule, after: ["movement"]);
```

依存のないslotは名前のordinal順、依存があるものは安定したトポロジカル順にする。循環・存在しない依存・契約の別ownerをBuild前に拒否する。自動並列化や物理前後の暗黙のフェーズは追加しない。

World内の正本は既存`EcsWorld`だけ。Actor wrapperは位置等をコピーして保持しない。Stepは既存ECSのcandidate上で実行し、後続ルールが失敗しても、そのTickの先行書き込み・RNG・Tickを公開しない。例外にはslotとrule IDを付ける。

ただし外部I/O、可変closure、ゲーム側objectの変更はECSでrollbackできない。ルールはそれらの副作用を避け、継続状態を宣言済みStateへ置くこと。Worldはルールobjectを所有するので、plugin unload前にはWorldも解放する。delegateの自動再読込／既存Reload hostへの接続は未実装。

Actorのworld owner・generationを検査する。Restore成功ではepochも変更し、古いActorを全て無効化する。`world.Resolve("player")`または永続EntityIdで取り直す。失敗Restoreは旧状態と旧handleを維持する。ルールの`LogicFrame`／`LogicActorView`は呼び出し終了で失効し、別threadからも使用できない。

Saveは元のECS codecそのもの。rule ID／Version／Configuration／slot依存を既存system名のhashへ含めるため、異なる契約のSnapshotを黙って再開しない。ただしC#本体のhashではない。挙動や固定設定を変更した作者はVersion／Configurationを更新すること。可変closureの変更を自動検出できるという保証ではない。schema migrationは今回追加しない。

上限は既存の16State／各16field／16rule／256Actorを維持する。1Actorごとの読み書きは現行の検証・candidate経路を使い、ジョブ数削減や大量Actorの速度向上は認証しない。

## ビジュアルの差し替え

`colorShader`は既存`RenderShaderBuilder`で作る`RenderShaderDefinition`、`geometry.Color`は同じComposerのForward等から受け取るColor handle。

```csharp
var features = new RenderColorFeatureStack()
    .Use("look", new ShaderColorFeature(
        new("game-look", 1, "Game-owned color grading"), colorShader));

// 既存RenderAuthoringJobのBuild／TryApply callbackの中で使う。
// c => { var geometry = c.Forward(...); return features.Build(c, geometry.Color); }

// 独自クラスも同じ入口。位置を保って一部だけ差し替える。
features.Use("look", customFeature); // customFeature implements IRenderColorFeature
var available = features.Find("look");
```

独自`Build(context, input)`は`context.Composer.Color/Compute/Material`、`Graph`、`Resources`と既存Shader APIを直接組み合わせられる。新しいrendererや隠れたsample専用Passは作らない。`context.Id("mask")`はslot長を含めた接頭辞で、別slotとの曖昧な連結を避ける。slotとlocal名は各24文字以内の小文字英数字／`-`／`_`。

`RenderColorFeatureStack`はColor変換列の第一段階であり、全Material／全RenderGraphの統一Feature SDKではない。必要な入力は既存の型付きhandleで渡し、Target／owner／producer／resource budgetは既存Graph側が検証する。contextを保持して呼び出し後に使わない。公開Composer自体を保持して寿命検査を回避するコードを隔離するsandboxではない。

**失敗で旧画面を保持する境界は、既存`RenderAuthoringJob.TryApply`。** このstackだけで、渡されたComposerの途中状態やCPU Scene編集を巻き戻す保証はない。候補構築に失敗したComposerを再利用しない。通常のDrawへ画像readbackを追加しない。

## 探索と検証

`recipe.Describe().FindRules(query)`は登録済みのルールと実行順、状態／field型／単位／値範囲を返す。`ToJson()`はreflectionなしの明示writerで、64bit値を文字列として保持する。全SDKの自動reflection索引ではない。描画全体の探索は既存の`eng/shader.ps1 catalog`と併用する。

```powershell
pwsh -File eng/verify-logic-authoring.ps1 -OutputDirectory artifacts/logic-authoring/my-new-run -BuildRendering
```

固定.NET SDKと既存development-coreclr lockを使用する。新規testのlockは同じ固定依存から構成し、locked restoreを必須にする。既存の依存lockを更新しない。`-BuildRendering`はVulkan assemblyのCompileだけでGPU実行ではない。実行結果の`report.json`と`tests.log`、`catalog.json`を確認し、Build成功と実GPU／NativeAOT認証を区別する。

### 本変更を作成した時点の検証状況

静的なコード確認とテスト実装まで。作業コンテナに固定.NET／PowerShell／GPUがないため、この文書にはテスト通過件数を書かない。GitHub Actionsの課金回避方針に従い、commitは`[skip ci]`とする。上のコマンドを既存の開発環境で実行して得た実ログを結果として扱う。

### 次の接続範囲（未実装）

Physics Session／既存Game hostへのActor・入力・描画抽出の接続、source generatorによる通常C# struct／ruleの宣言生成、Material Feature／必要Resourceの高水準宣言、標準ゲーム部品・アートキット、既存CLIへの統一検索、独立SDK再出力、NativeAOT／Web／実GPUでの新API検証。現在の有限ECSや各Targetの既存制限を、この変更で解消済みとはしない。
