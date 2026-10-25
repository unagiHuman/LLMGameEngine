# 後方泡の孔・細い橋の制作契約 v1

2026-10-11。現在の `stage-v16 / rear-v1` に対応するゲーム側の実装契約。対象は Tidal Cove の Reference / Continuous / CoastalParametric / Material 泡で、[実行・録画と残務](../plans/ocean-foam-tail-fracture-progress.md)を別記する。

## 同じ保存泡から後方の孔を作る

`Pipeline.ShoreFoamPattern` は既存の輸送済み coverage、出生 material 座標、mean age を読む。状態・cohort・Historyを追加せず、画面時計でテクスチャを貼り直さない。Continuous の表示用 coverage は `q = coverage × (1-S(1.5,8,age))` の `q²`。以下の `S(a,b,x)` は区間内の三次 smoothstep、`c` はこの表示用 coverage とする。

`AppearanceAssets.CoastalFoamDetail` の既存128×128 RGBA8 Data atlasを使う。Rの密度、Gの出生泡・粒の生成式は保持し、Bを静的な孔のlevel setへ変更、Aは255。Linear / Repeat / mip付きの同じowned textureで、新しいresourceは追加しない。

Bのseedは34個。3×3の大孔9個と5×5の小孔25個に、セル内中心jitter・任意回転・異方半径を与える。正規化半径は大孔 `.060..125`、小孔 `.016..036`、aspectはそれぞれ `1.3..2.9`、`1.1..2.1`。周期的な順次shearで座標を歪め、近傍9周期像の最小楕円距離と19/31帯域のragged成分からBを作る。固定座標でthresholdが上がると低Bの孔が広がり、近接孔が接続して白い橋が細くなる。解析shearの非折返しは、量子化済みGPU画像の全点保証へ読み替えない。

## 水上の孔と水際の縁

`RearCoverage` は同じmaterial座標からBを2.6m周期、Rの橋を.70m周期で2tap読む。明示LODは `clamp(log2(max(footprint×128/scale,1)),0,7)`。水のGradient経路では支持confidenceで補間した最大stretchをfootprintへ適用し、`strain = confidence × S(1.1,2.5,stretchRatio)`。Mean経路はstrain=0。

年齢応答 `a=S(.25,4.5,meanAge)` に対し、B thresholdは `.20+.34a+.12(1-c)+.12strain`、遷移幅は `.035+.20 saturate(footprint/2.6)`。Rの橋thresholdは `.08+.28a+.10strain`、幅.10。生きた白領域をBと年齢依存の橋で絞り、`S(.018,.16,c)` と.975を掛ける。これは個々の気泡の破裂を解くsolverではなく、同じ保存泡の年齢・疎密・変形に接続した表示である。

未解像域では、footprint .26→1.04mで `(.72-.43a)×(1-.35strain)` の明示面積応答へ補間する。粗いmip平均を再thresholdして全面白へ戻すのを避ける制作近似で、非線形coverageの厳密な面積保存ではない。

水際の `edgeDetail` は同じ `oldDetail` を孔として再利用する。別の固定.65密度を重ねて尾部の孔を埋め直さない。`core=S(.045,.30,field.x)`、`dense=S(.20,.70,field.z)` とし、密度を `lerp(oldDetail,.94+.06oldDetail,dense)`、最終edgeを `.995×core×密度` とする。新しいWashが支持する中心だけを濃い白へ戻し、その外側・古い自然contact帯は同じ孔を保つ。既存fresh優先と先端G/Rの細部は継続する。新しい出生による再充填と、無条件の孔埋戻しを区別する。

## 同frame支持・砂・厚い先端

`CoastalRecipe.ApplyWaterlineRelief` のゲーム所有Float4 fieldは、x=`support×lobe`、y=持上げ前のdepth、z=同frameの`Wash.Leading`、w=ground height。旧zの `height=x×.14m` は冗長だったため置換した。汎用Float4/APIの変更ではなく、このゲームのproducer/reader間の意味変更である。狭い2–26mm自然rimと同じWash Leadingのunion、積微分、最大14cmの実水面reliefは保持する。

砂の泡も同じmaterial座標・mean age・`TailAppearanceMaterial`・`RearCoverage`を使う。Fragment座標微分からfootprintを取り、砂では変形支持を持たないためstrain=0。opacityは `.90×land×sandWeight×RearCoverage`。既存sandWeightを保持し、湿った砂が孔から見える。泡色(.82,.87,.88)・roughness.82への補間を使い、旧gainで孔を再充填しない。

前工程の厚い閉Mesh先端、Auto/On/Off、同Sun/Sky/geometry Shadow、CPU変形MeshのHistory拒否は維持する。[先端の契約](ocean-waterline-clumps-v1.md)を参照。本工程は後方の光学coverageを変え、水Film・水の反射を残す。細孔に一致したGeometry輪郭、橋の独立片、気泡の個別identityは未実装。

## 実写からの形状条件と確認範囲

[Pexels 4107141・Jordy Montesinos](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/)を実際のplayer画像で観察した。2.45秒付近は濃い不規則な先端、7.82秒付近は大小の水の孔と太い白い橋、12.81秒付近は連結した大きな開口と細い枝が見える。18.29秒付近には再び濃い泡が広がり、全面一様な年齢opacity減少では説明できない。以前の2.60/8.43秒観察とも整合する。秒はplayerの実採取時刻を丸めた値で、個々の孔を連続追跡したframe番号ではない。孔の成長・合流・橋の切断はこれらの形状から採用した制作条件であり、実写の孔identityと破裂時刻の照合は未完。

[Eleana Melidisの通常wash写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)でも、厚い白縁の後方に大きな開口、細枝、残留片と濡れた砂を確認した。静止画から時間変化は認証しない。外部媒体はリンクのみで再配布しない。

公開C#のtyped graphと既存atlasで実装し、Engine Build・新Pass・History追加なし、24作者Pass/4History、Native32/nodes4096/resources8の上限を維持する。実書出IRと実行の範囲は進捗へ記録する。CPUのf32 mirrorは実CompileしたC#のMathF/画素byte一致ではない。参考画質・物理的破断・安定60・SDK/NativeAOT/他Target/full root/完全owned8MiBは本契約の認証外。
