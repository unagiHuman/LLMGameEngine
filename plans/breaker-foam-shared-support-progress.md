# 泡body・孔縁・水膜の共通支持

2026-10-14。[制作契約](../spec/breaker-foam-shared-support-v1.md)。前工程は[小泡の接触網と不均等な消散](breaker-foam-contact-net-progress.md)。泡の閉Geometry、輸送孔縁、浅いFilmの支持が別々に見えることに対し、既存current MaterialCoastと公開optical Signalを接続する。参考品質の画質工程を継続する。

## 実装範囲

`BreakerFoamAuthoring`へ既存Coast compositionを明示で渡す。保存された実水接触chartから算出したown／peer RESTでcurrent Coastを読み、`S(q,.015,.14)`を各Wash Lifeへ一度だけ適用する。Motionも同helperを使い、LinkLifeは補正済みLifeのminと既存LinkKeepで決める。出生witness、mode、実水面anchor、v9のShape、固定topologyを保持する。

Signalは既存transported raw qを同じC1支持へ渡し、既存fine孔のoldDetailと同frame coarse Wへ一度接続する。ColorはSignalが公開したraw foam coverageを浅いFilmの支持に使う。従来の独立packet pathをこの経路だけ外し、密な泡にはwet seat、浅い孔には低い光学wet residueを残す。最終の独立合成`f+(1-f)*film`を保つ。Colorに新しいmaterial readerを足さない。

Coast cellは.50×.4375mで、数cmのcap／neckや孔を表すには粗い。GeometryのREST queryとSignalのactual-world queryもFold領域では同座標ではない。本工程は接触・残留envelopeと表示支持の共有であり、厳密な細孔の形状一致、gas volume、物理unionや質量保存ではない。

## 候補と保存

- v1はtuple名`Rest`がC#予約名であるためCS8126でCompile失敗。Present0。凍結入力と失敗原本を保持した。
- v2は`RestPosition`へ修正しCompile成功。旧固定clock許容`.0001秒`を持つ短clock候補として実行記録を保存する。
- v3はclock guardを`abs(clock-time)<=max(.0001,abs(time)*4.76837158e-7)`へ修正した。長いfloat32 clockの補間丸めを許容するための相対幅で、全clockの実GPU認証ではない。他のShape・表示式はv2と同じ。

27作者Pass／6History、464shell／33,408頂点／194,880indicesを保持する。新StorageBuffer／image／Pass／History0、今回Engine Build0。23runtime製品は`artifacts/shoreline-quality-20261012/build-vulkan-v7/products`の同hashを再利用する。全root、SDK、他TargetのBuildや既存全suiteを反復していない。

## 実結果

最終は[candidate v3](../artifacts/shoreline-quality-20261012/candidate-foam-shared-support-v3/receipt.json)、同Source `2ed12a0f…f06ed71`。20C#／23凍結入力と23runtime製品を照合し、Rootの作者入力も同byte。前成功v9は`checkpoint-foam-contact-net-v9.json`へ保存した。[completion](../artifacts/shoreline-quality-20261012/foam-shared-support-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)に入力・使用製品・原本への参照・未達点を保存した。

[近景の実GIF](../artifacts/shoreline-quality-20261012/foam-shared-support-v3-breaker/recording/shoreline.gif)／[空・海岸を含む全景の実GIF](../artifacts/shoreline-quality-20261012/foam-shared-support-v3-scene/recording/shoreline.gif)。両方288Present、6Historyすべて288completed。1080p producer／1440×810共有、通常画像readback／CPU画像転送0、共有handleとGPU資源全回収。各49枚の必要時Captureと作者clock約7.2秒のpreviewであり、scanout FPSの測定ではない。

| 最終Shader | nodes | Native | resources |
| --- | ---: | ---: | ---: |
| breaker Geometry | 3027 | 25 | 5 |
| breaker Motion | 858 | 22 | 6 |
| optical Signal | 3201 | 32 | 8 |
| water Color | 1447 | 32 | 8 |

新Geometry／Motionはv3でCook、Signal／Colorは表示式が同じv2製品を再利用し、最終fresh Component InspectのIR hash・bindingを照合した。v2近景とv3近景は短clockの49実PNGすべてbyte一致。これはclock修正前後の限定表示比較で、86400秒までのclock認証、厳密な復元History A/B、LLM課題の成功率ではない。

近景State Captureは16water hit／ground0、chart有限・範囲内。既存Coastは全値有限、max coverage.841686／wetness.994947。これには既存surfと着水sourceが混在し、Field密度を閉泡形状一致や画質成功へ数えない。

[限定Motion GPU](../artifacts/shoreline-quality-20261012/foam-shared-support-v3-motion/motion-evidence.json)は同Source204Present、6History204completed、通常転送0・全回収。現在World／前成功World各534,528bytes有限、Wash tag3が28,728record、対応有効27,792／無効936。現在Wash XZは[-7.8173,1.7593]×[-.13661,.90666]で宣言Bounds内。slot5は72枠中64活動neck、実fan中心chord.16339〜.39926m。これは一つのcompleted frameの記録で、Y Boundsの独立照合、全clock／Pause／長jump／first birth、全地下capのMotion inactive、solid unionの独立実証ではない。

Live Compileは近景1.600／全景1.610／Motion1.581秒。最終初回Presentは133.180／27.219／24.352秒、authoring66.424／13.355／13.080秒、renderer55.473／4.027／2.719秒。途中v2は240.620秒で、初回の新Cook／GPU準備が重かった。新製品とcache hitが混在するため、この数字を公平な高速化比較へ使わない。producer peakは892,181,200／891,656,928／892,191,440bytes。必要時診断staging込みのnative peakで、作者ownerの論理予算とは別。NoProfileでGPU速度・安定60FPSは未認証。

**共通density envelopeの接続を実装として受理する。画質の変化は局所的で、灰色膜や泡の分離が解消したとは受理しない。** 近景204／228では前景Filmの反射が小さく変化し、246／258の小群・残片への縮小は維持した。全景では砂側の強い白反射が一部弱まるが、白patch周辺の青紫の斑状境界も残る。広い灰色膜、角張った泡片、暗い斑点列、狭い白帯の反復、自然なwet seatと参考品質は未達。数枚の静止画から滑らかなanimationを認定しない。

## 次工程の具体化

粗いq gateを強める調整だけで仕上げない。次は現在の閉泡Geometry／同Stateと対応する局所footprintを、光学consumerと同座標へ公開する。fine支持は現在の水面ができた後のPassで評価し、Coast→waterの既存遅延を保つ。既存水のX／Z／W契約やSignalの8resourcesを保つため、同gridの合成Fieldへの差替えと公開Buffer／vertex-fieldの接続を検討する。単に新samplerを9個目へ足したり、細孔を粗いCoast密度で埋めたりしない。

局所支持は孔の空間・水膜・閉泡の接点を結び、密部のmm〜cm気泡面と疎な孔縁を同じ支持で制作する。descriptor／tile等で評価範囲を限定し、全画素×全shellの無制限評価を避ける。新Fieldの必要容量・同期・対象owner・有限値・世代・実画像を明示し、旧版を保持できる候補交換として実装する。本段落は次工程の計画で、今回の実装済みへ含めない。

## 操作可能なデモ

`run.ps1 -Name <fresh-name> -Stage candidate-foam-shared-support-v3 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep .016666668 -PipelineCacheDirectory .cache/shoreline-quality-driver-v1`で起動する。WASD移動、右マウス視点、Q/E上下、Shift加速、Fで作者cameraへ戻す。最終操作デモは`demo-foam-shared-support-v3`。working Sourceのpathが異なるためSHAが凍結版と異なる場合も、23入力のbyteと製品hashを照合する。

最終操作デモの初期10Presentと通常転送0、23working入力byte一致、Compile／Reload Source一致を確認した。working Sourceは`39adf794…9a34e6e0`、初回Present36.217秒。これは起動時の確認で、稼働中デモの最終回収やFPS認証ではない。閉鎖は本デモ出力の`close.request`で行う。前回`demo-foam-contact-net-v9`だけを閉じ、別作業のアプリを停止していない。

次の画質工程は、同座標の局所支持と閉泡footprintの一致、孔縁から密な気泡面への接続である。角張った小片、狭い白帯の反復、灰色斑点、自然な連続破断、広い持続Wash、sprayと参考品質は未達として維持する。沿岸部品化と画像自動修正へは画質受理後に進む。

## 次工程への参照

2026-10-14の[現在閉泡の局所footprint](breaker-foam-footprint-progress.md)で実Worldの三角形Atlasと光学支持を制作した。新工程のSource・製品・追加容量・実画像はその進捗を読む。本工程の粗q／短clockの確認を新工程の細孔や画質認証へ付け替えない。
