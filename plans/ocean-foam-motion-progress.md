# CPU閉泡の前成功形状Motion

2026-10-11。[公開C#・保存・容量契約](../spec/cpu-deformation-motion-v1.md)。[前工程](ocean-foam-cohort-geometry-progress.md)のCPU閉lobe／strandを、完了した前回の実形状から現在の同じ三角形へ対応させる。既存24作者Pass／4Historyへ統合し、任意の重複UVを頂点identityの代用にしない。

## 実装

`ForwardMesh.FixedTopologyMotion`を明示したCPU Meshだけ、`RenderMotionFrame`が位置とindexの私有Snapshotを保持する。前成功SnapshotはownerのFenceと数値guardを通した完了frameでcommitする。候補のCapture／native upload／game clockは成功完了とは扱わない。

公開`TryGetPreviousDeformationWorldVertices`は、ObjectId／SourceEntityId／MotionIdentity、MeshId、Material vertex製品、頂点数、index全bytesと、run／build／asset／epoch／巻戻し／投影モード／明示resetを検査する。同じ頂点indexの旧local位置へ旧Worldを適用し、新しくcaller所有の配列を返す。元入力や返却配列を編集しても保持Snapshotを変更できない。通常のMeshは位置payloadを保持しない。

Vulkanは既存32byte `ForwardVertex`へ別の16byte streamをbinding2／location13で加える。旧World.xyzを**現在の三角形のperspective-correct重み**で補間し、画素で前Cameraへ投影する。頂点ごとに前UVを計算して補間する方式ではない。GBuffer schema4のRGBA32F `deformation` planeと、公開`CpuDeformationMotionAuthoring.Merge`から、既存の海面Motion Computeへ接続する。作者Pass／NumericHistoryの追加は0。

plane.wは`1=前成功対応`、`-1=宣言済み・対応なし`、`0=通常Meshの旧fallback`。cold／reset／topology変更を、誤ったrigid Motionで受理しない。topology変更後に成功した形状は、その次のbaselineになる。Depth／donor／色／NormalによるTemporal拒否は別に維持する。

Tidal Coveは同じ128閉lobe／30閉strandの1Meshを維持する。13,096頂点／76,680indices、既存Geometry payload725,792bytesの形状を増やす工程ではない。対応時の旧World streamは209,536bytes、私有位置とindexのSnapshotは463,872bytes／frame。これらと旧World対応計算は新たな費用であり、通常画像転送とは区別する。

`TIDAL_FOAM_MOTION=Deformation`を既定にし、`Legacy`は旧layout／泡identityのHistory拒否へ戻す明示比較とする。海面格子の前成功GPU頂点Historyは引き続き使う。`ForwardRenderer.InspectCpuDeformationMotion`で宣言数／対応数／upload bytes／拒否理由を読む。従来`InspectRenderMotion`のrigid対応数と混同しない。

## 1080p容量と制作工程

初期の実1080p候補`moving-v1`は、背景Layerにも追加planeを複製して`DEFERRED_MEMORY_BUDGET`でGPU生成前に失敗した。上限を増やさず、独立したLayer Geometry製品を正規APIへ追加した。

- mainは`StandardHalfWithSurfaceUvAndDeformation`を選び、現在旧World plane31.640625MiBを追加する。
- 背景は公開`StandardHalf`を明示し、不要な旧SurfaceUv plane15.8203125MiBを外す。
- 旧構成からの論理増分は15.8203125MiB。Deferred256MiBを維持し、実native alignmentとGPU資源の最終実測は別に確認する。

Layerの`DefaultGeometry`／`GeometryPrograms`は、主default／namedと同じShader IR・named keyを持ち、Layer自身の照明Layoutに一致する。制作Cook、GPU生成、Pass／Resource表、生成Identity、Console保存、Lighting Reloadへ同じ製品を接続した。旧4引数ctorのnull/nullは従来の主Geometry共有を維持する。新宣言はDeferred schema5／ColorPlan schema29で保存し、旧null Layerのschemaとbyte経路を変えない。[接続監査](../artifacts/ocean-foam-motion/layer-geometry-audit.md)。

次の実候補`moving-v2`は新2layoutの製品と後続Shaderが開発用メモリcache32製品を超え、`AUTHORING_COOK_CACHE_CAPACITY`でGPU生成前に失敗した。原本を保持する。公開`RenderAuthoringComposer.ReleaseCookCache()`を既存`ShaderDevelopmentCooker.BeginJob`へ接続し、ゲームのDeferred制作後に一度だけ明示して重複cacheを解放する。返却済みowned製品／Graph／累積Cook診断／検証済みCompiler／GPU／disk cacheを保持する。cache32製品／64MiBを広げず、容量超過を黙って無視しない。

24作者Pass／4History、Native32／nodes4096／Shader resources8、owned Geometry9製品／768ファイル、既存の圧縮・展開・各製品容量を維持する。新APIを追加しても全owned8MiBや全Shader IRが認証されたことにはしない。

`moving-v3`もGPU生成前の容量検査で失敗した。主／背景のLightingへ同じ2048 Shadow mapを各1回見積もる一方、実GPUはnamed Materialが使う同Shadow ownerを借用していた。最終ではownerのpreflightだけを実borrow条件（ID／Scene／layout／content／Map数、named ShaderのShadowResources）へ合わせ、借用mapを減算し、実Material ownerの全Mapを一度加算する。各Lightingのmetadata／Cube／Lightと、後段の実専有容量拒否は残す。同IDだけでは共有しない。公開`LogicalBytes`はMaterial owner不明の保守的見積りを維持する。Sceneの見積りは282,468,048→265,690,624bytes（253.382324MiB）、256MiBへの余裕2,744,832bytes。native alignmentを含む実確保量とは別。

独立レビューで、既存Deferred ownerのpublic `DrawGBuffer`が未準備のCPU candidateへ前回streamを流用できる入口も修正した。独立drawは`CPU_DEFORMATION_PIPELINE_MOTION_REQUIRED`で拒否し、内部Deferred経路を保持する。Layerのみdeformationの宣言は具体的に拒否、Layer attachment数も実Deviceで検査する。

## 製品と限定確認

最終Engineは[build-v6 receipt](../artifacts/ocean-foam-motion/build-v6/receipt.json)、runtimeは同directoryの`runtime`。受理済みRendering105／Vulkan234のSource closureへ2新helperを加え、計341C#から今回25入力を変更して2assemblyをBuild。最終Rendering3.96秒／Vulkan7.57秒、警告0／error0。Core／Live／hostなど他21runtimeファイルを再利用した。前工程の固定Mesh再利用は受理済みVulkan閉包から継承する。v5はRendering23.99秒／Vulkan7.26秒の中間製品。Build時間にゲームCompile、Cook、初期化や前回のBuildを合算しない。原本は専用artifactへ保持する。

| 限定確認 | 製品 | 状態と範囲 |
|---|---|---|
| [focused-v1](../artifacts/ocean-foam-motion/focused-v1/report.json) | v3 | 実公開C#の49確認passed。重複UVのtriangle、旧World、入力／返却配列隔離、各不連続、v4保存・partial／half拒否、旧schema／ABI／実Shader sourceとreflection保持。GPU実行・owner commitの証明ではない |
| [gpu-v2](../artifacts/ocean-foam-motion/gpu-v2/report.json) | v3 | 97×65の54確認passed。変形＋Camera移動の内部barycentric／旧World／投影Motion、cold／topology／reset、NaN失敗時の前成功baseline・native資源・MRT保持、owned restore cold、全owner回収 |
| [gpu-v3](../artifacts/ocean-foam-motion/gpu-v3/report.json) | v4 | 同小GPUの55確認passed。異Layout Layerのowned保存復元を追加。owned68,499bytesはこの小fixtureの値で、実Scene容量へ読み替えない |
| [gpu-v4](../artifacts/ocean-foam-motion/gpu-v4/report.json) | v5 | 57確認passed。ReleaseCookCache後の製品保持、Layer資源表を追加。旧製品の件数を合算しない |
| [gpu-v5](../artifacts/ocean-foam-motion/gpu-v5/report.json) | 最終v6 | 59確認passed。上記にpublic独立DrawGBufferの拒否と旧owner状態保持を追加。新owned68,499bytesのcold復元、全回収。CPU49の4機能Sourceは最終と同hash、Catalogのみ後発として区別する |

成功済み旧suiteは再実行・合算せず、今回変わる接続と失敗保全へ絞った。小GPUは一般triangleの対応確認であり、13,096頂点の泡Sceneの時間・画質・長期安定性の確認とは区別する。

## 実表示と費用

最終`stage-v3`の16C#／v6 runtime／`moving-v4`は1080p producer、共有1440×810 scaledの600Present、Camera599変更、通常画像readback／CPU画像転送0、24Pass／4History世代1、全GPU／共有handle／context回収を確認した。[completion](../artifacts/ocean-foam-motion/completion.json)／[実GIF](../artifacts/ocean-foam-motion/recording/foam-motion.gif)。最終game Source hashは`ba3ce91ca4c28e6866b7e323228fb540f00ca10aea4168670c27e18c1567e532`。frozen341Engine入力・25製品と16game入力を照合し、今回変更Sourceの実行後差分0。広い膜、白波の粗い輪郭、雲の筋状edgeは残り、画質全体の受理ではない。

ゲームCompile1.638秒、新Cook／compiler starts0、disk cache35製品、初回Present57.069秒、renderer準備48.461秒。[短期Profile](../artifacts/ocean-foam-motion/performance-final.json)はwarmup30／Captureを除く522件で、GPU stage中央値25.022928ms／p95 26.425856ms、Draw wall30.45185ms／p95 35.0674ms。tracked allocation884,440,048bytesで前工程866,013,856から18,426,192bytes増。論理planeの正味15.82MiBとalignment／stream等を含むnative増分17.57MiBは区別する。前工程は別製品の1run、Capture近傍・実行順の影響が残り、速度改善や安定60の認証に使わない。GPU stageは共有copy／Presentを含まない。実Sceneの全frame対応Mesh数は旧Live hostが出力しないため、小GPUの新Inspect／対応確認へ区別し、未記録の件数を推測して記載しない。

## 残る範囲

初回対応はWindows CoreCLR／Vulkan Deferred、完了したGPU1 owner、opt-in Meshごと1instance、固定した頂点identityとindexを持つCPU Mesh。複数instance、GPU生成opt-in stream、GPU2予定frameは具体的に拒否する。前成功Camera／形状はRuntime cacheであり、saved pipelineへcheckpointしない。新owner／Reload／再起動はcoldから始め、Scene／Mesh／opt-inはcallerが供給する。

退役Meshの旧位置streamはowner終端まで保持し、128Meshに有界。成功Fence後の早期回収と、CPU snapshot／対応／頂点uploadの割当削減は残る。候補準備で旧成功資源を捨てない。

次は**動く実波面との部分水没**。同じ変形surfaceとの交差、沈む泡のcoverage／光路、水面裏側・deformed exitを扱う。現在の固定indexed lobe／strandには独立した気泡birth ID、流体の破裂、実接触solverはない。広い膜と細い孔縁のGeometry品質、残るCPU生成／hash／upload費用、重いWater Signal／Color、Drawのばらつきも残る。

参照映像の泡品質、B2／B3全体、B4～B6、完全owned8MiB、全root Build、SDK／NativeAOT／他Target、全時刻・長期60FPSの認証は今回の完成判断に含めない。
