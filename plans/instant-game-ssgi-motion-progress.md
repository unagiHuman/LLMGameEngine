# SSGI rigid Motion／局所reactive の進捗

2026-10-23。rigid Motionによる前成功frameへの再投影、4領域以下の保守的な局所reactive、整数のhalf代表pixel、Webのsemantic instance接続を実装し、固定SDK-v6で受入完了。SG5のうちrigid／LOD連携と、そのSDK／3Runtime受入の範囲。変形や画面外GIの完成とは区別する。

## 固定SDKと再現

- SDK-v6 manifest：`8f77552fffc1c478039a80d3832e51cde2b913e595a812672a2712908c57f1e6`。
- 33 profile／1025 payload／参照2325 file。新規`new-ssgi-motion-game.ps1`、9 C# source／7 engine DLL。
- Source-free SDK：`artifacts/instant-game-ssgi-motion-20261023/consumer-v3/consumer-runtime-ws7-31d0b07b/S`。同じ親の`G/{CoreCLR,NativeAOT,Wasm}`と`B/...`を保持。
- 検証記録は`consumer-v3/report.json`。実行pathは`eng/sdk-consumer-report.ps1`の`Read-SdkConsumerReport`で移動後の`runtime-report.json`を読む。旧Temp pathへ戻さない。
- 参照Sourceは`artifacts/instant-game-ssgi-motion-20261023/accepted-source-audit`。Build入力ではない。
- 試遊：`pwsh -File eng/play-ssgi-motion.ps1`（Wasm／8813）。`-Runtime CoreCLR`／`NativeAOT`も対応。右drag＋WASD／QE、G／TまたはSSGI／蓄積ボタン。

SDKだけからの再生成は`new-ssgi-motion-game.ps1 -Name SurfaceGame -OutputDirectory <new-path>`。通常の`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`を使い、Wasmへ固定Emsdk3.1.56を渡す。[公開契約](../spec/scene-ssgi-motion-v1.md)を参照。

## 実装した動作

`ScreenGlobalIlluminationOptions.Motion`／`ResolveTemporalMotion`は、rendererの前成功World／Camera／Mesh hash／incarnationで得た前UV・device depthを使う。depth／world normal／exact ID／clamp／ageは従来と同じ。half LinearColor＋packed Surfaceの2History、4 retained信号を維持する。

`ScreenGlobalIlluminationReactiveState.Prepare`は前と現在のworld boundsをray距離で拡張し、変わった非shadow casterの影響範囲だけを現在frameの空間GIへ戻す。4個超の変更、cold、変更したshadow casterは全体reset。Light／Emission／材質／shadow値は既存appearance検査とglobal revisionでも全体拒否する。動く影の影響をray距離だけで限定しない。Prepareは副作用を持たず、GPU完了後だけmetadataをCommitする。

半解像度の中心はfull pixelの境界に重なることがあるため、`min(2*p+1,fullExtent-1)`を明示してTrace／Guide／Motion／reactiveを一致させた。奇数extentの前UV→half cellもfull寸法に基づく。旧Motion=false graphは維持する。

`RenderWebScene(frame,plan)`／`Update(frame)`は既存の検証済みBindingを受け渡す。Cookの静的publication Bindingと実行中のBindingを分離し、incarnationもliveから引き継ぐ。Web packet11がMotion＋opaque固定topology crossfadeを宣言する。旧10にMotionを追加して緩めない。LOD遷移中と前成功が遷移中だった物体はMotionを拒否し、他のinstanceは照合できる。Webはprivateな二重描画listへ展開する前のsemantic frameをMotion／temporalへ渡す。変形layout／generated geometry／layer／透明とのcrossfade拒否は維持する。

## 配布／CPU

Sourceなし・Runtimeごとの独立3空NuGet／CLI cacheと空EM_CACHEから生成・Build・実行した。各151条件＝Host31＋Scene120。Compile9、engine ProjectReference0、engine DLL7、SDK local feedのみを確認した。Host JSON／40-byte保存／8192-byte PCMは3形式で同byte。122-byte LOD保存も維持。WASMとCoreCLRのScene数値差は0。

SceneのBuilder owner GUIDはRuntimeごとに異なる。元JSONとhashを保持・検査したうえで、owner GUIDだけを全単射で対応付け、generation suffixは厳密一致で比較する。Scene JSONの全byte一致とは呼ばない。

既存303 templateとsingle-frame／静止temporalの全preset payloadは同byte。single-frame graph `c0fe429bc2fcc1991ee3048a8c753779567650ef61d4b9e57eaca83a75d8a38d`、静止temporal graph `ba7f50835f4be7b80e7c55bd2530acaeec268c49f1e0b81e64dca57ec0399d87`を維持。13 engine sourceの最終snapshot一致を再照合した。既存Color141、Motion準備39、strict packet4も確認。CPU変形13は既存モックの`host.options`不足だけを診断コピーで補って確認し、元の失敗とコピーを保持した。

## 両Windowsの実GPU

CoreCLR／NativeAOTとも1920×1080、180 Present。近遠／右mouseのInputActionMap sample／W移動16 frame／LODの0・25・50・75・100%、復元／反転・拒否を確認。Camera数52／45。通常画像転送0、renderer338/338・presenter23/23・handle9/9を全回収した。

- GI10条件と時間品質9条件。16-phase平均への二乗誤差比は両方約.197256、時間blend CPU誤差7.450581e-9。
- Motion／reactive11条件。受理10,058 pixelすべてが移動したdonorを参照し、RGB／ageのCPU最大誤差3.7252903e-9。
- nearest境界だけ±1/64 half texel内の同一donor RGBベクトルとage候補を比較する。境界候補1,206 pixelを含め、pixelの検証除外なし。配布Planへ入れない別のMotion出力診断では座標誤差最大.004486084 half texelを実測した。
- 局所拒否236,705 pixel、影響外再利用60,488、違反0。安定後の再蓄積、同ID／新incarnation、5段階crossfadeの物体別拒否、失敗時のMotion／History保持を確認。
- LODの共通Depth 11,692 pixel、mask不一致0・ID穴0を維持。

29 PNG組中28組は同byte。戻りCamera補間途中の`gpu-rejected.png`だけ2,298 pixel／最大8階調差があり、原本と`pixel-comparison.json`を保持した。この名前は既存hostの撮影名で、本試験でのGPU拒否imageを意味しない。実際のLight拒否画像`lights-rejected`などは一致している。

## 実Chrome／入力

差し替えなしの固定SDK-v6 WASMを実Chrome headless／Intel gen-12lp、fallback falseで確認。74＋Scene120条件。実render extent976×464、奇数65×33→33×17 History。近遠／mouse／LOD／GI／時間蓄積、拒否保持、最後のGPU0／audio closedを確認した。標準hostの二世代Reload用256MiB予算を上げず、従来のextent選択を維持している。

動体の受理／移動donor各1,818 pixel、RGB／age oracle最大2.4835268702672053e-9。局所拒否47,895、影響外再利用15,126、違反0。静止時間品質の二乗誤差比.19390338、小Camera移動の受理61,923 pixel。

独立profileでChrome DevTools Inputによるbrowser-generated isTrusted入力11条件を確認。DOM dispatchEventなし。右drag＋WASD、近遠、S後退の境界でweight .171875、slow demoの0／25／50／75／100%の異なる実画素、GI／蓄積切替、通常loop復帰、終了GPU0／audio closedを確認。keys2／pointers2。OS物理deviceの確認ではない。近景・遠景・mouseの実PNGも目視した。

## 費用／保持

Windowsの180行からwarmup10を除いた170標本で、宣言済みGPU段階合計のmedian／p95はCore7.6200／14.285152ms、Native8.222464／17.027136ms。最大15.872512／51.201312ms、CPU draw wallのmedian7.476／7.577ms。論理allocation447,389,600 byte。

Chromeはwarmup4／12標本、GPU段階合計median25.100288／p95 26.607616ms。通常論理130,403,512 byte、計測時130,469,048 byte（診断buffer65,536 byte）。通常pixel readback0。device／解像度／測定範囲が異なり、同条件のGI無効baselineやOS compositorを含む全frame測定ではない。60FPS認証とは呼ばない。

初期のuniform部分更新、診断のcaster固定数、half境界の参照ずれ、JS診断uniform重複、Web private描画instanceのMotion混入を修正し、失敗の原本・記録を保持した。overrideの診断Chromeは最終受入へ流用せず、SDK-v6の3空cacheと実ブラウザーで再実行した。Tempは並行Window参照の終了後に再処理し、成功したS／G／Bをworkspaceへ保持してcacheを削除した。

専用中間物／Tempの論理15,413,324,595 byteを整理。最終SDK・game source・3製品・Source audit・画像・品質／失敗記録を保持し、他の試遊8807／8809／8811と共有工具は変更しない。logical削除量はcopy後のTemp削除も含み、実ディスク節約量ではない。

## 残る範囲

動く領域は保守的に現在frameへ戻す。per-ray donor依存のreactive、変形／skinと回転normalの前座標変換、画面外Probe補完、Hi-Z／費用調整、Cornell／薄面評価拡充、全frame60FPSと写実品質、49カテゴリは継続する。影caster／Lightを局所化して時間混合したとは主張しない。
