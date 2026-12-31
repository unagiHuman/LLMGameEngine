# Quest 3 用出力モジュール quest-arm64 v1

2026-12-31 ｜ 段 1・設計案 ｜ engine `5c9bb753`、公開 SDK `20261231-004926-5c9bb75` ｜ **コマンドは提案。実装は設計の確認後。**

## 1　何ができるようになるか

Windows の標準 `js-three` の箱を一つ用意し、同じページを PC で両眼表示してから、Quest 3 に入れるデバッグ APK にする。PC では頭と両手を動かし、箱に向けて引き金を引く。実機が来るまでは、**Windows の VR 動作**と**署名済み APK の内容検査**を別々に判定する。APK の起動、快適さ、画質、ストア対応は保留する。

```powershell
# モジュール対応 SDK のゲームフォルダーで実行する案
engine modules add quest-arm64 --source C:\packs\quest-arm64.zip
engine run -Target quest-sim -RuntimeJson "$env:LOCALAPPDATA\MetaXR\MetaXrSimulator\76\meta_openxr_simulator.json"
engine build -Target quest-arm64
```

- 追加は 1 回。コアに XR の DLL・JS・ランタイム・ダウンロード処理を常駐させない。PC 試遊用ホストと APK 用の固定部品を同じ版の追加パックに入れる。通常の Windows、Web、Android の既定動作は維持する。
- PC は Windows x64、PowerShell 7.5 以上、.NET SDK 10.0.403、Node 24、Vulkan 対応 GPU とドライバーを用意。試遊は別途 Meta XR Simulator とその JSON が必要。APK 作成は JDK 21、Android SDK Platform 34、Build Tools 36.0.0 を追加。利用者の NDK・Unity は不要。APK 用のシェーダー収集にも Windows GPU を使う。
- 起動時に実行部名、機種、左右の推奨寸法、GPU、入力と提出枚数を表示。PC では `build/quest-sim/session.json`、APK では `build/quest-arm64/<名前>-debug.apk` と `inspection.json` を得る。署名鍵はゲームと配布物の外に保つ。
- **段 1 の実測**　既存の Meta XR Simulator 76 の Quest 3 設定で、公開 SDK の Vulkan デバイスから片眼 1680×1760 の左右単色を 3 コマ提出し、正常終了した。最初の試行は異常終了。成功条件と警告は §8。ゲームの VR 表示や両手操作はまだ試していない。
- 最初は Three.js r174 の WebXR 入口、左右 2 回の描画、Touch 系コントローラーに絞る。PC と端末の差を起動、ローダー、OS の通知に閉じ込め、時刻・視点・操作・WebGL2 命令・Vulkan への提出を共通にする。

**決めていただきたいこと（推奨順）**

1. 次段もこの PC では既存の 76 をプロセス単位で使う。新規 PC 向けの現行版 210 は、取得量・許諾を確認し導入の了承を得た時点で別に検証する。全体登録は維持する。
2. 標準の箱に VR 開始処理とコントローラーの反応例を足す。既存の任意のゲームを無条件で VR 化しない。カメラの置き方や入力の意味は作者が選ぶ。
3. まず Quest 3・没入 VR・Touch 両手・72 Hz を目標にする。手指追跡、MR、他機種、multiview と foveation は後続とする。

## 2　実行環境と不足時の知らせ方

| 検査する順 | 失敗時の表示案と扱い |
|---|---|
| ゲームの選択と追加パック | `SDK_MODULE_NOT_SELECTED` に追加コマンドを添える。別 SDK の ZIP、署名対象外の混入、ファイル不一致はモジュール名・期待値・実値とともに拒否。異なる版を混ぜない |
| PC 試遊 | 子プロセスだけで絶対パスを `XR_RUNTIME_JSON` に設定。ファイル・署名・実行部名を確認し、想定と違えば `QUEST_RUNTIME_MISMATCH`。HMD 不在なら `QUEST_NO_HMD` に runtime、呼出名、XrResult、JSON 指定例を付ける。既定の実行部に勝手に戻さない |
| 描画 | `QUEST_GRAPHICS_UNSUPPORTED` に GPU、XR 指定 GPU、必要バージョン、欠けた拡張・機能・形式を列挙。片目や通常の窓に切り替えて成功にしない |
| APK 作成 | `QUEST_TOOL_MISSING` に探した場所、必要版、導入先を表示。この PC では android-29/32/33 があり 34 が不足。ANDROID_HOME、JAVA_HOME、PATH と配布部品を検査。自動導入・同意なし |
| ゲームと梱包 | 独自 C#、未対応アドオン、未収集 shader、古い固定部品、別の鍵は順にファイル名・直し方を示す。候補フォルダーで検査し、失敗なら旧 APK と鍵を保持する |

### Simulator の扱い

[Meta の Windows 版](https://developers.meta.com/vr/downloads/package/meta-xr-simulator-windows/) は確認時 210.0（2026-12-23）。[単体版](https://developers.meta.com/vr/documentation/native/xrsim-intro/) は Windows の Vulkan、D3D11/12、OpenXR 1.0〜1.1 を扱い、Android も端末 GPU も含まない。[旧パッケージ](https://developers.meta.com/vr/downloads/package/meta-xr-simulator/) は v83 から非推奨。PC 上の既存 76 フォルダーは 439,025,034 B（約 419 MiB、補助ツールを含む）。**210 の転送量・導入後容量は公開ページで確認できず不明**。76 の値を 210 に流用しない。今回の新規取得は 0 B。

新規取得が必要な場合は配布画面の容量と適用条件を利用者が確認してからにする。[Meta Platforms Technologies SDK License Agreement](https://developers.meta.com/vr/licenses/oculussdk/) と[開発ツールのデータ利用](https://developers.meta.com/vr/policy/essential-data-use-tools-sdk/) を確認先とし、最新版固有の同意画面は未確認。Simulator は再配布しない。[有効化スイッチ](https://developers.meta.com/vr/documentation/native/xrsim-getting-started/) は HKLM\SOFTWARE\Khronos\OpenXR\1 の ActiveRuntime を変更し、他の OpenXR アプリにも影響する。無効化で以前の登録に戻す仕様。今回は取得・導入・許諾操作・全体の切替を行わない。[旧版の環境変数方式](https://developers.meta.com/vr/documentation/native/xrsim-getting-started-1.0/) の可否は版ごとに試す。

## 3　ゲーム側の契約

[標準ページ](../assets/templates/js-three/src/index.js) は箱・床と OrbitControls を作り、prepare の後で setAnimationLoop を使っている。既存ループを次の形にし、PC と Web では実際の開始ボタンから enterVR を呼ぶ。Quest 専用起動ではアプリの明示的な VR 起動を開始契機にして同じ関数に入る。Web は HTTPS 等の安全なコンテキストと利用者操作を守り、ブラウザーの実装を使う。

```js
renderer.xr.enabled = true
renderer.xr.setReferenceSpaceType('local-floor')
const rig = new THREE.Group()
rig.position.z = 3
scene.add(rig)
rig.add(camera)
for (let i = 0; i < 2; i++) {
  const ray = renderer.xr.getController(i)
  rig.add(ray, renderer.xr.getControllerGrip(i))
  ray.addEventListener('selectstart', () => box.material.color.set(0x48bfa1))
  ray.addEventListener('selectend', () => box.material.color.set(0xe2703a))
}
async function enterVR() {
  if (!await navigator.xr?.isSessionSupported('immersive-vr')) {
    throw new Error('QUEST_NO_IMMERSIVE_VR')
  }
  const session = await navigator.xr.requestSession('immersive-vr', {
    requiredFeatures: ['local-floor']
  })
  try { await renderer.xr.setSession(session) }
  catch (e) { await session.end(); throw e }
}
renderer.setAnimationLoop((time, frame) => {
  if (!frame) controls.update()
  box.rotation.y = time * 0.0008
  renderer.render(scene, camera)
})
```

上は入力を確かめる最小差分。どちらの手でも色が変わる。指した物だけを選ぶ場合は targetRaySpace から Raycaster で交差を調べる。両手同時押しは手ごとの状態を持つ。平面に戻る時はカメラと controls の姿勢を復元する。アプリが独自の XR 形式を覚える案は Web で二重実装になるので見送る。

| r174 が使う境界 | 初版の振る舞い |
|---|---|
| navigator.xr | EventTarget、isSessionSupported、requestSession。immersive-vr 1 本、opaque。必須機能の不足は NotSupportedError と名前、未対応の任意機能は enabledFeatures から除外し診断に記録。重複開始と終了済み session は InvalidStateError |
| XRSession | requestReferenceSpace、request/cancelAnimationFrame、updateRenderState、renderState、inputSources、visibilityState、end。inputsourceschange、visibilitychange、end、select・squeeze の開始／成立／終了。depthNear/Far は次フレームで左右同時反映 |
| XRFrame | session、predictedDisplayTime、getViewerPose、getPose。viewer、local、local-floor と offset、reset。右手系 m、+Y 上、−Z 前。床は LOCAL_FLOOR（1.1 または EXT）か実測 STAGE から原点補正。無ければ local-floor を拒否。無効な姿勢は null。フレームの有効期間外はエラー |
| 描画 | makeXRCompatible、XRWebGLLayer、framebuffer、幅・高さ、getViewport(view)、2 個の XRView、非対称 projectionMatrix、transform と inverse。r174 本体の ArrayCamera、getController/Grip、setSession、setAnimationLoop を通す。XRWebGLBinding は公開せず r174 の baseLayer 分岐を選ぶ |
| 入力 | 左右の XRInputSource、handedness、tracked-pointer、profiles、gripSpace、targetRaySpace、gamepad、振動。index は接続順で左右を決めず handedness を使う |
| 対象外 | inline、immersive-ar、bounded-floor、手指、深度センシング、アンカー、透過、WebXR Layers、外部 FBO の読戻し。未公開 API は機能検出可能にし、非対応操作は例外または WebGL エラーと対象名を残す |

照合先は [Three.js r174 WebXRManager](https://github.com/mrdoob/three.js/blob/r174/src/renderers/webxr/WebXRManager.js)、[WebXR Device API](https://www.w3.org/TR/webxr/)、[Gamepads](https://www.w3.org/TR/webxr-gamepads-module-1/)。Web 書出しや IWER は別の比較経路で、ネイティブの loader、Vulkan、APK の検証には数えない。

## 4　OpenXR と描画の境界

| 論点 | 候補と推奨理由 |
|---|---|
| C# | 全関数の手書きは ABI の追従が重い。**Silk.NET.OpenXR 2.23.0** の型と core 関数、拡張は xrGetInstanceProcAddr で得る型付き関数ポインターを推す。既存の Silk.NET.Vulkan と同版。AOT では固定の INativeContext、必須シンボル検査、静的な型参照を使う。リフレクションは今回の外部試験限定 |
| Vulkan の生成 | **XR_KHR_vulkan_enable** では graphics requirements と instance/device 拡張文字列を事前取得し既存の作成情報に重複なく足せる。enable2 なら runtime が生成を仲介する。**最初は試験で通った enable を明示選択**し、要求を全件検査する。enable2 限定の実行部や警告の解消には [xrCreateVulkanInstanceKHR](https://registry.khronos.org/OpenXR/specs/1.0/man/html/xrCreateVulkanInstanceKHR.html) → [xrGetVulkanGraphicsDevice2KHR](https://registry.khronos.org/OpenXR/specs/1.1/man/html/xrGetVulkanGraphicsDevice2KHR.html) → xrCreateVulkanDeviceKHR を別経路で検証し、XR と VkResult を両方判定。無言で切り替えない |
| 描画 | ゲーム関数を左右 2 回呼ぶと入力や時刻まで進む。**r174 の ArrayCamera で 1 回の render から左右 2 viewport に描く**。単一の横長 FBO と深度を使い、影・更新を共有する。後で multiview の 2 層配列へ変更可能 |
| 最終出力 | 片目ずつの独立した XR swapchain（arraySize=1、sampleCount=1）に **2 回の全画面描画**で左右を切り出す。色・上下・寸法を同時に調整でき、XR 画像への transfer を必須にしない。直接描画は FBO と所有期間が複雑。試験の転送 clear は接続確認専用 |
| 時刻と同期 | 窓の VSync や Java の Choreographer と二重に待たず **OpenXR が主時計**。最初は 1 フレーム進行中、描画スレッドが XR セッションと graphics queue を所有。JS はページ所有スレッドで時刻と入力のスナップショットを受け、命令列とフレーム番号を返す |
| 入力 | 番号固定の OS ゲームパッドでは姿勢と左右が取れない。**OpenXR Action** を左右の subaction path に割り当て、実際に有効な機能だけを JS に出す |
| 休止 | 毎回 Activity ごとゲームを捨てると保存前の状態を失う。**ページとゲームを保ち、表示世代を交換**する。端末による process 終了には既存の保存を使う |

### 4.1　依存の固定

| 対象 | 採用案・根拠 |
|---|---|
| 共通 | [Silk.NET.OpenXR](https://www.nuget.org/packages/Silk.NET.OpenXR/2.23.0) 2.23.0、MIT、生成対象は OpenXR 1.1.54。要求 API はまず 1.0、拡張は列挙して有効化。binding の版は runtime の保証ではない。試験は Extensions.KHR も同版で復元 |
| Windows x64 | [NuGet OpenXR 1.1.47](https://www.nuget.org/packages/OpenXR/1.1.47) の native/x64/bin/openxr_loader.dll、Apache-2.0。nuspec は著者 Khronos Group、所有者 Axodox。公式ソースへのリンクと配布者を区別し、配布前に由来を審査し、使用 DLL の SHA-256 `be2e495132a8e78f1c7aae5fbea551af599479dfa18f07189a7f58f182dada89` を固定。Simulator の DLL は同梱しない |
| Android arm64 | [Maven Central の Khronos AAR](https://central.sonatype.com/artifact/org.khronos.openxr/openxr_loader_for_android/1.1.52) `org.khronos.openxr:openxr_loader_for_android:1.1.52`、Apache-2.0。jni/arm64-v8a/libopenxr_loader.so のみを取り出す。専用の Meta loader は不要。[Meta が示す下限](https://developers.meta.com/vr/documentation/native/android/mobile-openxr/) は 1.0.34、Quest 3 では OS v62 以降。今回の端末対象はさらに下記 Manifest で限定する |

AAR は実際に展開検査した。3,916,406 B、SHA-256 `0d6ea1fd6720cffde5b1692ed770ad74b856cacb71e3b1c235cbe7688d1cd6f6`。ELF は AArch64、1,597,928 B、`5da3085d006a553ab84e0fa4df7dda6ba4a4c8b277b5f9cf554a06803cce6ccf`、LOAD 3 本とも 16 KiB 整合。直接依存は libdl、liblog、libandroid、libm、libc。AAR の META-INF/LICENSE、各配布物の著作権・許諾・NOTICE と依存の出所をパックに残す。端末での動的解決は未確認。

### 4.2　現在の経路と変更案

現在は `JsScreenGame.Frame` がページから命令列を受け取り、`WebGl2Backend.Record` が `Executor.BeginOutput/EndOutput` を通して Forward の出力に描く。Android は `CreateWindowRenderer(...RendererDevice)` と `CreateWindowPresenter`、ANativeWindow、VkSurfaceKHR、VkSwapchainKHR で表示する。XR では次の順に分離する。

1. xrCreateInstance → xrGetSystem(HMD) → PRIMARY_STEREO 2 view、OPAQUE、推奨寸法・上限、必要機能を調べる。XR が選ぶ VkPhysicalDevice を使い、既存の GPU 順位で差し替えない。DeviceRequest の追加 device 拡張だけでは instance 作成と GPU 選択に間に合わない。ForwardDevice に任意の生成方針を渡し、既定の呼出元と XR 型への依存を分離する。
2. 同一 VkInstance、physicalDevice、VkDevice、graphics queue family/index を XrGraphicsBindingVulkanKHR に渡す。別 GPU へのコピー、Win32 外部メモリ共有、Android surface と通常の presenter を介さない。異なる GPU を後から接続する案は拒否する。
3. XRWebGLLayer の framebuffer は JS の不透明な識別子。セッション世代とフレーム範囲を検査し、GL 命令側で専用の色・深度へ結ぶ。左 (0,0,wL,hL)、右 (wL,0,wR,hR)、全体 (wL+wR,max(hL,hR)) を実寸から作る。viewport、scissor、MSAA 解決、WebGL 下原点と画像上原点の変換を検査。深度と左右のクリア、履歴やフィルターは境界を越えない。画面全体を前提にする FSR・時間処理、HTML 合成は初版の XR では無効を明示し、必須指定なら拒否する。
4. xrEnumerateSwapchainFormats の順と双方の形式能力から sRGB RGBA/BGRA を優先。Three の出力が既に sRGB 符号値なら一度線形化して sRGB attachment に書く。UNORM は線形値を渡す経路を検証した場合だけ許す。左右で異なる色、灰色、非対称の文字、近遠の物体で二重変換・上下反転・視差を検査する。
5. WebXR には各眼の FOV と near/far から WebGL の Z 範囲で行列を作る。Vulkan の Z 変換は既存 backend に 1 回だけ任せる。XR への pose と fov は同じ予測時刻の locate 結果を渡す。ゲームの camera rig 移動は描画側だけに掛ける。

### 4.3　フレーム、休止、破棄

- イベントを空まで読み、READY で xrBeginSession。running 中だけ xrWaitFrame → xrBeginFrame。predictedDisplayTime と period を記録し、XrTime の差を ms にしてページ時計の原点へ対応付ける。通常の固定 60 分割の時刻や追いつき用の描画スキップを流用しない。simulation の固定 tick とは分ける。
- 入力同期と xrLocateViews はその予測時刻で行う。shouldRender=false、姿勢が無効、アプリ休止中なら描画を省き、開始したフレームは layerCount=0 で xrEndFrame。取得後に片目が失敗したら取得状態を追跡し、待機済みだけを解放する。timeout は wait 再試行、セッション喪失は世代ごと廃棄。片目だけ提出しない。
- 各眼 xrAcquireSwapchainImage → xrWaitSwapchainImage → 対応する VkImage に記録・submit → xrReleaseSwapchainImage。画像は runtime 所有。アプリ所有の view と一時資源だけを解放する。[Vulkan の返却条件](https://registry.khronos.org/OpenXR/specs/1.1/man/html/XR_KHR_vulkan_enable-swapchain-image-state.html) に従い COLOR_ATTACHMENT_OPTIMAL と指定 queue family に戻す。submit と XR は同一 queue で直列化。命令領域と中間画像の再利用は fence 後。試験の QueueWaitIdle は毎フレームの製品経路に残さない。
- XrCompositionLayerProjection 1 枚に左右 2 view を順に設定して xrEndFrame(predictedDisplayTime)。FOCUSED だけが操作可。VISIBLE で描画を継続し、フォーカス喪失時は押下をキャンセルして振動を止める。Android onPause で音声・更新を止め、イベント処理は止めない。
- 正常終了は xrRequestExitSession、STOPPING で xrEndSession。再 READY と onResume がそろったら時計を再基準化。基準空間の変更は指定時刻で reset。EXITING、LOSS_PENDING、Activity 再生成では新規入力を止め、GPU 完了後に view、swapchain、space、session、action、device、instance と JNI 参照を依存の逆順に解放。device lost は旧ハンドルを再利用せず原因を報告して再起動する。

### 4.4　両手

[OpenXR の Interaction Profiles](https://registry.khronos.org/OpenXR/specs/1.1-khr/html/xrspec.html) に従い、`/interaction_profiles/oculus/touch_controller`、利用可能なら XR_META_touch_controller_plus の専用プロファイルに binding を提案。/user/hand/left と right に同じ action set を attach し、xrSyncActions、各 action の isActive と現在の profile を確認する。

| OpenXR | WebXR |
|---|---|
| aim/pose、grip/pose | それぞれ action space を作成。xrLocateSpace を頭と同じ時刻・基準空間で実施。無効な手は隠し、切断時は inputsourceschange。手の識別に配列の添字を使わない |
| trigger/value、squeeze/value | xr-standard の buttons[0,1] と select、squeeze。押下遷移は runtime の boolean action を使い、連続値は別に記録。キャンセルで成立イベントを作らない |
| thumbstick、click、touch、左 X/Y・右 A/B | touchpad の空き枠を保ち、軸[2,3]（Y 符号変換）、ボタン[3,4,5]。OS 予約ボタンは割り当てない |
| output/haptic | 対応時のみ gamepad.hapticActuators の pulse を xrApplyHapticFeedback へ。強さ 0〜1、ms→ns、停止は xrStopHapticFeedback。失敗を返し記録。Simulator で命令と左右は検査できる。体感は実機のみ |

## 5　ファイル別の責任と試験範囲

「予定」は追加先の名前。現行ファイルは接続点を示す。**段 1 ではいずれも変更しない**。

| 通る環境 | ファイル | 担当・PC で判定できる範囲 |
|---|---|---|
| 共通 | `assets/templates/js-three/src/index.js`、`src/Engine.Js/js/page.js`、`gl.js`、予定 `platforms/quest-arm64/js/webxr.js` | 同一ページ、選択時の JS 注入、RAF、入力、XR 専用 FBO。r174 自体の改変なし。PC でイベント・行列・描画を検査 |
| 共通 | 予定 `src/Engine.Js.Quest/XrSession.cs`、`XrActions.cs`、`XrPage.cs`、現行 `src/Engine.Js.Game/JsScreenGame.cs` | XR の時計、状態、入力、Node への受け渡し。既存のページ実行と表示を分離し、ウィンドウ不要のホストを追加。PC で状態遷移・入力再生を検査 |
| 共通 | `src/Engine.Rendering.Vulkan/ForwardDevice.cs`、`ForwardFrameRecorder.cs`、`src/Engine.Rendering.WebGL2/WebGl2Backend.cs`、`Executor.cs`、予定 `src/Engine.Js.Quest/XrPresenter.cs` | 生成要求、GPU 選択、左右の描画・提出。PC ドライバーまで。XR 具象型は追加 DLL に閉じ、共通部は汎用のデバイス生成と外部出力の契約に限定 |
| Windows 専用 | 予定 `platforms/quest-arm64/sim.ps1`、`win-x64/QuestSimHost.dll`、`openxr_loader.dll` | CoreCLR、Windows libnode、JSON と GPU、Simulator。APK 専用バイナリはここを通らない |
| APK 用の作成・検査を Windows で実行 | `eng/distribution/engine.ps1`、`modules.ps1`、`eng/binary-sdk/build-game.ps1`、予定 `eng/binary-sdk/quest/build.ps1`、`pack.ps1` | 配布 ID、ゲーム lock、必要工具、Cook、鍵、最終 APK の検査。起動は判定しない |
| APK のみ | 予定 `eng/quest/platform/AndroidManifest.xml`、`QuestActivity.java`、`bridge.c` → classes.dex、libengine.so | ランチャー、JavaVM、Activity の global ref、pause/resume、音声。PC は DEX・JNI 名と署名の静的検査まで |
| APK のみ | 予定 `src/Engine.Js.Quest.Android/GameHost.cs`、`AndroidLoader.cs`、`lib/arm64-v8a/libopenxr_loader.so` | Android runtime 探索、loader 初期化、端末での session。PC は ELF、依存、ABI の照合まで |
| APK のみ | 予定 `eng/modules/quest-runtime.json`、`eng/quest/host-inputs.cjs`、`libengine.so`、`libnode.so`、`assets/game/shaders.pkg` | 固定版、AOT のトリミング結果、WGL2PKG2、ゲーム資産。PC では digest、収録と再生を検査。端末の JIT・描画は未判定 |

### Android から借りる部分と追加物

- [既存モジュール](engine-modules-v1.md) の `eng/modules/owners.json` に `platforms/quest-arm64`、`check.cjs` に配布表と依存の検査を追加する案。JS はパック専用パスに置く。Engine.Js 系の js/ に置いた場合は `js.json` で単一所有にする。core から静的 import しない。Android ZIP 全体を依存にせず、同じソースの工具は各パックの自己完結するパスに生成し、両方入れても上書きしない。
- [Android](engine-android-module-v1.md) の `eng/binary-sdk/android/{tools.ps1,game-files.cjs,cook.cjs,cook.ps1,shaders.ps1,pack.ps1}` から、標準ページの許可リスト、素材照合、シェーダー収集・再生、鍵、zipalign、apksigner、候補の交換を再利用する。現行の厳密な 33 固定・ファイル一覧・権限検査を緩めず Quest の期待表を別に与える。追加部品は pose、character、animation とその依存だけ。XR の JS はパック所有の固定部品で、任意の .so 持込を許す入口にしない。
- `eng/modules/android-runtime.json` の **libnode.so は再利用**する案。Node 26.15.0、Node-API 10、ICU 78.3、API 33、run 52743001607。JS の接続は既存 Node-API で足りる。ABI や V8 設定の変更時だけ再構築。**libengine.so は新規 NativeAOT リンク、classes.dex は再生成**。現行 `eng/android/build-host.sh`、`host.targets`、`locks/` と GitHub ビルドを基に Quest 用を固定する。SDK 使用者はリンクしない。
- `node eng/android/host-inputs.cjs` は lock 対象プロジェクトの C# や platform 入力も照合する。共通の C# を変えれば Android 側も古くなる。製品統合時には Android 用も GitHub で再生成し照合・回帰するか、入力が変わらない独立実装にする。Quest 版は追加プロジェクト、loader、JNI、JS と pose MARK も含め、別 run の混在を拒否する。通常 Android の固定表を流用して古さを隠さない。
- `eng/android/platform/GameAssets.java`、`PlatformGraphics.java`、保存・AAudio と文字処理は共用候補。`GameActivity.java` の SurfaceView と `src/Engine.Js.Android/GameHost.cs` の Frame/Attach/Detach は XR で置換する。UI thread は通知を送り、XR 所有スレッドを待ち続けない。JNIEnv を共有せず必要時に attach/detach。JavaVM と生存中の Activity を使い、null instance から xrInitializeLoaderKHR を取得、XrLoaderInitInfoAndroidKHR で **拡張列挙前**に初期化。[Meta の初期化手順](https://developers.meta.com/vr/documentation/native/android/mobile-openxr-instance-session/) に従い XR_KHR_android_create_instance を有効化し XrInstanceCreateInfoAndroidKHR に VM と Activity を渡す。参照は instance 廃棄後に解放する。

### Quest 固有の APK 検査

[Meta の没入型 Manifest](https://developers.meta.com/vr/documentation/native/android/mobile-native-manifest/) と [Meta VR OS SDK の版](https://developers.meta.com/vr/documentation/android-apps/metavr-os-sdk-versioning/) を基に、次を初期案として固定する。ストアの申請判定は行わない。

| 場所 | 期待値 |
|---|---|
| manifest | Android min 33（既存の native 部品）、target/compile 34。別軸の metavr:uses-metavr-sdk は公式例の min 201 / target 207 を暫定候補にし、段 4 で対象 OS と aapt2 の出力を照合して固定する。min は旧 OS の導入を制限する。headtracking は `android.hardware.vr.headtracking` version 1 required、Vulkan 1.3、installLocation=auto |
| application / activity | com.oculus.supportedDevices=`quest3`、debuggable、extractNativeLibs=false、exported、landscape、singleTask、resizeableActivity=false、黒背景 fullscreen、configChanges。MAIN、LAUNCHER、com.oculus.intent.category.VR |
| AAR の manifest | 現行は Gradle の自動 merge がない。org.khronos.openxr.permission の OPENXR、OPENXR_SYSTEM、queries の org.khronos.openxr.runtime_broker と system_runtime_broker、OpenXRRuntimeService と OpenXRApiLayerService を保持。AAR の min/target 24 でアプリを上書きしない。INTERNET はゲームの明示指定時だけ |
| 検査と出力 | 専用 quest.json で applicationId と projectId、version、通信を固定。%LOCALAPPDATA% 配下で ID 別のデバッグ鍵を DPAPI 保護。v2/v3、証明書、最終 manifest、DEX、JNI、3 本の ELF と依存・16 KiB 配置、許可ファイルだけ、ゲーム・shader・固定部品 hash を署名後の実物から検査。inspection.json に SDK、工具、OS 目標、検査結果、APK hash、deviceRun=not-tested を残す |

## 6　端末に要求する機能

現在の [AndroidVulkan.cs](../src/Engine.Rendering.Vulkan/AndroidVulkan.cs) の検査を XR に丸ごと適用しない。次はエンジン側の要求であり、Quest 3 実機の対応表ではない。

| 区分 | 必要条件・不足時の扱い |
|---|---|
| OpenXR | HMD、PRIMARY_STEREO 2 view、OPAQUE、LOCAL・VIEW、床を要求するゲームには床空間、Touch action、Vulkan binding。Android は loader_init_android、android_create_instance。周波数は XR_FB_display_refresh_rate があれば 72 を列挙後に要求し実値を記録。なければ period を観測して未確認扱い |
| 維持 | Vulkan loader/device 1.3 以上、dynamicRendering、graphics queue、80 B push constants、color attachment 2 以上。VK_EXT_depth_clip_control + depthClipControl、VK_KHR_push_descriptor または 1.4 pushDescriptor。現行 WebGL2 backend の要件を引き継ぐ。XR の許容 API 範囲と交差しない場合は停止 |
| 形式 | RGBA8 UNORM の color/sampled/transfer 両方向・linear filter・BlitSrc、R32_UINT の color/TransferSrc、D32 または D16 の depth/sampled/TransferSrc、XR 交換画像の color attachment、横長 FBO の寸法・サンプル数・メモリを実照合。初版は single sample を基準。要求 MSAA をサポートできない場合は診断する |
| VR 表示から外すもの | アプリ自身の VK_KHR_surface、VK_KHR_android_surface、VK_KHR_get_surface_capabilities2、VK_KHR_swapchain、KHR/EXT の surface_maintenance1 と swapchain_maintenance1 の組、swapchainMaintenance1 feature。present queue、identity transform、surface の TransferDst・BlitDst・UNORM 制約、present fence、vkQueuePresentKHR も不要。runtime 自身の拡張要求は別途満たす |
| 実機リスク | クリップ制御と push descriptor は PC 成功から推定しない。欠ければ具体名で拒否する。診断版の頂点 Z 変換・descriptor pool は別途同等性と負荷を確認してから製品化を判断。現行 Android はエミュレーター診断だけで通常 APK の実機実績なし |
| 後続 | multiview は VkPhysicalDeviceMultiviewFeatures、maxMultiviewViewCount≥2、viewMask と 2 層画像、左右 uniform/シェーダー・カリングを照合。固定 foveation は XR_FB_foveation、configuration、Vulkan と swapchain_update_state の対応を検出し、runtime の要求に沿う直接描画経路で比較。最終転送だけの低解像度化では本体の描画費が下がらない |

## 7　速度の見通し

[Quest 3 の 100%](https://developers.meta.com/vr/essentials/render-scale/) は片眼 1680×1760、物理パネルは片眼 2064×2208。両眼で 5,913,600 画素、[72 Hz](https://developers.meta.com/vr/blog/gdc-2026-day-1-hands-agents-performance/) では約 4.26 億画素/秒、1 コマ 13.89 ms。これは全工程の周期。CPU と GPU は重なり得るが各々に待ちと合成の余裕を残す。実行時は xrEnumerateViewConfigurationViews を優先し、機種名から固定しない。

| Windows 単眼の材料 | GPU 中央値・画素比だけで 100% 両眼に換算した値 | 意味 |
|---|---|---|
| 今回の標準の箱、1680×1760 | 0.618 ms（p95 0.999）→ 約 1.24 ms | PC では軽い。CoreCLR、RendererDevice、5 秒指定、291 コマ、エラー 0、JS 中央 0.170 ms。実間隔中央値 16.65 ms で 72 Hz は確認していない |
| CampfireVenison 冒頭／火が最大、2400×1350 | 2.08／3.03 ms → 約 3.80／5.53 ms | この PC で候補。実フレーム間隔の最大は 46.51／43.73 ms で停止もある |
| stream-plain、同寸法 | 11.82 ms → 約 21.57 ms | 既に予算超過の恐れ。取得 13 コマだけ。品質と解像度を再検討する候補 |

箱は `artifacts/engine-quest/mono1/stats.json`。指定 1344×1408、DPR 1.25 で実出力と canvas が片眼相当。638 draws、backendMemoryBytes 142,484,992。

作例 2 本は共通ルート `artifacts/js-stats-gpu-time/{report.md,games.txt}` の 12 月 24 日、RTX 4070 Laptop、旧 CoreCLR 製品に計測 DLL を入れた 4 秒の記録。アドオンの APK 対応は別。換算式は gpuFrameMs × 5,913,600 ÷ 元画素数。描画命令増、影の共有、周波数変化、解像度に依存しない処理、端末の帯域、転送と XR 合成を含まない。**Quest の所要時間には換算できない**。0.8 倍なら片眼 1344×1408、画素数 64%。解像度低下は明示的に選択する。

100% の RGBA8 両眼 1 組は約 22.56 MiB。同寸の中間色と D32 だけで約 45.12 MiB、仮に XR 側が 3 組ならさらに約 67.68 MiB。MSAA、ドライバー、テクスチャ等は別。実装後に CPU の更新・命令生成、左右 draw、GPU 本体と転送、peak、欠落・連続遅延を分けて測る。

## 8　通った範囲と続き

試験は別置きの CoreCLR プログラム。共通ルート `artifacts/engine-quest/` にソース・再現手順・ログを保存した。公開 SDK の DLL は改変していない。標準箱と試験の Engine.Rendering.Vulkan.dll の SHA-256 は一致した。以下は実際の呼出結果。

| 証拠 | 事実と判定 |
|---|---|
| `pc1/probe.log` | 元の HKLM 登録は Oculus。runtime 1.210.0、拡張 37 件、instance 成功。xrGetSystem(HMD) が XR_ERROR_FORM_FACTOR_UNAVAILABLE (−35)。ヘッドセット未接続 |
| `sim1/probe.log` | 子プロセスの JSON 指定で Meta XR Simulator 1.76.0、system は Meta Quest 3。標準のデバイス構成で左右それぞれ 3 画像を列挙し READY に到達。提出成功なし。セッション破棄警告を伴い終了コード 0xC0000005。障害の発生箇所・単独原因は特定していない |
| `sim2/probe.log` | 同じ JSON で XR_KHR_vulkan_enable、実行部指定とエンジンの physical device ハンドルが一致。NVIDIA GeForce RTX 4070 Laptop GPU、Vulkan 1.4.341、queue 0/0。左右各 1680×1760、R8G8B8A8_SRGB、3 枚ずつ。最初は空の 1 コマ、その後 FOCUSED で 3 コマ、各 2 view の projection 1 枚を提出。xrEndFrame は各回 Success、STOPPING → xrEndSession → exit 0 |
| `Program.cs`、`Frame.cs`、`Paint.cs` | XR.GetApi、WebGl2Backend と ForwardRenderer の実デバイス・queue を使用。試験専用に private field を読み、左右 X=−0.03/+0.03 m の pose/FOV で各 index 0→1→2 を取得。待機、赤／緑の vkCmdClearColorImage、layout 復元、submit、完了待ち、release。独自コマンドなのでエンジンの SubmittedSerial は 0。ゲームの描画や表示画像の目視検査は含まない |

**再試験で変えたこと**　`WindowPresentPath.RendererDevice` と GpuMarkers を有効化し、runtime が要求した device 拡張から既に有効な swapchain、external_memory_win32 を除いた名前を AdditionalDeviceExtensions に渡した。Win32 の surface、debug_utils、win32_keyed_mutex 等が利用可能になった。この Simulator 自身が表示用拡張を要求する。instance 要求のうち Vulkan 1.1 で core 化した get_physical_device_properties2 と external_memory_capabilities の名前は直接追加していない。拡張名の完全な受け渡しや他の GPU の選択は段 2 の課題。

**残る警告と限界**　enable2 の利用に関する警告、timestamp 非対応、timeline semaphore の代替動作、終了時の undestroyed spaces が出た。試験が作成した LOCAL の破棄は記録され、Simulator 内の VIEW 生成も見える。警告の帰属は未確定。エンジン管理分は 47 作成・47 解放、live 0、残り 0 B、ピーク 9,216,256 B。runtime 内の全回収は未確認。予測周期 13,888,888 ns でも最初の提出間隔は予測時刻で約 27.8 ms。3 コマで速度は判定しない。試験後も HKLM は Oculus のまま。

### 段階案と終了条件

| 段・概算（1 人、待ち時間別） | Windows で判断すること | 端末まで残ること |
|---|---|---|
| 1　今回 | 接続試験、設計、固定部品の調査まで | 製品実装全体 |
| 2　共通の XR 出力 3〜5 人日 | 正規の生成経路と session ループ、左右の非対称テスト図を PC で提出。実行部と GPU 不一致、途中失敗、shouldRender=false、停止・再開・再生成を模擬して旧資源を回収。両眼画像と時刻・終了時の残数を保存 | Android の生成、実トラッキング、レンズ、遅延 |
| 3　r174 と両手 5〜8 人日 | 同じ標準ページを PC の Simulator で動かし、近景・全景・短い頭移動で視差と接地を確認。左右を別々に動かし、押下・離脱・同時入力・振動要求、フォーカス喪失、1 コマ 1 更新を記録。通常 Windows と Web の分岐も確認 | Touch Plus 実機の追跡・振動、快適さ |
| 4　固定部品と APK 4〜7 人日 | 配布側の GitHub で ARM64 を生成し Windows で照合。記録した視点・操作を Cook 入力にし、XR 用 shader を含むオフライン再生と未収集時の拒否を確認。追加後の 1 コマンドで同じゲームを署名。権限・鍵・改変と失敗時の旧 APK 保持を検査 | OS の許可、端末 loader、JNI、AOT、実 GPU の初回描画、休止復帰 |
| 5　配布確認 2〜3 人日 | 空のキャッシュ、core だけ、追加後、取り外し、誤版、工具不足で診断と容量差を確認。PC で動かしたソースと APK 内のゲームの対応を receipt で照合。従来の出力に XR 依存がないことを検査 | 実機試験、発熱、持続 72 Hz、ストア提出はこの計画外 |

[従来の Target 宣言](render-target-portability-v2.md) の quest3-mono-light / standard、[対応表](platform-matrix.md) の扱いは据え置く。段 2 以降は設計確認後に着手する。
