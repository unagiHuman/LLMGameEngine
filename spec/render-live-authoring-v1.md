# 標準C#描画制作のLive Reload v1

2026-10-05の開発用契約。標準C#のScene／Shader／Pass構成を常駐Compilerで候補化し、実GPU検査後に表示へ反映する。[制作API](rendering-authoring-workflow-v1.md)と[公開Deferred](deferred-pipeline-v1.md)の型・所有権・Target検査を使う。対応範囲はWindowsのCoreCLR Showcaseで、Shippingは既存のCook済み製品とNativeAOT経路を維持する。

## 起動と監視対象

```powershell
eng/engine.ps1 render showcase --watch --output artifacts/graphics-showcase/live-my-run
```

出力先は新規directoryを指定する。`--watch`は独立した`Engine.GraphicsShowcase.Live` hostを選び、通常Showcase／AOT hostへ動的Compiler依存を追加しない。既定の監視対象は次の3 file。

- `src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs`
- `src/Engine.Rendering.PipelineProbe/GraphicsShowcasePipeline.cs`
- `assets/showcase/aureole/AureoleLiveModule.cs`

独自の制作Sourceは`--live-source <manifest.json>`で指定する。例えば、同じdirectoryの3 fileを次のmanifestへ登録する。

```json
{
  "type": "MyGame.MyLiveModule",
  "files": ["Scene.cs", "Pipeline.cs", "Module.cs"]
}
```

`type`はentryの完全修飾型名。相対file pathはmanifest directoryから解決する。manifestは最大64KiB、Sourceは重複のない1〜16 file、各1MiB以下のUTF-8 C#に限定する。監視file集合とentry型は起動時に固定する。file追加・manifest変更・参照library変更を採用する場合はhostを再起動する。

監視は100ms間隔のbytes hash確認と150msのdebounceで行う。初期候補準備前のhashを保持し、初期化中の編集も次の監視で検出する。拒否した同じbytesは自動で反復Compileせず、訂正によるhash変更または`reload.request`で再試行する。

## Moduleの公開契約

`Engine.Rendering.Live`が次のinterfaceを提供する。制作Sourceには、その実装型を記述する。

```csharp
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

public interface IRenderLiveModule
{
    string SceneId { get; }
    RenderSceneFrame Frame(float elapsed);
    RenderColor Compose(RenderAuthoringComposer composer);
}
```

entryはこのinterfaceを実装する公開具象型とし、`public MyLiveModule(string identity)` constructorを必須にする。hostが渡すidentityを制作Sceneの所有境界へ接続する。実例は[AureoleLiveModule](../assets/showcase/aureole/AureoleLiveModule.cs)を参照する。

`Frame`はhostの経過時間からScene／Camera／Light等のframeを返す。`Compose`は公開ComposerからShader／Pass／Resourceを構成し、最終`RenderColor`を返す。`SceneId`とframeのCamera／Viewは生成Planに一致させる。既存の型・色空間・依存・Device能力の検査を維持し、未対応の構成を暗黙に置換しない。Scene／Shaderの制作変更でエンジン内部やSample専用分岐の変更を要求しない。

## Compilerと候補の寿命

`RenderLiveCompiler(string[] sourcePaths, string fullyQualifiedTypeName)`を常駐させ、`Compile(string buildIdentity)`で私有候補を取得する。固定SDK 10.0.403付属Roslyn、C# 14、Nullable有効、標準implicit usings、Debug最適化のmodule DLL／PDBを使う。警告もエラーとして候補を拒否する。`RuntimeFeature.IsDynamicCodeSupported`がfalseの環境は明示的に拒否する。

MetadataReferenceとSyntaxTreeを保持し、bytesが変わったfileだけ再parse／`ReplaceSyntaxTree`する。Source全bytes・path・Compiler recipe・entry型からSHA-256を作り、同じhashならparse／Emitを省略する。成功imageの再利用時も新しいcontextへloadし、新constructorを実行する。失敗診断も同じhashで再利用する。Emitから診断を取得し、診断用の全CompileとEmitを二重に行わない。

変更時は全DLLをEmitし、毎候補を別のcollectible `AssemblyLoadContext`へloadする。`MetadataUpdater`によるIL delta適用ではない。Engine／interface／frameworkのassemblyはDefault contextと共有し、型の二重loadを避ける。参照済みDLLの内容や利用可能なlibrary集合を変更する場合は、hostのBuildと再起動が必要になる。

結果は成功可否、Source SHA、Compile時間、Instantiation時間、Emit再利用、`Code`／`Severity`／`Message`／`File`／`Line`／`Column`を持つ診断、候補を返す。Source位置がある診断のLine／Columnは1始まり。Compile時間とload／constructor時間を分ける。Compiler自身は採用状態を持たず、Compile／constructor失敗で以前の候補を破壊しない。DLL／PDBは候補の`SaveArtifacts`で任意の新規fileへ保存できる。

hostはModule呼出しを止めてから候補をDisposeする。Disposeはinstance／assembly／image参照を外して`Unload`を要求し、WeakReferenceで旧contextと失敗contextを監査する。Unloadは協調的で、外部に残したType／delegate／callback等がcontextを保持できる。module内の常駐threadやhostへの長寿命登録を自動解除する契約はない。

## GPU検査と表示への反映

候補の採用順は次のとおり。

1. C# Compile／constructorから`Frame`と公開Scene／Viewを得る。
2. `RenderAuthoringJob`で`Compose`をWindowsDeferredと実Device能力に対して検査し、必要なShader製品をCookする。
3. 私有candidate Rendererを作成し、`DrawComposition(frame, SceneId)`でScene／View一致を検査して実GPU描画する。
4. `ValidatePipelineFiniteOutputs(fixedComputePath)`で作者Passの各出力と抽出HDRの全floatをGPU走査する。IEEE-754 bitsからNaN／±Infinityを検出し、結果と最初の不良Resourceを16Bのflagへ集約する。CPUへは16Bだけcopy／mapし、CPU配列としてExportしない。NaN／InfinityはResource ID付きで拒否する。引数なしの全値CPU診断は参照用として残す。
5. 同じproducer／consumer PIDとconsumer HWND／Swapchainを保ち、共有GPU Frame slotを候補へ再接続する。consumerのhandle採用・readyを確認してからactive候補を交換する。
6. 旧Renderer／共有資源をDisposeし、旧Module候補の参照を外してUnloadを要求する。

Compile／constructor／制作Job／Cook／候補GPU検査の失敗は、候補を回収して旧表示・Revision・旧Historyを保持する。共有再接続の明確な拒否も候補を破棄する。通信I/Oやtimeoutで採用状態が不確実になった場合は`LIVE_RECONNECT_RESTART_REQUIRED`として停止し、host再起動を必要とする。通常frameのModule例外やDevice喪失まで旧版への自動復旧を保証しない。

候補準備と交換はhostの所有threadで直列に行う。C# Compileの短縮と、Cook／Renderer生成／GPU診断／共有再接続の待ち時間を分けて観測する。非同期Compileや無停止の反映時間保証はこのv1に含めない。

## Cache、時間、状態

[Shader Cook Cache](shader-cook-cache-v1.md)と[Vulkan Pipeline Cache](vulkan-pipeline-cache-v1.md)を利用する。Shader IR／ABI／工具依存が不変なUniform値・Scene編集では検査済み製品をhitし、再Cook／Slang起動を省く。新しいShaderは未保存の依存keyだけをCookする。各Jobの検査と工具pinを維持し、driver CacheはRenderer生成の別の工程を短縮する。CLIの`--cook-cache off`／`--pipeline-cache off`でそれぞれ無効化できる。

hostのアニメーション時間は候補交換を跨いで保持する。Moduleの内部状態は新constructorから再生成し、新RendererのHistoryはcold開始する。任意module fieldの移行、GPU History checkpoint、ゲームのSimState／決定論的Physics Reloadは対象外。

通常frameはGPU共有で表示し、画像readback／CPU画像転送を行わない。候補境界では上記16Bの診断結果をreadbackし、必要時Captureは別途画像を読み戻す。`eng/verify-render-live.ps1 -Gpu -FiniteReference`で全値CPU readbackによる参照照合を追加できる。通常表示の画像転送0と、候補検査のGPU診断コストを区別する。

## 操作と確認範囲

出力先の`live.json`へRevision、Source path／SHA、Compiler／Instantiation／Job／Renderer／GPU検査／全体時間、Cook／Slang／Cache hit、診断／例外、Present、候補・旧Rendererの回収、旧contextの監査を記録する。

- `capture.request`: 次の表示をCaptureし、pathと採用Revisionを記録する。
- `reload.request`: bytesが同じでも候補準備を再試行する。
- `close.request`: 通常終了と資源回収を要求する。

`live-compile.json`にはGPU候補処理に先行して、C#候補成功／失敗、Source hash、Compile／constructor時間、再Emitの有無と位置付き診断を出す。`live.json`の`firstNewPresentMilliseconds`は候補準備開始から新しい画面の最初の実Presentまでで、保存後のpoll／debounce待ちは含まない。

Cook後PackageのShader Node Inspectはcanonical IRを使い、元C#位置は現在`<shader-asset>:0`へ落ちる。古いCache生成fileへ誤帰属させない。現在C#位置をCook後Inspectへ再接続するSourceMap改善は後続。

起動準備、C# Compile、候補の画面反映、実Presentを別の指標とする。性能値・成功数・GPU画素比較・回収の実証は進捗資料へ記録し、この契約で固定の応答時間を保証しない。長期大量編集でのReload履歴／Cook出力directoryの蓄積、一般Moduleの外部参照を含むUnload、他Target／AOTのLive実行は追加認証していない。
