# SSGI rigid Motion / local reactive v1

2026-10-23。[静止Worldの時間蓄積](scene-ssgi-temporal-v1.md)に追加するopt-in。受入記録は[進捗](../plans/instant-game-ssgi-motion-progress.md)。

`ScreenGlobalIlluminationOptions { Temporal=true, Motion=true }` は、既存の成功後commitされたrigid Motion tableから前UV／device depthを取得する。Motion単独は拒否する。`ResolveTemporalMotion` は現在のpacked Surfaceと前成功Surfaceのdepth／world normal／exact uint ID、age、有限値と近傍clampも引き続き検査する。GPU Historyは従来と同じceil-half LinearColor＋packed Surfaceの2個、4個のretained RGBA32F信号。RGBはirradiance/pi、alphaはage0〜32。通常frameで画像readbackやGPU資源作成を追加しない。

## 成功frameとBinding

`RenderWebScene(ForwardFrameInput, plan, shadowSceneId)`／`Update(ForwardFrameInput)` が検証済みBindingを明示して公開する。CanonicalStateは送らない。Cookのpacketはplan／scene hashから作った静的publication Bindingを持ち、実行時HostのBindingに置換する。前成功のCamera／World／Mesh hash／SourceEntityId／MotionIdentityをrendererが所有する。Motion frameには既存契約どおり全instanceの非空MotionIdentityが必要で、不足は入力拒否する。前成功側に相手がない／世代が違う、Mesh／vertex program変更、run／epoch変更、rewind、cutは対応無効として現在frameへ戻す。Motionを提供しない構成はMotion=falseの方式とrevision resetを使う。失敗したframeは前成功状態を進めない。

Motion＋opaque固定topology LOD crossfadeは新しいWeb packet11を使う。旧packet10はMotionを受理しない。Plan schema12／Vulkan ColorPlan35の従来形式は維持する。crossfadeが現在または前成功frameで非nullなら、その物体のrigid Motionを無効にする。weight0／25／50／75／100%と遷移直後も含む。安定した次の成功ペアから再開する。他の物体のMotion照合は維持する。CPU変形layout、生成geometry、layer、透明とのcrossfade併用拒否は維持する。

## 半解像度の代表pixel

Motion modeは、half index pに対しfull pixel `min(2*p+1, fullExtent-1)` を明示してTrace／空間Guide／Surface record／Motion／reactiveを揃える。正規化half中心をそのままfullへ掛けると、偶数extentではpixel境界に一致し、reciprocalやFMAの丸めで隣へ移る。画面サイズが奇数のときも、前UVから`floor(previousUv*fullExtent/2)`でdonor cellを選び、最後のcellをclampする。旧Motion=false graphは変更しない。

CPUのblend oracleはnearestの整数境界だけ±1/64 half texel内の候補を扱い、同じ一つのdonorのRGBベクトルとageを比較する。pixelの除外はしない。GPU Motion座標そのものは配布Planへ追加しない別の診断passでも照合し、試験Sceneの最大差.004486084 half texelを記録した。これは任意のCamera／悪条件行列への精度保証ではない。

Webではcrossfadeの二つの描画instanceへ展開する前のsemantic frameをMotion／temporal metadataに渡す。GPU raster／影はprivateな二重化listを使う。これにより一つのuint IDを二重登録せず、中間weightでも他の物体の対応を保つ。

## 局所reactive

`ScreenGlobalIlluminationReactiveState.Prepare(scene, influenceDistance=8.3f)` は前成功geometryの小さい所有snapshotと比較する。実際のMesh全頂点／index hash、ID／incarnation、World、材質割当、crossfade両Meshのboundsを扱う。変更した物体ごとに前と今のworld AABBの和をinfluenceDistanceだけ拡張する。削除も前boundsを使い、teleportの両端とその間を保守的に含む。

呼び出し側はdistanceをSSGI最大ray距離＋thickness以上に設定する。既定8.3は最大ray8、thickness .15と余裕 .15。shaderは現在と空間filter近傍のworld点を4個以下のregionで検査する。region内は現在の空間GIをRGBそのまま、age1で採用し、無関係の領域は再投影できる。32個のscalar `ssgiR0..31` が四つのmin／max Float4を表し、各w=1が有効、w=0が未使用。`ssgiReuse` とともに既存のHistory clock metadataに明示し、uniform変更による意図しない全体appearance resetを避ける。float vectorをscalar clockと偽装しない。

cold／4物体超の変更は`frame.Reset=true`。影は直接光のdonorを遠方でも変えるため、変更した物体が前または今shadow casterなら距離限定をせず全体resetする。Light／Emission／材質／shadow値の変更は既存renderer appearance検査と呼び出し側のglobal revisionで全体拒否する。生成削除ではrendererのinstance集合の検査がさらに全体拒否する場合がある。これは安全側のfallback。

`Prepare`だけでは前状態を変更しない。`frame.Uniforms`をuploadし、`frame.Reset`をtemporal Prepareのresetへ渡し、完了したGPU処理の後だけ両metadataをCommitする。失敗、古いreceipt、二重Commitは前成功状態を進めない。保存にはGPU pixelを含めずcold開始する。

## 範囲

rigid Motionを提供するAPIと、変更の影響領域を保守的に拒否するHost例。動き続ける影casterやLightを無条件に時間混合しない。動く物体自身もreactive領域内では現在frameへ戻る。個々のrayに依存する正確なdonor追跡、変形／skin Motion、回転normalの前座標変換、offscreen Probe混合、Hi-Zは拡張項目。world normalが大きく変わると現在のnormal検査で拒否する。写実品質、全frame60FPS、OS物理マウスの認証は含めない。

生成は固定SDKの`new-ssgi-motion-game.ps1 -Name SurfaceGame -OutputDirectory <new>`、Buildは通常`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`。Windows GでGI、Tで蓄積、右drag＋WASD／QEで移動する。WebはSSGI／蓄積ボタンと同じCamera操作。試遊入口は`eng/play-ssgi-motion.ps1`。
