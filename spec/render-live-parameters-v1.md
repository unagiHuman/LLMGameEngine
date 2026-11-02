# Live制作の数値更新と明示保存 v1

2026-10-08、10.57の統合Scene制作で追加。CoreCLR Liveのゲーム側moduleが、公開C#の同じShader／Pass宣言を毎frame更新する入口。

`IRenderLiveModule`は維持する。数値を動かすmoduleだけが追加の`IRenderLiveParameters`を実装し、`Parameters(float elapsed)`から`RenderLiveParameterUpdate(PassId, Values)`を列挙する。hostは`Frame(elapsed)`の後、候補初回GPU検査／通常Drawの前に同じelapsedを渡す。宣言は`Compose`で一度構築して保持する。

```csharp
yield return new(interactions.PassId,
    interactions.Shader.WithParameter(interactions.Time, elapsed));
```

これは固定eventの時刻だけを変える例。eventを変更する制作では`WithState`を使う。全slotを毎frame再packする必要はない。完全な例は[海のSample](../assets/showcase/tidal-cove/Pipeline.cs)。Wave／Foam／eventのClockは宣言済みのHistoryClockUniformで、通常のappearance値と区別する。

`ForwardRenderer.SetShaderParameters`は従来`PipelineDevelopmentSession.SetParameters`の検査を共用する。accepted Passに対し、IR hash／ColorまたはCompute Stage／HistoryClockUniform一覧／sampleの形式・resource・色空間・sampler・asset hash／producer・Historyのowned handleを照合する。Shadowは元の宣言またはexact受理済みhandleの同一世代だけを許す。変更が必要なIR／resource／Clock宣言は完全候補へ回す。具体的な拒否診断を維持し、同名資源への暗黙の差替えを行わない。

検査はaccepted planの対象Passを直接参照する。plan全体のExport／Inspectと数値複製を毎更新に挟まない。数値uploadは既存`SetColorUniforms`の所有thread／完了Fence／有限・型・幅検査を使う。通常frameでCook／pipeline構築を行わない。複数Passの値を原子的に一括反映する新transactionや、通常Draw中の例外を自動的に候補交換へ変換する契約は追加しない。

Live CLIの`--save-pipeline true`はopt-in。`--save-size 256x144`のように保存extentを明示指定でき、実描画extentを変更しない。既存DPVの256以内・同render/output extent・512KiB容量制限を維持する。保存要求なしの既存moduleへ保存容量を課さない。保存失敗も完全候補の失敗として旧版を保持する。

保存内容はowned描画宣言と数値で、GPUの泡／Motion／Temporal画素を含まない。C#のSceneと時刻scheduleは別assetである。1080p extentそのもののDPV保存、NativeAOTでのC#動的Compile、今回Sceneのshipping／cold Restart／GravityGate Console設定への接続はこの確認範囲に含めない。

10.58の `--capture-every N`（0で無効、1〜4096）は、宣言したframe間隔で既存の明示Captureを要求する。sampleの `-CaptureEvery` から使う。`live.json` の `captureEveryFrames` と各frameの `capture` に記録し、画像転送・PNG保存をGPU／通常表示の測定から除く。固定 `--animation-step` の連番PNGは動く波／Cameraの比較映像へ変換できるが、映像の再生速度を実Presentや物理scanout FPSとして報告しない。

固定step撮影ではプロセス環境に `ENGINE_SHOWCASE_CONTINUE_UNFOCUSED=1` を明示すると、ウィンドウのフォーカス喪失による自動pauseだけを抑止する。既定は従来どおり自動pauseし、指定時もSpace／Sessionの手動pauseとフォーカス喪失時の入力解除は維持する。`live.json` の `continueUnfocused`、`focusLossCount`、`pausedClockFrames` を確認し、連番比較では `pausedClockFrames` が0でなければ失敗とする。描画資源の同期やGPU完了を意味する設定ではない。
