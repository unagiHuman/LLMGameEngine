# Gameplay Scene Flow v1

2026-10-19。P0-15の公開契約。実装は`Engine.Gameplay.Scene`の`GameplaySceneFlow<T>`／`GameplaySceneDefinition<T>`／`IGameplayScene`。Windows CoreCLR／NativeAOTで独立DLL例を検証する。SDKへの追加は次工程。

## 所有と遷移

`T : class, IGameplayScene`は一つのゲームシーンを所有し、`Save()`と`Dispose()`を提供する。Definitionは永続key・version・新規生成factory・保存からのfactory・任意の検証callbackを登録する。factoryは毎回独立した新しいownerを返す。返す前の構築失敗の後始末はfactoryの責任である。返した後の検証失敗はFlowが候補をDisposeする。

初期sceneはTitleで生成する。実際のgame updateは`Step(Action<T>)`を通し、Play以外ではcallbackを呼ばない。描画／UIは停止中もCurrentから参照できる。

|操作|受理する開始状態|受理後|
|---|---|---|
|Start|Title|同じsceneのPlay|
|Pause|Play|同じsceneのPause|
|Resume|Pause|同じsceneのPlay|
|EndGame|Play|同じsceneのGameOver|
|Retry|GameOver|現在keyを新しく生成しPlay|
|Switch(key, phase)|全状態|登録sceneを新しく生成。phaseはTitle／Play|
|ReturnToTitle|全状態|最初のkeyを新しく生成しTitle|

不正な遷移・未知key・null候補・現在ownerのaliasを拒否する。候補の生成／検証中は現在のsceneを公開したまま保ち、成功時にsceneとmetadataをまとめて差し替える。新規生成が成功したように見せて古いsceneを動かし続けない。旧ownerのDisposeは公開後に一度呼ぶ。Dispose例外は`LastCleanupError`へ残し、成功済み切替を巻き戻したり例外で失敗に見せたりしない。候補が現在ownerのaliasなら、拒否時にも現在ownerをDisposeしない。

Flowは作成threadからのみ利用する。Step・Save・factory／validation・旧owner解放中の遷移やSave／Disposeは再入拒否する。読み取りは候補準備中には現在scene、公開後には新sceneを返す。Disposeは冪等で、終了後の利用は拒否する。

## 永続性と境界

phase・現在key・registry契約は既存LogicWorldの一つのactor／componentで所有する。Logic／ECSのcodec・transaction・既定上限を再利用し、別の可変phaseコピーを持たない。`Revision`は受理した遷移のLogic Tickであり、ゲーム更新数ではない。

`Save()`の`GSCENE01` envelopeは既存Logic snapshotとsceneが明示したpayloadを長さ付きで包み、末尾にSHA256を付ける。metadataは最大4MiB、scene payloadは最大8MiB、全体最大12MiB+48byte。登録scene最大64、keyは小文字ASCII英数と`.`／`-`／`_`の1〜80字、versionは1以上。registryの列挙順には依存せず、key／version／初期keyの変更を契約差として拒否する。factory／ゲーム挙動やpayload形式の変更時はDefinition versionを更新する。

`Restore()`はheader／長さ／hash／既存Logic契約・actor構成／registryを検査し、scene factoryでphysics／Logic等を隔離して読み込み、検証後に公開する。途中失敗時は現在ownerと保存byteを保つ。成功したRestoreは保存時のRevisionへ戻る。

`Activation`は現在のFlowインスタンスにだけ有効な、巻き戻らない寿命番号。初期1、sceneの交換／Retry／ReturnToTitle／Restoreで増加する。Pause／Resumeでは変えない。入力captureやcamera／render bindingはシーン交換で再解決する。保存Revisionを寿命tokenに使わない。

scene payloadへ含めたownerだけがcheckpointの対象になる。サンプルは既存MutableRigidSessionとLogicWorldのsnapshotを包み、両方を構築してから公開する。camera／UIのfocus・pointer capture／音声／外部file・networkは保存対象に含めていない。ゲームのStep callback自体の複数ownerを跨ぐatomic commit、任意sceneの保存完全性、自動rollbackは保証しない。各ownerの既存transactionを維持する。

## 入力とホスト

遷移APIは特定のwindow・UI・inputmapへ依存しない。ホストはframe開始の入力を読み、UI／Actionから遷移を呼び、そのframeの古い操作を新sceneへ流さない。切替／Pause／Resume時に`UiInteraction.CancelAll()`／`PointerInteraction.CancelAll()`／`InputActionMap.Cancel()`を呼ぶ。scene交換時には旧Entity／Render handleを持ち越さない。タイトルやPause中もカメラを動かすかはホスト方針である。

## 独立した使用例

```csharp
using var flow = new GameplaySceneFlow<MyScene>([
    new("level-1", 1, () => MyScene.Create(1), bytes => MyScene.Load(1, bytes)),
    new("level-2", 1, () => MyScene.Create(2), bytes => MyScene.Load(2, bytes))
], "level-1");
flow.Start();
flow.Step(scene => scene.Update());
flow.Pause();
byte[] checkpoint = flow.Save();
flow.Resume();
flow.Switch("level-2");
flow.Restore(checkpoint); // 新しいlevel-1 ownerをPauseで公開
flow.Resume();
flow.EndGame();
flow.Retry();             // level-1の新規状態
```

実行可能な例は[SceneFlowStarter](../examples/SceneFlowStarter/README.md)。検証・製品・未確認は[進捗](../plans/instant-game-flow-progress.md)へ記録する。
