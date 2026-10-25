# 画面選択・Click／Drag v1

2026-10-19。[49カテゴリの目標](../plans/instant-game-capability-roadmap.md)のP0-08。[実装と検証](../plans/instant-game-picking-progress.md)。

## 画面からのRayと選択

`Engine.Rendering.ScreenViewport`はclient座標の矩形。`ScreenRay.TryCreate`はCameraの実ViewProjectionを既存RenderViewInputsで逆変換し、near planeを始点に、far planeまでのworld rayを作る。perspective／orthographic、viewport offset、投影のY反転を扱う。標準device depthはnear0／far1。逆向きdepthを拒否する。

整数client座標はpixelの添字とし、UVには`.5`を加える。逆の`ScreenRay.Project`は`.5`を引く。pixel／viewportは同じ座標単位を使う。通常pickは矩形外をmiss、capture中のdragだけ明示`allowOutside:true`で外へ延長できる。`TryPlane`は前方・far以内の平面交点を返す。

`RenderSceneFrame.CreatePicker()`は、その所有Frameから読取専用の`RenderScenePicker`を作る。公開配列を借りない。Meshのlocal boundsとinstance inverseを保持し、非一様scaleでもworld距離を維持するlocal rayでindexed triangleを検査する。結果はObjectId、SourceEntityId、三角形、world位置／幾何Normal、UV／barycentric、nearからの距離。同距離ではObjectId、triangle indexの昇順で決定する。Predicateで対象を絞れる。

これはGPU変形前のCPU Mesh domain。GPU vertex／compute変形、Shaderのcoverage／discard／透明sort、UI合成を読む機能ではない。画像readbackなしで選べる経路を、表示最終pixelの完全なID認証と区別する。Shaderで形や可視性を変えるsceneは、明示proxyや今後のGPU queryとの接続が必要。

## IdentityとEntity

`RenderPickIdentity`はObjectIdと、Builderが既存MotionIdentityへ付けるowner／registration世代の組。ObjectIdだけをcaptureへ保存しない。削除・同ID再生成・別Builderを区別する。`RenderSceneBuilder.GetPickIdentity(handle)`と`picker.Contains(key)`を使える。古いpickerは古いFrameの値を保つ。

`PrimitiveRenderBinding.TryResolve(key, out PrimitivePickTarget)`は、現在のrender登録と同期済みEntity UUID／full EcsEntityHandleを照合する。Entity削除／古いhandle／古いdrawはfalse。同期前に同UUID／ColliderIdへ再生成されても、SynchronizeがECS世代の変化を見てdrawを再登録する。既存の原子的Shape検査・旧描画保持を維持する。

ECS handleはworld-local。Session／Sceneを差し替えるときはownerを跨いで再利用せず、gestureを取消してUUIDを再解決する。Restoreや分岐は、tickとrender keyだけで旧位置の現在性を証明しない。Step／Restore後の明示Synchronizeと、適切なpickerの更新は呼出し側の責務。任意glTFとECSの自動Bindingは別工程で、render-only objectは作者の明示対応表を使う。

## 順序付きPointer stream

Gameplayの`PointerKey`／`PointerSample`はSource／Device／Id、Sequence、Move／Down／Up／Cancel／CancelAll、client位置、button、観測時のsurface sizeを持つ。Platform.Windowsの`GameWindow.TakePointerEvents()`は、Pumpしたmessageを順序通りの所有配列として一度だけ渡す。Action snapshotの最終位置／edgeだけから短いclickを復元しない。

Down／Move／Upの位置はそれぞれ保持し、移動も合成しない。往復して戻ったdragをclickへ変えない。SurfaceWidth／Heightはmessage受信時のclient sizeであり、単一全画面viewならそのsizeでViewportを作る。split viewでは作者が対応するviewportへ変換する。合成入力ではsize0にでき、呼出し側のviewportを使う。

focus／capture喪失・touch取消・終了はCancelを通知する。通常Mouse upでcaptureを解放するときは、自分のReleaseCaptureから届くcapture-changeを二重取消にしない。最後のup位置もPointerPositionへ反映する。queueは4096sampleまでで、overflow時は列をCancelAllへ置き換え、Takeまで追加sampleを捨てる。DroppedPointerSamplesで明示し、途中gestureを継続しない。これはraw入力の無損失recording契約ではない。

## Click／Drag Controller

`Engine.Gameplay.Scene.PointerInteraction.Process`は、単一streamで単調増加するSequenceを要求する。最大32pointerを分離し、既定Primary buttonを対象にEnter／Exit／Down／Up／Click／DragStart／Drag／DragEnd／Cancelを返す。返値は値配列で、購読callbackや暗黙のゲーム状態変更を持たない。

4pixelの既定閾値を超えたら、元のgrab位置を通るcamera-facing planeへ投影しworld deltaを返す。閾値内へ戻ってもdragを続け、終了をclickへ戻さない。画面外、平行ray、target削除／世代変更、viewport変更、focus取消を区別する。通常clickは同じ登録へdown/upしたときだけ。camera／sceneの更新後は`Refresh`で、静止pointerのhoverや消えたcaptureを更新する。Refreshはnative Sequenceを消費しない。Scene reset／入力owner交換には`CancelAll`を使う。

pickerはimmutableで共有可能だが、ControllerとWindowはowner側で順序通り扱う。filterは副作用なしで使う。可視Frameに基づく入力と現在の登録寿命を照合し、古いeventを新しいobjectへ適用しない。Instanceを直接動かすならcurrent key、PhysicsならBindingのfull lifetimeを確認してから、所有者の公開APIへ渡す。

## 使用例と残務

[PointerPickingStarter](../examples/PointerPickingStarter/README.md)は独立DLL例。物理objectのclickをEntityのHP更新へ接続する。紫cubeは明示ECS対応を持つrender-only SceneGraph objectで、dragはGraph→Rendererへ反映する。物理poseをfloatで上書きしない。SessionとGraphを別ファイルへ保存し、全game統合保存とは区別する。

CoreCLR／NativeAOT、native近遠と短い操作を検証する。実Touch／Gamepad pointer、Web、Shader最終pixelのpick、UI優先routing、入力保存／Logic接続、新SDKへの収録は残る。P0-08全targetを完了扱いにしない。
