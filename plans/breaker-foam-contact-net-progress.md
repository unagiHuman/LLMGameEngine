# 小泡の接触網と不均等な消散

次工程の実装：[泡body・孔縁・水膜の共通支持](breaker-foam-shared-support-progress.md)。粗いenvelopeの接続までを受理し、画質の未達を継続して記録する。

2026-10-14。[制作契約](../spec/breaker-foam-contact-net-v1.md)。前工程は[小泡と着水Wash](breaker-foam-network-wash-progress.md)。粒の団子、群間の空白、薄膜と密な帯に見える不自然さを対象に、同じ実水面へ接続する閉Geometryを制作する。参考品質は未達。

## 制作中の比較と失敗

- v1はcapを不等断面と回転へ変え、群間の実接触chartを9siteへ補間した。近景288Presentは成功したが、一次元の数珠列へなったため画質不受理。
- v2はC#変数`spread`の重複でCompile失敗。元の失敗製品を保存し、変数名を修正した。
- v3は横の揺らぎとspread1.55を追加した。近景288Presentは成功したが、平たいflakeとpillowが残り、二次元接触網には見えないため画質不受理。
- v4は固定peer graphによる輪・枝と、実peer水面への低いneckを追加した。全inlineのCookは同Sourceの初回／retryとも既定60秒でtimeout。Present0であり、画質成功へ数えない。
- v5は検査とNative関数を分離しCookを通したが、初回GPU DrawでDeviceLost。v6もNativeだけの関数分離で同じ失敗。両方Present0。terminal teardownでnative objectsの破棄は記録されたが、poisoned Deviceのcompleted Fenceを成功した通常回収へ数えない。DeviceLost原因の確定やGPU時間の測定は行っていない。
- v7は動的検査とNativeをinlineへ戻し、既定値の検査済み定数だけ`ReuseComputeConstantProofs`で再利用。近景288＋全景288Presentが成功した。同じpeer入力・bindingで描画成功したため、関数分離は失敗と相関したが単独の原因認定ではない。

各候補の凍結入力は `artifacts/shoreline-quality-20261012/candidate-foam-contact-net-v*/receipt.json`、実行の原本は対応する `foam-contact-net-v*-breaker/live.json`。旧受理v3保存点は `checkpoint-foam-network-wash-v3.json` に保持し、失敗候補で上書きしていない。今回Engine Build0、23runtime製品は既存`build-vulkan-v7/products`を同hashで再利用している。

## v7で実際に見えた範囲

[近景の実GIF](../artifacts/shoreline-quality-20261012/foam-contact-net-v7-breaker/recording/shoreline.gif)／[全景の実GIF](../artifacts/shoreline-quality-20261012/foam-contact-net-v7-scene/recording/shoreline.gif)。Source `24e09950…25c9ab56`、近景／全景とも通常画像readbackとCPU画像転送0、6Historyすべて288completed、共有handleとGPU資源全回収。producerは1080p、共有表示は1440×810。GIFは実Capture49枚と作者clock約7.2秒のpreviewで、scanout FPS測定ではない。

近景の新Geometryは3123nodes／21Native／4resources、Motion1021／18／5。Signal3183／32／8はv1製品を再利用した。初回Presentは近景143.679秒（authoring89.827秒／renderer42.540秒）、全景23.336秒（Cook hitを含む）。条件が異なるため初期化高速化の比較にしない。NoProfileでGPU速度・60FPSは未認証。

実204では左側と中央に、開孔を囲む低い輪と横枝が見える。一次元の数珠列から局所的に改善した。一方228には厚い楕円／短枕が狭い沿岸帯へ並び、246／258には灰色の角ばった残片が現れる。太いcapと細いneckの寸法差、浅い奥行き幅、同程度のpad反復、既存Filmと閉Geometryの分離が残る。接続の成立だけを完成や自然破断の認定にしない。

## 薄片の不採用と最終v9

v8は同group／neighborのStateを共有式で一度読むようにし、各siteのParameter・Lifeと4endpoint witnessを保持した。BodyWashのState loadは各Graph24→12、Motionは1021→790nodes。Wash限定でcap寸法をLength.90／Width.84／Height.80、肩のheight mixを.42/.38/.20へ変更。座面は`.003+1.10H`と対応するduで実anchor上へ置き、消散中のburialとpeer neckのY沈下を撤去した。Keepを使い切ったcapは最後に地下へ退役し、peer端fanは終末に2mm→.3mmへ縮小する。活動中crest、child、光学水Normal、Coast source、Film opacity、27Pass／6Historyと固定Meshは保持した。

v8の近景288＋全景288Presentは成功、通常転送0・全回収。Geometry2959／21／4、Motion790／18／5。Source `f6006b82…72ec3f08`。ただし実204／228で厚いpadが角張った薄白片へ回帰し、総合画質は不採用。258のV字／棒状grey neckは減ったが、暗い角張った小斑点が残る。数値実行成功と共有化の有効性を、画質成功へ付け替えない。

v9はHeight amplitudeを1.0へ戻し、肩のheight mixを.62/.27/.11と対応する微分へ修正した。Length.90／Width.84、共有Context、浮く座面、Keep退役、peerの末端縮小は保持する。実228ではv8よりcapの厚みが戻り、v7の大きな丸padへの全面回帰はなかった。

最終は [candidate-foam-contact-net-v9](../artifacts/shoreline-quality-20261012/candidate-foam-contact-net-v9/receipt.json)。[近景の実GIF](../artifacts/shoreline-quality-20261012/foam-contact-net-v9-breaker/recording/shoreline.gif)／[空と海岸を含む全景の実GIF](../artifacts/shoreline-quality-20261012/foam-contact-net-v9-scene/recording/shoreline.gif)。同Source `c4262063…9e9240e6`、20C#／23凍結入力、23runtime同hash再利用、今回Engine Build0。入力／製品・途中失敗・診断は [completion](../artifacts/shoreline-quality-20261012/foam-contact-net-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json) に保存した。

- 近景288＋全景288Present、6Historyは両方すべて288completed。1080p producer／1440×810共有、通常画像readbackとCPU画像転送0、共有handleとGPU資源全回収。49枚ずつの実Captureは作者clock約7.2秒のpreviewであり、scanout FPS認証ではない。
- 新Geometry2959nodes／21Native／4resources。Motion790／18／5はv8同byte製品、Signal3183／32／8はv1同byte製品を再利用。Context共有により各GraphのBodyWash load24→12、Geometry全raw load48→36、Motion31→19。Geometryの形状変更もあるため3123→2959全量を共有化だけへ帰属しない。
- Live Compile近景2.490／全景1.614秒、初回Present74.714／26.218秒。producer peakは892,181,072／891,656,800bytes。新Cookとhitが混在するため、初期化／GPUの公平な速度比較ではない。NoProfileでGPU高速化・安定60FPSは未認証。
- 近景の必要時State Captureは16water hit、ground0／miss0、chart有限・範囲内。Coast fieldは全値有限、max coverage.841686／wetness.994947。既存surfと着水出生を両方含むので、Field密度を本接触網の画質達成へ読み替えない。
- 同Sourceの [限定GPU Motion](../artifacts/shoreline-quality-20261012/foam-contact-net-v9-motion/motion-evidence.json) は204Present、World／Previous各534,528bytes有限、6History204completed、通常転送0・全回収。Wash tag3は28,728record、前成功Motion有効27,792／無効936。現在Wash XZは[-7.8173,1.7594]×[-.1367,.9067]で宣言Bounds内。Yは生成Scene Boundsとの独立照合をしていない。
- その実frameのslot5は72枠中64活動／8inactive。端fan中心の実chordは.16339〜.39927m。これは現在GPU頂点からの限定観察で、solid union、物理衝突、全時刻の連続接触や初回切替拒否の独立実証ではない。cap0〜4のKeep退役後もWorld tagはownLifeに従うため、全地下頂点Motionまでinactiveとは認定しない。

**低い接触輪・横枝が実画面で見えることと、網→不均等な小群→小残片の段階があることだけを局所受理する。** 実204は開孔を囲むneck、228は残るbody、246／258は小さくなった残片を示す。一方、角ばった薄片、灰色小斑点、狭い列の反復、既存Filmとの分離は残る。4枚の静止画から動きの滑らかさを認定せず、自然な連続破断・広い持続白帯・参考品質を受理範囲へ含めない。

次は個別capの係数調整を重ねる前に、共通の接触密度場を泡body・孔縁・水膜へ接続し、現在別々に見える表現を統合する。密な部分はmm〜cm気泡の面・内部散乱、疎な部分は細い孔縁Geometryとして同じ支持を使う制作が必要。これは次工程の設計課題で、今回実装済みには数えない。沿岸部品化と画像自動修正の前に画質工程を継続する。真のtopology破断、spray、移動mesh連続sweep、泡体積の衝突／保存、他Target・SDK全rootと安定60FPSは未完。

## 操作可能なデモ

最終候補は `run.ps1 -Name <fresh-name> -Stage candidate-foam-contact-net-v9 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep .016666668 -PipelineCacheDirectory .cache/shoreline-quality-driver-v1` で起動する。WASD移動、右マウス視点、Q/E上下、Shift加速、Fで作者cameraへ戻す。Escは視点捕捉の解除／終了。凍結Sourceと別のworking sourceへbyteコピーして起動し、絶対pathを含むCompile SHAは凍結runと別物として照合する。

`demo-foam-contact-net-v9` を起動し、初期公表10Present／failure null／FreeCamera有効を確認した。working入力23fileは最終凍結Sourceとbyte一致、Compileと受理reloadのSHAはともに `c74699b2…10d7c4c9`。凍結runのSHAへ読み替えない。Live JSONは毎frame更新されないので、公表10を現在のframe総数やFPSへ読み替えない。閉鎖した検査runの全回収と、動作中demoの資源保持は別の状態として扱う。
