# 水際先端の密集泡・不規則な塊の公開C#制作契約

2026-10-11。[進捗・実行結果](../plans/ocean-waterline-clumps-progress.md)。[前工程の厚み・細泡契約](ocean-waterline-volume-v1.md)で残った灰紫の薄膜と整列した粒に対し、通常の寄せ波の実写を基準に、水面の前縁隆起と独立した岸泡Mesh、白い密集中心、不規則な細泡をゲーム側の標準C#で組み立てる。以下は現在のコード契約と実写の観察記録。実GPU・性能・画質の受理は進捗の実行結果で区別する。

## 実際に観察した参照

2026-10-11に各ページをブラウザで開き、写真の画素と動画の実再生画面を確認した。検索結果の説明だけから形状を判断していない。写真・動画はこのリポジトリへ保存・再配布せず、原著者の公開ページへリンクする。

| 参照と用途 | 実観察の位置 | 観察できた形状・色 |
| --- | --- | --- |
| [Jordy Montesinos — Sea Waves Crashing The Shore Leaving Spume](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/)／主参照 | 実再生のプレイヤー時刻 **2.60秒近傍**。同観察呼出しの`currentTime`は2.597484秒 | 新しく進む白波の前縁に、丸い隆起と不規則な厚い塊が連なる。輪郭の出入りと塊の大きさは一様でなく、上面には細かい泡の粗さがある。塊の窪みは淡い青灰色だが、中心は白く密集している。 |
| 同動画／時間変化の参照 | 実再生のプレイヤー時刻 **8.43秒近傍**。同観察呼出しの`currentTime`は8.430854秒 | 広がった泡は前縁の厚い塊より平たくなり、大小の暗い水孔が不規則に開いている。白い密部と水の開口が同じ画面に存在する。 |
| [Eleana Melidis — Close up of Foam on Sea Shore](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)／通常の洗い波の静止形状 | 静止写真。動画時刻はない | 先端の白い丸い帯に厚みが見え、幅と曲率が場所ごとに違う。すぐ後ろは大きな開口とちぎれた枝状の残留泡へ変わり、濡れた砂が露出する。 |
| [NOAA — What is sea foam?](https://oceanservice.noaa.gov/facts/seafoam.html)／密集部の白さ・塊陰影の補助。[同ページの実写真](https://oceanservice.noaa.gov/facts/seafoam.jpg) | Ocean Beach, San Franciscoの静止写真。動画時刻はない | 不透明な白〜クリーム色の泡が丸い塊として重なり、局所的な窪みにはクリーム〜灰緑色の陰影がある。薄い泡と露出した暗い水も周囲に見える。 |

Pexels動画ページはJordy Montesinosの実映像として3840×2160、約20秒、2020-04-08を表示していた。上記の時刻はスクリーン観察に続けて取得したプレイヤー値で、特定のデコードframeの厳密な番号ではない。2時点で厚い前縁と広がった泡の差は確認できたが、個々の泡の同一性、合体・破裂の全過程、流体速度は追跡していない。

NOAAは風・波による海水の攪拌と、条件によって生じる厚い海泡を説明している。補助写真の大きな蓄積泡を、通常の洗い波の高さ基準へそのまま移さない。今回の寸法は写真からの実測ではなく、現格子とMeshで作る見た目の選択である。

指定X `hajimetwi3/status/2104381179151753464` は取得403で実画像を観察できなかったため、本書の根拠に含めない。NOAAのMassachusetts写真ライブラリも人間確認画面で止まり、画像を観察していない。

## 実写から選ぶ形状条件

freshな先端では、白い密集中心と丸い塊の輪郭が読めることを優先する。透けた灰紫の面が先端帯全体を支配せず、細泡の明暗が高opacityの中心を局所的に起伏させる形にする。窪みの色は同Sun／Skyの陰影として限定し、全帯の暗色化に使わない。

先端の塊の幅・間隔・高さ・輪郭の出入りを不規則にする。細泡は大小の径と密集度が混在し、同径粒が同じ向きへ列を作らない。マクロ塊の輪郭と細泡の配置を同じ周期で繰り返さず、幅広い径と位置の変動が実画面で読めることを目指す。

後方は先端と同じ厚さ・opacityを一様に続けず、白い残留部と大小の水孔、濡れ砂の開口へ移る形にする。孔は先端全体を透明な網へ変えるためのものではなく、密集するfresh部と薄く広がる部の違いを表す。2時点の観察からこの見え方の差は取れるが、「液体排出が何秒で起こる」という因果・速度の認証はしない。

## 同じ洗い波から水面の前縁を作る

主制作対象はTidal Coveの明示Reference／Surface／Continuous／CoastalParametric／Virtual／Spectral／Material構成。[CoastalRecipe.cs](../assets/showcase/tidal-cove/CoastalRecipe.cs)の`ApplyWaterlineRelief`は、持上げ前のFilm depthによる2〜26mm帯と、同じ`ShoreWashRecipe.Build`が返す`Leading`を`1-(1-band)*(1-Leading)`でunionする。地表支持とwet立上がりを掛け、同じ`LeadingGradient`・depth勾配・支持の積微分をGeometryへ渡す。隆起後のdepthから支持を再分類しない。

不均等な三つの滑らかなmodeからマクロ形状と勾配を作り、追加する水面隆起を**最大14cm**へ制限する。Boundsにも追加上限を含める。これは他の波高さを含む総水面高の上限ではない。前工程の`BuildWithVertexField`／実rasterの`SurfaceUv`による三角形読取を使い、Float4の意味は、x＝clump形状を掛けた支持、y＝持上げ前Film depth、z＝追加隆起、w＝静的地表高とする。水面Motionは前成功頂点の既存経路を維持する。

[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs)は同fieldから先端coverageを作り、密集中心では孔detailを`.94+.06*pore`へ寄せ、最大`.995`の光学coverageへ接続する。後方と外側の孔は残し、古い輸送cohortの年齢で新しく生じた中心を排水しない。既存coverage callbackでFilm表示へ接続し、持上げたdepthによる再消去とcoverageの二重合成を避ける。

## 閉じた岸泡Meshで輪郭と本体を描く

[Scene.cs](../assets/showcase/tidal-cove/Scene.cs)の`ShoreFoamClumpRecipe`は、**128個の重なる閉lobe／3,328頂点／18,432 indices**を一つの`ForwardMesh`へまとめる。非等間隔の前縁52組、背後のcompanion、24個の小さい残留lobeから構成し、同packetのpath・width・phaseで成長・前進・沈降させる。実triangle地表に沿わせ、地表高`.30m`までのshelf制限で岸側を抑える。これは同clockの作者形状であり、GPU FFT接触のreadbackやgas体積solverではない。

完全に育った前縁のlocal上端は地表から約23cm。水面の14cm追加隆起とは別形状で、両者を足して一つの水面変位上限と扱わない。lobeの非対称な肩とcrownから実triangle normalを再計算する。各lobeのlocal UVは時間・成長・world移動から独立した固定値で、細粒Materialが砂の上を滑る再投影を使わない。

`Frame(elapsed)`は毎frame `RenderSceneBuilder.SetGeometry`へ一つのCPU変形Meshを渡す。頂点・indexの論理payloadは**180,224 bytes**。CPU再生成・normal計算・hashと、実GPU upload量／allocation／描画時間を分け、実upload費用は[進捗](../plans/ocean-waterline-clumps-progress.md)の測定対象とする。

Materialは白いalbedo、metallic0、roughness`.98`、emission0で、Sceneと同じSun／Sky／geometry Shadowを受ける。細孔Normal強度2.2／diffuse normal wrap.80で硬い石状陰影を減らす。別Material programを増やさず既存plain programを共有し、同じgrain texture bindingと`tidalOpaqueFoam`の0／1で区別する。Cook上限32に収める構成であり、実Cook件数の成功は実行結果で示す。

細粒normalはlocal UVのtexture差分を使い、`ddx/ddy(worldPosition, uv)`から明示TBNを作る。Fragmentの`Select`はeager評価なので、非泡MaterialのUV退化やlobeの極／赤道でもtangentの有限fallbackを用意する。暗黙tangent入力を追加せず、生成水面のvertex ABIを維持する。

## 細泡照明と時間の意味

水面泡のshade細部はセル幅`.115m`／`.0479m`、回転`.60`／`1.13`radの二帯域。セル中心を各軸最大`.20cell`ずらし、半径の`.11〜.25cell`へ時間係数`.86〜1`を掛ける。各C2 capは境界の手前で閉じ、既存footprintで未解像成分を減衰する。高さ相当3.5mm／1.2mmの勾配と局所cavityはFoamRadianceだけへ接続し、水の共有Normal／Snell／SSRは変更しない。粒子identity・合体・破裂を保存するモデルではない。

[FineWaveTemporalRecipe.cs](../assets/showcase/tidal-cove/FineWaveTemporalRecipe.cs)は、CPU変形Meshに正しい剛体previous-pose Motionがないことを明示する。現在identityのlow／high laneが岸泡object IDへ一致する画素は、Color／FineWave／Reflectionのappearance confidenceを0としてHistoryを拒否する。水面の前成功頂点MotionとHistoryは維持する。固定transformを、変形した各頂点の正しいMotionの証明にしない。

## 公開入口と受入範囲

公開C#の既存Geometry／Scene／Material／Temporal APIをゲーム側で使用し、海専用の新Engine APIを追加しない。[run.ps1](../assets/showcase/tidal-cove/run.ps1)の`-WaterlineClumps Auto|On|Off`／`TIDAL_WATERLINE_CLUMPS`は独立した岸泡Meshを選ぶ。

| 選択 | 動作 |
| --- | --- |
| Auto | Continuous＋Surfaceで岸泡Meshを有効にする。 |
| On | 同構成で有効にし、Continuous＋Surface以外は拒否する。 |
| Off | 岸泡Meshを作らない。Continuousの水面relief／光学細部を前工程へ巻き戻す比較ではない。 |

24作者Pass／4History、Native32／nodes4096／resources8、保存・所有権・資源寿命の既存上限を維持する。最終stage-v15の900共有Present・Camera899変更、通常画像転送0・全回収と実録画を[進捗](../plans/ocean-waterline-clumps-progress.md)へ記録した。実upload、native容量、GPU／CPU／Draw時間は製品とrunを区別し、性能維持・安定60FPS・参照品質全体を認証しない。

画質受入は代表Cameraの実録画で、白い厚い先端、不規則な塊の輪郭、整列しない細泡、後方の孔／残留片への変化を見る。灰紫の膜、均一な白線、列状の等間隔粒、固定孔、pillows／pebblesに見える閉lobeは未達として残す。実写の物理寸法・全画素一致、保存型gas／流体solver、spray、一般surface basis、SDK／NativeAOT／他Targetの成功へ読み替えない。
