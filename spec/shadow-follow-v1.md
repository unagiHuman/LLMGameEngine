# カメラ追従cascade／Web Shadow値更新 v1

2026-10-22：例の縞状自己影を[Receiver-plane補正](receiver-plane-shadow-v1.md)で修正。[SDKと3形式の実行結果](../plans/instant-game-shadow-bias-progress.md)。既存のrefit／値更新ABIは維持する。

2026-10-22。既存Refit・Native値更新を、ゲームの自由CameraとWebのフレーム更新へ接続する。[検証記録](../plans/instant-game-shadow-follow-progress.md)。

## 公開C#

表示CameraはForwardCameraの既存規約に従い、ViewDirectionをeye−target方向とする。Cameraの移動・回転・投影変更後、既存RenderDirectionalShadow.Refit(camera, casterDepthPadding)を呼ぶ。これは明示的な作者の選択であり、全Sceneへ暗黙のrefitを追加しない。

同じFrameにWithDirectionalShadowValues(values)を適用する。NativeはSetDirectionalShadowValues(values, input)後に描画する。WebはRenderWebScene.Update(scene, values)で、マッチするSceneと値をまとめて公開する。公開前のCPU検査に失敗した場合、FrameJson／Revisionは変えない。

RenderAuthoringPlan.WithDirectionalShadowValues(values)は、同一レイアウトのCPU intentだけを複製する。Shadow ID・Scene ID・Light ID／方向、単一／cascade、filter、段数・順序付きmap ID・sizeは固定。投影、選択View、split、bias／PCF・blendは既存宣言の検査を通した値を使う。Shader CookやGPU ownerの再作成は不要。レイアウト変更は従来の候補Cook／交換を使う。

## Web frame

既存frame.shadowへ省略可能なvaluesを追加する。値は既存Shadow schema1〜4の完全な宣言で、deltaではない。省略時はCook時の宣言を使い、明示nullは拒否する。packet／manifestの元の宣言・hash・初期Frameは維持する。旧クライアントが新しい値を黙って無視する運用はしない。

フレーム全体をコピーし、レイアウト・宣言・選択View・casterの有限射影を検査する。材質の他のTexture／Uniform／Lighting変更はこの操作では許可しない。材質Shadow値を元のownership tokenへ正規化してresource identityを比較する。

既存GPU資源へ、各caster mapの64byte投影、lighting passの80／384byte Shadow uniform、各材質のShadow uniformを送る。generic computeのShadow値も、そのフレームの宣言から毎回埋める。cached uniform preparationへ作成時の投影値を固定しない。Light ordinalは各bindingの既存Light tableに保持する。

投影を使うcaster cullingも同じ候補値を参照する。成功したGPUフレームとともにShadow image・値・観測revisionを受理する。CPU／GPU候補失敗時は、受理画像を交換せず、全Shadow uniformを前の値へ戻す。Cook metadataは変更しない。report.shadowValuesは成功フレームの値を返す。

## 例と範囲

[SceneDemo](../assets/showcase/scene-shadow-follow/SceneDemo.cs)では、3段の1024／512／256・Interpolated cascadeを表示Cameraへrefitする。近景・遠景・反対側・右drag／WASD／QEと、opaque caster／透明receiverを使う。初期Cookは固定の所有宣言を使い、live HostがFollowShadowsを有効化してrefit値をフレームへ送る。初期の所有hashへRuntime依存の丸めを混ぜない。

既存の1〜4段と単一mapのレイアウト内値更新を扱う。今回の実行確認は3段cascade。Caster padding、split・map解像度の選択は作者の責任。透明Shadow生成、Light方向変更、Cube／屈折／OIT、交差Mesh、写実画質と全frame60FPSは別工程。
