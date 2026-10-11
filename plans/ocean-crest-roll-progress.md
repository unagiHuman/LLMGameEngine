# 沿岸波頭の厚み・内側への巻き込み

2026-10-11。[制作仕様](../spec/ocean-crest-roll-v1.md)に従い、Continuousの薄い面／縦筋を対象にする。変更は対象ゲームのCoastalRecipe／Pipeline／Scene／Moduleに限定し、受理済みEngine／Live19製品を再利用する。

YとZを同bellで押し出す初回変形から、異なる中心／幅のC2肩・lipへ変更した。最大Y+.24m／Z+.88m、既存支持と全積微分、Bounds／Shadow fitを接続する。fresh泡のporeも同SurfaceUv/restから読んでfold後worldXZの圧縮投影を避ける。3Yの泡照明・同Sun／Sky／geometry Shadow、露出、旧Off／Curved／Breaking、Virtual細波とtail clock、24Pass／4Historyを保持する。

最終stage-v1／coastsun-v1は24game入力／16C#・前Continuous-v9から4入力変更、Engine／Live19製品再利用。InspectのゲームCompile1.251秒、実Live側Compile13.790秒、いずれもC#警告0／error0。実Cookは変更したGeometry／Signalの2Shader、compiler起動2／検証済みdisk hit29。新IRはGeometry2100nodes／29Native／4resources、Signal1250／32／7。24作者Pass／4History世代1と既存上限を保持し、再利用Shaderの新規IR認証へ加算しない。

[新4群CPU原本](../artifacts/ocean-crest-roll/cpu-probe/cpu-v1.json)は実抽出FoldのPosition／積微分と独立double式、world-rest有限差分、二profileの支持端・包絡、rank-oneでない断面を1回確認した。小Build4.644秒・C#警告0／error0。Position最大誤差2.67e-7m、接線6.23e-7、有限差分180点で8.87e-5。代表2187点のcross²最小.00480939／水平J最小-.474179で、負の水平Jを3D退化と誤拒否しない。Y+.24m／Z+.88m包絡の1323代表点はf32丸めを含む。[同一要素の継承記録](../artifacts/ocean-crest-roll/cpu-probe/lineage-v1.json)はRest／Parameter／固定Grid等の選択hashだけで、変わったクラス全体の同一性を主張しない。旧7群を再実行・合算していない。radial profileはC2、共通phase／wet／lateral smoothstep支持はC1。一般flat入力と全支持値の非退化を保証せず、q=.18でlift導関数がゼロになる一般flat条件も全域保証から除外する。実FFT／Coast全時刻の認証とは区別する。

実1080p producer／共有1440×810 scaled480Present・Camera479変更、作者clock8秒でpacket一周期を越え、通常image readback／CPU画像転送0、producer／consumer／共有handleの正常回収を確認した。native peak861,410,720bytesは旧Continuous-v9と同量。追加Pass／Buffer／History／textureを導入せず、surface topology／頂点容量を維持する。[実録画](../artifacts/ocean-crest-roll/recording-v1/preview.gif)は80枚の実PNGから10fps／8秒へ構成し、補間生成はない。

[GPU計測原本](../artifacts/ocean-crest-roll/performance-v1.json)はwarm30とCapture frameを除外した375件。producer native stage中央値20.005600ms／p95 20.781760ms、host Draw中央値30.0593ms／p95 43.9466ms。Capture近傍を含み、GPU範囲は共有publication copy／Presentを除く。旧Continuous-v9の19.874176msとの差は約+.131msで、厳密な交互pair／改善の認証ではない。安定60FPSは未達。初回Present407.928秒はCompileとは別の候補準備／Cook／初期化を含み、今回の小CPU probeはGPU準備中に実行した。停止箇所の詳細は未計測で、特定の処理へ原因を断定せず切り分けをBacklogに残す。

最終frame180／216等の実画像では上端の肩と前進したlipが丸くなり、fresh poreのworldXZ圧縮を避けた模様へ変化した。ただし正面の白い面・筋はまだ強く、自然な巻き崩れ／内部の暗い遮蔽・空洞としての見え方には未達。新しい座標政策を全ての縦筋解消やsurface arclength metricへ読み替えない。既存water objectのshadow casterは無効のままで、泡3Yの広い照明は維持し、self shadowを実装済みとはしない。参考動画の画質は未受理。

再現はrepo rootから `& artifacts/ocean-crest-roll/run-candidate.ps1 -Stage stage-v1 -Name <未使用名> -Frames 480 -CaptureEvery 6 -CameraMotion Moving -Profile`。同CoastSun／CoastalDay／Reference、Spectral／Material、SunSky、Balanced雲、Psf Low、Reflection Temporalの[条件原本](../artifacts/ocean-crest-roll/coastsun-v1/run-conditions.json)、[凍結入力](../artifacts/ocean-crest-roll/stage-v1/freeze.json)、[完了記録](../artifacts/ocean-crest-roll/completion.json)を参照する。代表GPU runは1回で閉じ、成功済み旧suite／全root／全Targetを反復していない。

次は同packetに沿う輪郭の不規則な破断と着水／砂浜へ広がる泡。その制作で内部遮蔽と白い面の支持も切り分ける。独立泡体積、内部空洞・水面裏側の光学、surface metric／Geometry細波、一般LOD、owned8MiB／SDK／Native／他Target・参考品質と長期60FPSは残務。
