# Shader Cook依存生成の再利用

2026-10-12。標準C#のShader／Pass宣言を変更できる制作APIを保ち、成功したSource生成・wrapper組み立て・Source hash／Cook key計算を、同じ依存の次の制作jobで再利用する。[対象製品・実測](../plans/live-cook-dependency-progress.md)。不変Packageの再利用は[前工程の契約](live-cpu-authoring-reuse-v1.md)を維持する。

## 保存する結果と一致条件

成功した依存生成のdescriptorは、要求identity、family、Source SHA、Binding ABI、従来のCook dependency keyだけを持つ。不変のengine record／文字列であり、ShaderProgram、ShaderBuildResult、Source map、作者のC#行、Module／delegate／collectible Type、GPU資源を保持しない。生成失敗をcacheに保存しない。

要求identityは、CookRecipe／reflection encoding・固定compiler／target recipe、生成を行うRendering／Vulkan binaryのMVID、family、IR hash、Stage／Shader kind、packed-buffer方針、scalar-buffer sampling方針、vertex IR、screenData、G-buffer layout hash、使用する固定wrapperの内容hashを区別する。要求の違いをIRだけの同一性へ潰さない。binaryに結び付けたDependencyRecipeは既存disk CookRecipeと分け、disk製品keyを変更しない。

`ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING`の有効値は要求ごとに取得し、同じ値を実wrapper生成にも渡す。環境変数の取得と生成で別の値を参照しない。Material／G-bufferの固定forward／HDR wrapperは要求ごとに従来の入口で読み込み、承認済みhashを確認する。mtimeやfile sizeだけで変更なしと判断しない。未存在・不正なwrapperは従来どおり拒否する。

descriptorのhit後もPackageのIR／Source SHA／ABI／layout／screenData一致を従来の条件で確認する。diskやcoldの製品検査は省略しない。新しいShaderの初回Cookは現在のProgramからSource生成／Source map／Compiler診断を作る。

## 作者診断の鮮度

canonical IRはNode.Source／Native.Sourceと部品authoring metadataを含まない。これらはSource生成結果のcacheに保存せず、Composerのfresh inspectionから取得する。要求ごとに現在のNode／NativeのSource spanを検査し、IRが同じでも不正なSourceは`SHADER_SOURCE_IDENTITY`で拒否する。Native.Sourceのnull許可、File／Symbolの長さ、Line／Columnの非負条件は通常のShader検査と一致させる。

Stage、演算、型、resource、Native式、conditional／fold／outline等のcompiler方針は不変Programのcanonical IRで区別する。失敗時には旧候補のShaderBuildResultやSource mapを返さない。Shader／resourceのCompose・Target検査と現在の部品port／C#行の診断は毎回行う。

## 寿命と容量

current jobのdescriptorは32件／4MiBのUTF-16論理本文までとし、超過時は通常の依存生成へ戻る。`ShaderCookCacheSnapshot`は実際に使ったCook製品へ対応するdescriptorだけを、不変のdictionaryへコピーして保持する。同じ32件／4MiBの論理上限を持つ。別ownerのsnapshotを読み書きのあるlazy cacheにしない。

`BeginJob`／明示`ReleaseCookCache`はcurrent descriptorとrestore sourceを解放する。次jobで保持したsnapshotを明示Restoreした場合だけ、前jobの成功結果を使える。不要になった古いkeyを無制限にSessionへ積み上げない。

descriptorの容量は、既存file32件／64MiBと検査済みPackage receipt32件／64MiBから分けて表示する。current＋snapshotの各論理最大を足すとfile128MiB＋Package receipt128MiB＋descriptor8MiB＝264MiBで、共有instanceの重複計上があり得る。CLR object／dictionary／node overheadを含む実managed heap上限ではない。

## 計測

`InspectCpuWork()`の`dependency`は要求全体を計測する。その内側の`dependency-generate`は通常のSource／wrapper／hash生成、`dependency-reuse`は成功descriptorの再利用である。入れ子区間を足して総時間を作らない。Source span検査、wrapperの読込／hash、要求identity作成はhitでも残る。

current descriptorの`DependencyEntries`／`DependencyPayloadBytes`と累積`DependencyBudgetFallbacks`、snapshotの`DependencyEntries`／`DependencyPayloadBytes`を記録する。CPU benchmarkでは前後の累積差から各roundのgenerate／reuse数・時間を取り、C# Compile、Module生成、Compose／Cook、Snapshot準備・解放込みReadyを分ける。

初回compiler確認、新ShaderのSlang Compile、Environment Bake、Module構築、Main切替、GPU候補scratch／検査、Session永続復元の費用は別工程である。固定小課題のCPU時間から、任意編集の即時反映や海の60FPSを認定しない。
