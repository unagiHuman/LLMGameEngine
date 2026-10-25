# 水際の泡：密度場・所有 Texture・専用照明への移行

**v6の統合・比較とtex4-v3の保存点作成を実施。** tex6は白面を抑えたが前縁の非悪化条件に届かず、指示どおりtex4-v3を採用した。詳細は末尾の「v6 工程（統合と保存点）」。画質・写実・連続時間品質は未受理。以下の旧工程の承認待ち・残務は各時点の履歴として読む。

2026-10-25。[作業指示書](tidal-foam-texture-lighting-workorder.md)に従い、v12 を複製して作者側の Material だけを変更した。エンジンの Build／変更、git commit／branch 操作は行っていない。

**v2指示書の制作・比較・近遠各375 frameの確認を完了。画質は未受理。** ユーザーのv2指示書実行依頼により、保留していたLOD修正を白さ・起伏・第3帯域と合わせて確認した。最終tex2は比較5時刻×近遠の黒画素がすべて0で、白さ・立体感・細部は局所改善した。平板な塗膜感・厚い芯・濡れた接触・時間品質は残る。詳細は末尾の「v2 工程」。以下の承認待ちとtex1-v2不採用の記述は前工程の履歴である。

## 入力と変更範囲

基準は [candidate-v12](../artifacts/tidal-foam-shape-flow-20261015/candidate-v12/receipt.json)、Source 集約 SHA は `20c1c082883f80c06b02b0dea67da5c93ec11e98691ce97f99495949dc0c9029`。

| 候補 | Source 集約 SHA | 実施・判定 |
| --- | --- | --- |
| candidate-tex0-lighting | `2338f4ff84fd7fd806cd2e4806b045a5e0e7f666e4a20befa4cbf22b0ce7d7be` | 旧 Lighting Binding が残り、構築時に拒否。原本保持 |
| candidate-tex0-lighting-v2 | `77191cda1994cf2f045d84ecebf88aef84dc2829ed78ea4ec7cbce8419c7fc0d` | 照明のみ。近景167 frame、99／166を保存 |
| candidate-tex1 | `6eb1d1f0e516e2d6cded231ca789d8dbda813d76bb027c2527bb106797fef3b4` | Texture 初版。近景375 frame。大きい孔と白板の増加で不採用 |
| candidate-tex1-v2 | `c5e6eb078752da87743ecc6b08bf9a289b518e2ac891a8d8fe1531a80fe28cd3` | 二帯域の独立閾値化と境界修正。近遠375 frameずつ。遠景の黒い断片で不採用 |
| candidate-tex1-v3 | `6a0f3ec385ea6c9592495d0600cdddccb32e9660e9578af12a51b231074e658e` | v2 の LOD 式1行を `[0,8]` に制限。CPU 確認済み、GPU 未確認 |

候補の全入力は従来の [制作 artifact](../artifacts/tidal-foam-shape-flow-20261015/) 内へ保存し、[今回の artifact](../artifacts/tidal-foam-texture-20261025/README.md)に receipt を複製した。旧候補・旧 run は上書きしていない。32入力中、差分は `ShoreFoamIntegrationMaterial.cs` だけで、31入力は v12 と同 byte。C／M／age、二つの連続 q、epoch、64m／6 tile、seat／接触・primitive guard を保持する。

元の products26 には Roslyn 2 DLL と Silk.NET 2 DLL が欠けていた。残存22製品と、既存 cache に残る不足4製品を SHA 照合して新しい `products26` へ複製した。全26製品は v12 の receipt と同 SHA。旧製品の保存先を変更・補修していない。[再利用記録](../artifacts/tidal-foam-texture-20261025/runtime-reuse.json)参照。EngineBuild0／componentBuild0。

## 泡の照明

通常の `MaterialLighting.Direct` と `MaterialEnvironment.Radiance` の組合せを撤去した。鏡面の環境反射は0、薄部を roughness .16 に近づける処理も撤去し、roughness は .86 とした。下の水を混ぜた albedo は作らず、既存 premultiplied 合成の coverage で水を露出させる。

専用 radiance は次の近似である。

```text
albedo = (0.94, 0.935, 0.92) × 微細陰影（0.91〜1.00）
wrap = saturate((dot(normalize(N), normalize(L)) + 0.45) / 1.45)
AO = 1 − 0.10 × smoothstep(0.001, 0.012, H) × saturate(Ceffective)
radiance = albedo × [SunEnergy × wrap × Shadow / π + SkyIrradianceOverPi(N)] × AO
```

Sun の方向・色・強度と Shadow は同じ Scene の値。Sky は既存の法線半球積分済み `environment.DiffuseCube` を一度だけ読む。自己遮蔽の最大減衰は10%。微細陰影を除いた照明式に視線依存の鏡面項はない。これは泡の多重散乱の厳密解ではなく、専用の拡散近似である。

[照明だけの比較99](../artifacts/tidal-foam-texture-20261025/compare/lighting-stages-99.png)／[166](../artifacts/tidal-foam-texture-20261025/compare/lighting-stages-166.png)で、青い奥面が白くなる効果と、孔の均一さ・直線境界が残ることを分離して確認した。

## 所有 Texture と coverage

外部画像や生成画像は使わず、Material 内の作者 C# で256×256 RGBA8を焼く。31 source＋manifest の上限を保つため、新しい Live 入力 file は追加していない。`TextureColorSpace.Data`／Linear／Repeat、全9 mipで **349,524 bytes**。Material Binding の `foamCoverageTexture` が所有する。

- R：整数 hash の周期 Worley を17／37／71 cellで合成。周期 noise の3／12 cell成分と4／8 cellの domain warp を加え、大小の孔と密な塊を混在させる。最後に画素値を rank 化する。
- G：47 cellの周期 noise。微小な陰影と最大0.20mm相当の法線変化に使う。Geometry は動かさない。
- B：別 seed の同じ高さ生成と rank 化。細部帯域を別位相にする。A は255。

元の chart0／chart1、confidence と既存二層の重みをそのまま使い、0.60m／0.17m周期で読む。新しい flow map／History／Pass はない。各帯域の目標を `p = 1 − sqrt(1 − C)`、閾値を `t = 1 − p` とし、`smoothstep(t−w,t+w,R または B)` を計算する。二帯域を `1−(1−a)(1−b)` で重ね、既存二層の条件付き coverage と union へ接続する。`w` は信号の ddx／ddy を含む。各帯域は未解像または chart 信頼度低下時に平均 p へ戻す。rank 分布・帯域の相関・mipを含む厳密な面積保存は認証していない。

初版は二帯域の高さを先に平均して閾値化し、広い白板が増えたため不採用。v2 で帯域ごとの閾値化へ替えた。反復・伸長の見え方は既存の chart 品質にも依存する。

[Texture 確認](../artifacts/tidal-foam-texture-20261025/texture-check.json)では、最終作者 C# の生成関数をそのまま抽出して二回実行し、全 mip の周期境界を両軸で確認した。生成 SHA は `21e9804a63ea91298506847822d7342fcba328ee876c0e94257ac11613da090c`、二回一致・周期 sampling の最大差0。同じ SHA が実行した Material Binding に現れる。[R／G／B の実データ表示](../artifacts/tidal-foam-texture-20261025/compare/texture-channels.png)。跨 Runtime の決定論は今回未確認。

## 矩形境界の切り分けと修正

最初の atlas 範囲外／tile 境界という仮説は、問題位置と一致しなかった。166 frameを限定再生して、同時刻の実 GPU Atlas と tile5 Geometry を取得し、画面への投影と Material の式を CPU で再構成した。[診断](../artifacts/tidal-foam-texture-20261025/boundary-trace166.json)は GPU ddx や Depth attachment の直接読出しではない。

画面 x=1500、y=452／456／460 は同じ連続した source triangle 内にあり、world Z≈2.122／2.125／2.128m。接触誤差は約−0.05〜−0.08mmで、Material の2〜8mm接触拒否より十分小さい。world Z=2.125m は atlas の高さ補間セル境界に一致する。

旧 `Pair(Gradient(seat))` は線形補間値の局所 ddx／ddyを使うため、補間セル間で高さ勾配が跳ぶ。CPU 再構成では slope が約 .745→.608、適用後密度が .160→.413 と跳び、opacity の閾値 .32 をまたいでいる。これが該当する直線の主因と判断した。支持格子全体を拒否したという初期仮説は、この画素の投影で否定した。

修正は Material の座面勾配だけを、world X±.0625m／Z±1/24mの中央差分へ変更した。同じ atlas を4回追加で読む。Geometry／State／guard は変更しない。加えて atlas の world 範囲外は coverage 0、外周4cmを連続 fade とし、clamp 先の密度が範囲外へ延長される潜在問題も防ぐ。[旧新等倍の境界比較](../artifacts/tidal-foam-texture-20261025/compare/boundary-166-native.png)で、対象の長い直線・角が弱まった。全時刻・全域の境界消失を認証するものではない。

## 実行と最小確認

[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary.json)。GPU run は順番に実行した。

| run | frame | Compile | 警告／エラー | 実行結果 |
| --- | ---: | ---: | --- | --- |
| near-tex0-lighting | 0 | 3.105秒 | 0／1 | `MATERIAL_LIGHTING_BINDING` で構築拒否。不要な `SetLighting` を外して次候補へ |
| near-tex0-lighting-v2 | 167 | 2.882秒 | 0／0 | 終了・回収成功 |
| near-tex1-motion | 375 | 6.101秒 | 0／0 | 終了・回収成功。平板化で画質不採用 |
| boundary-tex1-frame166 | 166 | 3.536秒 | 0／0 | 同時刻 Atlas／Geometry を取得、終了・回収成功 |
| near-tex1-v2-motion | 375 | 3.462秒 | 0／0 | 終了・回収成功。299に黒い断片 |
| far-tex1-v2-motion | 375 | 3.665秒 | 0／0 | 終了・回収成功。比較5 frameすべてに黒い断片 |

成功 run は failure／cleanupFailure とも null。v2 近遠は5 History各376、実1920×1080 Capture／共有1440×810、旧 v12 と初期 Camera の全数値・History frame数が一致する。近景は NoProfile、遠景だけ Profile を有効にした条件差を残す。初版／v2 近景の最終 Atlas と tile5 Geometry は全 byte 一致し、Material の変更が流送・支持面を変えていないことを確認した。

v2 近遠の producer は各945／945、consumer は各25／25資源を回収し、live／allocation0。共有 handle は各9／9、consumer の終了も確認した。通常表示の画像 readback／CPU転送は0で、要求した PNG Capture は別に存在する。正式な全所有メモリ監査ではない。

今回の新規 run だけから余剰 PNG 1,274枚／1,431,606,285 bytesを整理した。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-receipt.json)に残した frameを記載する。比較5 frame、照明のみ99／166、診断166、必要な終端375を保持し、旧 run の PNG は削除していない。GIFは作成していない。

遠景 v2 の1080p、先頭30 frame除外・345標本の GPU stage 中央値は31.525ms、p95 39.962ms。全 frame Captureを含む制作時の目安で、共有 copy／Presentを含む全frame時間でも安定60FPSでもない。不採用初版の近景34.666ms／p95 51.830msも残す。旧版との性能比は主張しない。

不正候補の旧状態保持は、再利用 DLL にある既存 `compiler-check` を一回実行した。[結果](../artifacts/tidal-foam-texture-20261025/rejection-check/report.json)は12条件成功で、構文不正・constructor失敗後も旧候補の実行結果を保持し、候補 context の回収を確認。新しい拒否 fixture は追加していない。実 Tidal の GPU warm 状態を改めて不正 Reload した検査ではない。

Texture 確認用の補助実行では、Live 用 runtimeconfig の JSON reflection 無効をそのままコピーしたため結果の JSON 化が失敗した。補助プログラム専用 configだけを修正し、生成一致・周期境界の確認を完了した。Live／エンジンの config と製品は変更していない。失敗ログは補助実行先に保持する。

## 実画像の判定

旧新同 frameの全景を近遠各5枚（99／166／232／299／365）、近景166の native 等倍 crop、境界 crop、既存実写参照を実際に閲覧した。全375 frameの動画レビュー・中間距離の Camera移動は今回は未実施。5枚の確認から時間品質全体を認定しない。

| 欠陥 | v2 の判定 | 観察と制限 |
| --- | --- | --- |
| 1：青い泡 | 改善 | 99／166／232／365の奥面が白くなった。ただし淡い青灰・灰色膜、平板感は残る |
| 2：均一なヒョウ柄 | 改善（局所） | 小さい丸孔の均一反復が減り、流れ方向の伸び・大小の混在が出た。広い塗膜、房状の面や繰返し感は残る。初版の大孔・白板化は不採用 |
| 3：長方形境界 | 改善（対象箇所） | 166の奥右の直線と角が弱化。全域・全時刻の消失は未確認 |
| 4：遠景の見えにくさ | 悪化 | 細い白片という既存問題に加え、黒い断片が新規発生。見える量が増えても改善と数えない |

実写と比べ、厚い不均等な先端、泡の芯・谷・薄い網の立体差、砂／水との濡れた接触、自然な切断には届かない。写真と Scene は Camera・光・露出・実スケールが異なるため、同条件の定量比較ではない。

## 遠景退行と未検証の修正

[黒い断片の集計](../artifacts/tidal-foam-texture-20261025/black-fragment-diagnostic.json)で、旧遠景の比較5枚は全RGB成分≤1の画素0、新 v2 は1,542〜5,411画素。近景299にも393画素ある。数値 run が正常終了しても画質の成功にはならない。

Texture LOD の式に上限を付けていなかった。既存 sampler は `lod > mipCount−1` を具体的に拒否する契約であり、confidence を後段で0へ戻しても、その前の Texture sample の不正は取り消せない。9 mipの有効範囲は0〜8。作者側の式を `clamp(log2(...),0,8)` にする1行修正を [candidate-tex1-v3](../artifacts/tidal-foam-shape-flow-20261015/candidate-tex1-v3/receipt.json)へ凍結した。既存エンジンの上限を緩める変更ではない。

[CPU inspection](../artifacts/tidal-foam-texture-20261025/tex1-v3-cpu-inspection.json)は Compile・構築成功、2.463秒、警告0／エラー0、GPUなし。v2 と違うのは LOD 式だけで、Texture・照明・境界修正は同じ。黒い断片がこれで消えることと、修正後の近遠375 frameは未確認である。

次は承認された場合だけ v3 を近遠各375 frameで一回ずつ確認し、同じ5 frame比較・黒画素・回収を更新する。現在の実画像として確認できた v2 の退行と原本は保持する。その後の立体感・細いレース・時間品質は別の制作課題であり、今回の不具合修正に混ぜない。

## v2 工程

2026-10-25。[v2作業指示書](tidal-foam-texture-lighting-workorder-v2.md)をユーザーの明示依頼で実行した。今回のtex2は、前工程の`candidate-tex1-v3`にあるLOD制限を起点とする。エンジン本体、26製品、流送State、Geometry、seat／接触、primitive guard、64m／6tile、History／Pass数、各予算は変更していない。git commit／branch操作もない。

### 照明の診断と白さ

[照明診断](../artifacts/tidal-foam-texture-20261025/lighting-diagnostic-v2.json)は、凍結した作者Sceneと再利用DLLで同じCoastalDayのSunとDiffuseCubeをCPU再構成した。代表点は、前工程166 frameの実GPU Geometryを初期Cameraへ投影し、画素中心で法線を透視補間した[3点](../artifacts/tidal-foam-texture-20261025/lighting-diagnostic-v2/representative-pixels.json)。微細法線、実GPU Shadow、alphaと下地の画素別再構成ではない。下表はshadow=1、albedo／AO／合成前の線形RGBであり、表示PNGのRGBと混同しない。

| 画素中心 | Sun項 RGB | Sky項 RGB | Skyの輝度比率 |
| --- | --- | --- | ---: |
| (1400,460) | (0.40447, 0.34153, 0.26006) | (0.03448, 0.09320, 0.34784) | 22.11% |
| (1500,456) | (0.37842, 0.31954, 0.24331) | (0.03509, 0.09353, 0.34726) | 23.34% |
| (1700,480) | (0.47729, 0.40302, 0.30689) | (0.03218, 0.09114, 0.34783) | 19.08% |

例えば中央点の合計は(0.41351, 0.41307, 0.59058)で、青が赤・緑より強い。太陽側を向かない泡面ではwrap Sunが弱まり、強い青のSkyが紫灰色に寄せることを、露出／トーンマップ前の値で確認した。Skyが全体の輝度を支配するという初期仮説は支持しない。実Shadowが弱い箇所では、この表よりSky比率が増える可能性がある。premultiplied合成による下地の寄与は残り、薄い泡の灰色すべてをSkyだけに帰因させない。

泡Material内だけで次を変更した。SceneのSun、Sky、海、砂、露出1、既存の合成順は保持する。

```text
albedo基準 = (0.985, 0.980, 0.965)
Ysky = dot(sky, (0.2126, 0.7152, 0.0722))
skyFoam = lerp(sky, (Ysky,Ysky,Ysky), 0.70)
wrap = saturate((dot(normalize(N),normalize(L)) + 0.45) / 1.45)
radiance = localAlbedo × (1.35 × SunEnergy × wrap × Shadow / π + skyFoam)
```

Sunの1.35倍は泡内部の散乱を意図した作者側の近似で、物理的な多重散乱解やエネルギー保存を認証するものではない。以前の一様な最大10% AOとGの一様な減光は外し、次節の局所AOへ置換した。鏡面環境反射0、roughness .86を維持する。

### 起伏・局所AO・大小の帯域

Geometryは動かさず、R／Bの閾値付近を幅.48のsmoothstepで丸めた高さを使う。閾値の中心は各帯域の`1−target`で、主帯域2.4mm＋第2帯域0.8mm。画面微分とworld XZのJacobianから世界単位の勾配を復元し、各成分を±.35に制限して法線を傾ける。LOD 1.5〜4で法線変化を平均へ戻す。

局所AOは`0.25 × 4c(1−c) × smoothstep(.001,.012,H)`にconfidenceと解像率を掛ける。孔の肩や谷を最大25%暗くし、coverageが1の芯全体を一様には暗くしない。縁のalbedoには最大3.5%の小さなrimを加えた。水面側の接触線は追加していない。

所有Textureは256 RGBA8／9mip／349,524 bytesのまま、未使用だったAに整数hashの3cell周期Worleyとrank分布を格納した。R／G／Bの生成は保持する。二つの流送chart・旧0.60m／0.17m帯域に対し、次を加えた。

- 第3帯域：chart/.09でAを読む。3cellの特徴間隔は約3cm。中〜低密度の縁／網にだけ、細い隙間と点状のcoverage変化を加える。`4C(1−C) × (1−smoothstep(.70,.95,C))`で高密度の芯を抑え、LOD .5〜3でこの変化を0へ戻す。
- 低周波：chart/9.6で同じAを読む。反復9.6m内の3cellで約3.2mの密度変化を作り、旧二帯域の入力coverageに`0.12(A−.5)4C(1−C)`を加えて閾値を揺らす。流送chartの既存の伸びを共有し、新しいflow mapはない。
- 全4帯域のTexture sampleに`clamp(log2(footprint),0,8)`を用いる。未解像の二帯域は平均targetへ、第3帯域の追加変化は0へ戻る。厳密な面積保存・全距離の時間安定性は未認証。

[Texture確認](../artifacts/tidal-foam-texture-20261025/texture-check-v2/texture-check.json)では作者生成関数を二回実行しSHA一致、全mipの両軸周期境界最大差0。SHAは`c51c5627a87db41aa8153ab3938dc3e37a354e9b49f37299512c876635173fc6`で、実行Material Bindingとも一致した。[RGBA表示](../artifacts/tidal-foam-texture-20261025/compare-v2/texture-rgba.png)。

### 凍結候補・実行・上限と回収

最初の`candidate-tex2`は現行sourceにあるSmoothstep APIが再利用DLLに未搭載だったため、Live Compileで警告0／エラー2、GPU 0 frameで拒否。既存の型付き算術へ展開した`candidate-tex2-v2`を最初の中間撮影に使った。二値に近いcoverageから高さを作ったため硬い点状陰影が出て、これを滑らかなR／Bの高さへ直した`candidate-tex2-v3`が最終tex2である。旧候補と失敗runは上書きしていない。

| run | frame | Compile | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| near-tex2-preview | 0 | 3.007秒 | 0／2 | 未搭載APIで拒否、原本保持 |
| near-tex2-preview-v2 | 166 | 3.278秒 | 0／0 | 中間撮影1回目。硬い微細陰影で修正 |
| near-tex2-preview-v3 | 166 | 3.429秒 | 0／0 | 中間撮影2回目。陰影を弱め、本番へ固定 |
| near-tex2-motion | 375 | 3.367秒 | 0／0 | 正常終了・回収 |
| far-tex2-motion | 375 | 3.550秒 | 0／0 | 正常終了・回収 |

中間の実撮影は2回、本番は近遠各1回、GPUは排他実行した。すべて`-AnimationStep .04 -CaptureEvery 1 -NoFreeCamera`、本番はClose／Overviewの既存Cameraである。最終候補のSource集約SHAは`7e9c26976bcbcb09ee48bd2471daca40d7689f67252814ff7207ad59d78515d5`。32入力中の変更は`ShoreFoamIntegrationMaterial.cs`だけで、残る31入力と26製品の同byteを凍結／実行入口で照合した。専用のState／Geometry readbackは追加していない。

[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary-v2.json)。近遠ともfailure／cleanupFailureはnull。5 Historyは各376、初期CameraとHistory frame数は旧v12に一致した。各runでproducer 947／947、consumer 25／25、live／allocation0、共有handle 9／9、consumer終了を確認。producer peak allocationは各1,000,513,808 bytes、consumerは34,836,480 bytesで、正式な全メモリ監査ではない。

泡Materialは旧tex1-v2の286→374 nodes、Native定義18→19、resourcesは4のまま。呼出し回数としてのNative 71とは区別する。SPIR-V最大172,344 bytesで、Native32／nodes4096／resources8／1MiB shaderの上限を維持した。Texture以外の新規所有資源・History／Passはない。EngineBuild0／componentBuild0。

本番だけProfileを有効にした。1080p・全frame PNG撮影・先頭30 frame除外の各345標本でGPU stage中央値は近33.858／遠33.739ms、p95は43.465／48.604ms。共有copy／Presentを含む全frame時間ではなく、旧runとの同条件の速度比較でもない。安定60FPSは未達・未認証。全旧suite、他Runtime、長期確認は指示書どおり追加していない。

照明補助プログラムは初回にFrame Binding用の64桁Build hashを正しく与えず構築を拒否された。補助実行だけを修正して完了し、Live／エンジン製品は変更していない。

### 表示色・黒画素・実画像の判定

[色計測](../artifacts/tidal-foam-texture-20261025/color-metrics-v2.json)の主標本は近景166、固定領域(650,700)〜(1000,1050)の線形輝度上位25%による**泡芯の推定値**である。alphaの厳密な分離ではない。抽出maskと領域図をcompare-v2へ保存した。乾砂は同じScene／166 frameの遠景(1400,850)〜(1750,1000)を使い、Cameraと大気経路の差を含む。輝度比はPNGをsRGB逆変換したRec.709、彩度は画素ごとのHSV Sの平均で、HDR放射測定ではない。

| 候補 | 芯推定の平均RGB（0〜255） | 平均彩度 | 乾砂との線形輝度比 |
| --- | --- | ---: | ---: |
| 旧v12 | (173.49, 168.71, 169.16) | 0.03390 | 1.43145 |
| tex1-v2 | (179.30, 173.47, 173.50) | 0.03619 | 1.52668 |
| tex2 | (193.75, 186.82, 177.66) | 0.08324 | 1.79160 |

乾砂はRGB=(153.30,142.76,129.45)、平均彩度0.15532。tex2はより暖色になったため彩度自体は旧2版より上がったが、乾砂より低い。芯推定は乾砂より明るい。一方、孔と下地を含む同じ領域全体の平均RGBは旧(158.50,150.46,143.67)、tex1-v2(160.33,151.79,144.35)、tex2(166.69,157.85,147.32)に留まる。全ての泡画素の白さや「最も明るい非鏡面要素」をこの標本だけで認定しない。指定5 frameの乾砂領域は旧v12／tex1-v2／tex2でRGB完全一致した。

[三列比較](../artifacts/tidal-foam-texture-20261025/compare-v2/README.md)は99／166／232／299／365の近遠各5枚、近景各5枚の等倍crop、[実写との比較](../artifacts/tidal-foam-texture-20261025/compare-v2/reference-and-tex2.png)を保存した。99だけは泡が左上にあるため三者共通のcropを移している。色補正・生成補完はない。全景10枚、近景等倍5枚、実写比較を実際に閲覧した。全375 frameの連続動画レビューではなく、時間品質は未認証。

| v2指示書の問題 | 判定 | 観察と残務 |
| --- | --- | --- |
| 1：紫がかった灰色 | 改善 | 奥面の紫灰が暖色の白へ変化。芯は明るくなった。薄部には下地由来の灰色／ベージュが残る |
| 2：平らなシール | 改善（局所） | 166／299／365の孔縁に明暗と小さな丸みが出た。実写の厚い芯・巻いた先端・濡れた接触は弱く、広い塗膜感は残る |
| 3：細部と大小の幅 | 改善（局所） | 99の流れ筋、232／299の大小の孔、365の細かい網と密度変化が増えた。実写の細い独立レースや孤立気泡、自然な切断には不足。追加帯域単独の寄与は分離検証していない |
| 4：黒い断片 | 改善 | 近遠の比較5時刻ですべて0。遠景の泡は白い細片として戻ったが、量感・連続被覆は依然弱い |

[黒画素集計](../artifacts/tidal-foam-texture-20261025/black-pixels-v2.json)は1920×1080全画素の全RGB≤1を数えた。

| frame | 旧v12 近／遠 | tex1-v2 近／遠 | tex2 近／遠 |
| ---: | --- | --- | --- |
| 99 | 0／0 | 0／3,081 | 0／0 |
| 166 | 0／0 | 0／3,426 | 0／0 |
| 232 | 0／0 | 0／1,542 | 0／0 |
| 299 | 0／0 | 393／4,801 | 0／0 |
| 365 | 0／0 | 0／5,411 | 0／0 |

今回の新規runから余剰PNG 1,068枚／1,327,284,152 bytesを整理した。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v2.json)。本番は指定5時刻だけ、中間は比較に使える99／166だけを保持し、旧runのPNGは変更していない。GIFは作成していない。

v2の実装・撮影・比較・最小確認は完了した。最終候補を次工程の比較基準として保持するが、画質・写実・時間品質は未受理。次の提案は、追加撮影を自動で増やすことではなく、今回の保存画像を基に、厚い芯と薄い網の明確な分離、濡れた接触、subpixelの連続時間品質の優先順位を決めることである。Geometry／State変更は今回の範囲外として、別の制作指示で扱う。

## v3 工程

2026-10-25。[v3作業指示書](tidal-foam-texture-lighting-workorder-v3.md)をユーザーの明示依頼で実行した。最終候補は`candidate-tex3-v2`、Source集約SHAは`76303ebf803d6daaf40f7962bdaf8dad07704650e65ad1ea707b5d8b995ca4c4`。泡Material内の照明・albedo・光学厚みだけを変更した。v3の実装・指定撮影・比較・最小確認を完了したが、写実・形状・連続時間品質は未受理。git commit／branch操作なし。

### 実装前の数値診断

[実装前の判断](../artifacts/tidal-foam-texture-20261025/diagnosis-before-implementation-v3.md)、[色・霞の数値](../artifacts/tidal-foam-texture-20261025/lighting-haze-diagnostic-v3.json)、[補足表](../artifacts/tidal-foam-texture-20261025/diagnostic-tables-v3.md)、[遠景因子](../artifacts/tidal-foam-texture-20261025/opacity-diagnostic-v3.json)。入力は既存166の実GPU Atlas／tile5 Geometryとtex2のPNG、Sceneの照明は再利用DLLで評価した。GPU quad微分・実影・微細法線・Depthの直接分解ではない。Texture mipと微分はCPU近似であり、標本外の全水際へ一般化しない。

| A：近景166の芯標本 | alpha推定 | Sunの線形RGB | Skyの線形RGB | 残る下地の線形RGB | Sun／Sky／下地の輝度割合 |
| --- | ---: | --- | --- | --- | --- |
| [1750, 610] | 0.98105 | (0.89233, 0.74965, 0.56210) | (0.07269, 0.09065, 0.16903) | (0.00659, 0.00545, 0.00429) | 88.65%／10.70%／0.65% |
| [1750, 590] | 0.97024 | (1.20583, 1.01303, 0.75958) | (0.06893, 0.08616, 0.16178) | (0.01036, 0.00855, 0.00673) | 91.46%／7.77%／0.78% |
| [1550, 610] | 0.96728 | (1.03844, 0.87240, 0.65413) | (0.07150, 0.08916, 0.16637) | (0.01139, 0.00940, 0.00740) | 89.86%／9.17%／0.98% |

上表は**推定モデル**。泡なし(1250,900)を下地の代理とし、未分離の影／AO／微細法線効果をSunの1係数へ最小二乗fitした。合計とPNG逆Toneとの差はRGB成分最大.02864。元のshadow=1では2点で負の残差があり、その上限比を実際の寄与率にしない。水と砂の厳密な内訳・GPU影は未分離。芯はalpha≈.97〜.98でも暖色であり、Sun項が輝度の約89〜91%を占めるこのモデルは、暖色化の主因がSunであることを支持する。薄部では下地の寄与が別途残る。

| B：泡なしの近景166 | 対象 | PNG逆Toneの推定HDR RGB | 物理Air散乱RGB | 散乱の推定輝度割合 | Marine T／spray |
| --- | --- | --- | --- | ---: | --- |
| [1250, 900] | 砂 | (0.34804, 0.28738, 0.22620) | (0.00000123, 0.00000240, 0.00000446) | 0.00078% | 1／包絡交差なし |
| [1050, 350] | 水 | (0.35547, 0.31975, 0.26941) | (0.00000258, 0.00000504, 0.00000932) | 0.00149% | 1／包絡交差なし |
| [1100, 800] | 砂 | (0.34804, 0.28127, 0.23640) | (0.00000140, 0.00000274, 0.00000508) | 0.00090% | 1／包絡交差なし |

Airは同じ8stepのCPU参照。surfaceの座面は同時刻Atlasと透視rayの交点で推定した。標本までの距離は20m未満でmarine mistのdistance gateより手前、sprayの全移動包絡とも交差しない。低解像Airの実Depth／upsampleは直接確認していない。露出1、contrast1、saturation1、Reinhard `c/(1+c)`→sRGB→FXAA。PSF Lowは25tap・半径3px・閾値.65・散乱率.32の局所再配分である。広いベージュの霞の主因をAir/mistやPSFとする証拠はない。**表面由来の暖色とToneによる中間調圧縮が主因という推定**を採る。水の反射／屈折／砂の個別放射は未分離で、完全な寄与分解を達成したとはしない。水標本のmacro法線Fresnelは.02040で、実微細法線／SSRの寄与率ではない。

| C：遠景166の標本 | 生C／有効C | H（mm） | 2chartの平均p | 実coverage推定 | silhouette | application | 厚み係数 | 視線／接触 | 最終alpha |
| --- | --- | ---: | --- | ---: | ---: | ---: | ---: | --- | ---: |
| [910, 567] | 0.758／0.758 | 2.7783 | 0.800/0.000 | 0.800 | 1.000 | 1.000 | 0.918 | 1.000／1.000 | 0.73416 |
| [910, 565] | 0.887／0.305 | 3.3251 | 0.908/0.000 | 0.908 | 0.447 | 0.344 | 0.950 | 1.000／1.000 | 0.13278 |
| [910, 576] | 0.329／0.329 | 0.1702 | 0.346/0.000 | 0.346 | 0.909 | 1.000 | 0.142 | 1.000／1.000 | 0.04466 |
| [930, 600] | 0.626／0.626 | 4.8424 | 0.631/0.000 | 0.631 | 1.000 | 1.000 | 0.987 | 1.000／1.000 | 0.62267 |
| [930, 601] | 0.269／0.269 | 0.1500 | 0.272/0.000 | 0.272 | 0.061 | 1.000 | 0.126 | 1.000／1.000 | 0.00210 |
| [930, 576] | 0.295／0.295 | 0.1500 | 0.335/0.000 | 0.335 | 0.184 | 1.000 | 0.126 | 1.000／1.000 | 0.00779 |
| [950, 585] | 0.524／0.524 | 5.4761 | 0.527/0.000 | 0.527 | 1.000 | 1.000 | 0.993 | 1.000／1.000 | 0.52366 |
| [950, 579] | 0.240／0.240 | 0.1500 | 0.244/0.000 | 0.244 | 0.000 | 1.000 | 0.126 | 1.000／1.000 | 0.00000 |
| [950, 580] | 0.329／0.329 | 0.1633 | 0.332/0.000 | 0.332 | 0.630 | 1.000 | 0.137 | 1.000／1.000 | 0.02859 |

`p`は低周波補正後の各chartの二帯域union平均で、同じ面積を二度C倍しない。高密度の点はalpha≈.52〜.73を保持する一方、C≈.33の薄部はH≈.16〜.17mm、`1−exp(−900H)`≈.14となり、alpha≈.03〜.04まで低下する。C<.32では密度閾値も強く拒否する。視線と接触は表の標本で1。遠景の消失は平均coverageだけではなく、場の小Hと密度閾値にも由来する。場に高密度部分はあるが、薄部や支持のない部分もあり、Materialだけで全水際の連続した線を復元することはできない。

### 泡Material内の変更

[最終Material](../artifacts/tidal-foam-shape-flow-20261015/candidate-tex3-v2/source/tidal-cove/ShoreFoamIntegrationMaterial.cs)、[tex2との差分](../artifacts/tidal-foam-texture-20261025/material-diff-v3.patch)、[変更範囲の照合](../artifacts/tidal-foam-texture-20261025/scope-check-v3.json)。

```text
albedo = (.97, .97, .97)
Y(v) = dot(v, (.2126,.7152,.0722))
wrap = saturate((dot(normalize(N),normalize(L))+.45)/1.45)
radiance = localAlbedo × (4.5 × Y(SunEnergy) × wrap × Shadow / π + Y(Sky))
footprint = max(length(ddx(worldXZ)),length(ddy(worldXZ)))
k = lerp(2400,6000,smoothstep(.008,.035,footprint))
thicknessAlpha = 1−exp(−k×max(H,0))
alpha = silhouette × coverage × application × thicknessAlpha × facing × contact
```

SunとSkyは泡内で輝度を保って100%無彩色化した。Sun係数は1.35→4.5。固定露出で白さを確保する作者側の散乱近似で、物理的なエネルギー保存／多重散乱解は認証しない。独立したEmissionは0、Sun／影／法線への依存は残る。近景の厚い芯を不透明に近づけ、未解像の遠景の薄部は光学厚みを強める。画面footprintに連続依存し、距離でcoverageそのものを1へ増やさない。薄い縁はcoverage・H・密度閾値によって透過を残す。2chartの既存平均面積と第3帯域、Texture全sampleのLOD0〜8、最大3.2mmの起伏法線、局所AO最大25%、roughness .86、非鏡面を保持した。

流送State／Geometry／seat／接触式／primitive guard／64m・6tile／History・Pass数、海・砂・空・Air・露出、エンジン本体と26製品を変更していない。32入力のうちMaterialだけを変更し、31入力と26製品は同byte。Texture生成部分はtex2と文字列同一で、256 RGBA8／9mip／349,524bytesを保持する。EngineBuild0／componentBuild0。

### 実行と回収

[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary-v3.json)。GPU runは順番に実行した。中間で166frameまで表示したrunは診断用と修正候補の2回。別に0frameのShader拒否が1回ある。

| run | frame | Live Compile | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| near-tex2-diagnostic-v3 | 166 | 3.252秒 | 0／0 | AirのFrameTransient読出しを拒否。CPU診断へ切替、失敗原本保持 |
| near-tex3-preview | 0 | 5.809秒 | 0／0 | C#は成功、照明式の余分な閉じ括弧でShader拒否。原本保持 |
| near-tex3-preview-v2 | 166 | 4.103秒 | 0／0 | 中間166。正常終了・回収 |
| near-tex3-motion | 375 | 6.827秒 | 0／0 | 本番近景。正常終了・回収 |
| far-tex3-motion | 375 | 4.188秒 | 0／0 | 本番遠景。正常終了・回収 |

本番はどちらも`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、既存Close／Overview Camera。Live Compileの警告／エラー数と後段Shader Compileの拒否は区別する。最終2runはfailure／cleanupFailureなし、5History各376、初期CameraとHistory frame数は旧v12と一致した。

near-tex3-motionはproducer 947／947、consumer 25／25資源、live／allocation0、共有handle 9／9、consumer終了を確認。producer peak 1,000,513,808bytes、consumer peak 34,836,480bytes。MaterialはNative定義19／nodes374／resources4、最大SPIR-V 172,504bytes。
GPU stageは1080p・全frame撮影・先頭30除外345標本で中央値34.211ms／p95 52.370ms。

far-tex3-motionはproducer 947／947、consumer 25／25資源、live／allocation0、共有handle 9／9、consumer終了を確認。producer peak 1,000,513,808bytes、consumer peak 34,836,480bytes。MaterialはNative定義19／nodes374／resources4、最大SPIR-V 172,504bytes。
GPU stageは1080p・全frame撮影・先頭30除外345標本で中央値33.242ms／p95 48.028ms。

Native32／nodes4096／resources8／1MiB shaderと既存の予算上限を保持。ピーク値は正式な全所有メモリ監査ではない。通常表示の画像転送0と、要求したPNG Captureは別である。GPU stageは共有copy／Presentを含む全frame時間ではなく、速度比・安定60FPSの認証にも使わない。全旧suite／他Runtime／長期性能は追加実行していない。

診断runはFrameTransientのCapture拒否でfailed、cleanupFailureなし、producer943／943、live／allocation0、consumer終了は確認したがconsumerTeardownはnullであり、完全なconsumer回収台帳を主張しない。0frameのShader拒否は修正して別候補へ凍結し、失敗原本を上書きしていない。

### 色・遠景の可視画素・黒画素

[三列比較一覧](../artifacts/tidal-foam-texture-20261025/compare-v3/README.md)、[色計測](../artifacts/tidal-foam-texture-20261025/color-metrics-v3.json)。前工程と同じ近景166の固定領域(650,700)〜(1000,1050)・線形輝度上位25%を芯の推定値とする。乾砂は同じScene・166の遠景(1400,850)〜(1750,1000)を使い、Cameraと大気経路の差を含む。sRGB逆変換後のRec.709輝度、画素ごとのHSV Sの平均であり、厳密なalpha分離やHDR放射測定ではない。

| 候補 | 芯推定の平均RGB | 平均彩度 | 乾砂との線形輝度比 |
| --- | --- | ---: | ---: |
| near-v12-motion | (173.49, 168.71, 169.16) | 0.03390 | 1.43145 |
| near-tex2-motion | (193.75, 186.82, 177.66) | 0.08324 | 1.79160 |
| near-tex3-motion | (228.45, 228.41, 228.37) | 0.00091 | 2.78094 |

tex3は彩度≤.035、sRGB芯平均215〜240、乾砂輝度比≥2.3の目安をこの標本で満たした。Scene全体の「最も明るい非鏡面要素」や全泡画素の合格とはしない。比較5時刻の乾砂領域は旧v12／tex2／tex3でRGB完全一致した。

[遠景の可視画素代理指標](../artifacts/tidal-foam-texture-20261025/far-visibility-v3.json)は固定水際領域(900,550)〜(1750,780)で、乾砂166の線形輝度×1.45以上かつHSV彩度≤.12を数えた。全3版5時刻で同じ領域・閾値。泡の厳密IDではなく、反射等を含み得る。採用maskも比較先へ保存した。

| frame | 旧v12 | tex2 | tex3 |
| ---: | ---: | ---: | ---: |
| 99 | 30 | 1,940 | 5,356 |
| 166 | 94 | 1,204 | 4,467 |
| 232 | 16 | 1,245 | 3,493 |
| 299 | 26 | 2,035 | 5,312 |
| 365 | 42 | 2,295 | 5,539 |

[黒画素](../artifacts/tidal-foam-texture-20261025/black-pixels-v3.json)は1920×1080全画素の全RGB≤1。旧v12／tex2／tex3とも、指定5時刻×近遠で全て0。[白飛び指標](../artifacts/tidal-foam-texture-20261025/highlight-clipping-v3.json)は泡の近景／遠景比較ROIの各成分254以上を集計した。tex3は5時刻×近遠のROIで全RGB254以上0、いずれかの成分254以上も0。全画面の太陽反射のクリップとは区別する。

### 実画像の判定と次の提案

近遠の5時刻の全景、近景のnative等倍・細部、遠景の水際native等倍、実写比較を実際に閲覧した。写真とSceneのCamera・実スケール・照明・露出は同条件ではない。全375frameの連続動画レビュー・中間距離Camera移動は未実施であり、5静止時刻からちらつきの不存在や時間品質を認定しない。

| 問題 | 判定 | 観察と制限 |
| --- | --- | --- |
| A：クリーム色・白さ | 改善 | 5時刻で暖色の白からほぼ無彩色の明るい白へ変化。166の芯推定は目安内、広い白飛びはない。薄い縁には下地色が残る。99／365の広い面や299の切片では塗膜と硬い輪郭が強調される。 |
| B：砂とのコントラスト・霞 | 改善（泡との明暗差）／変化なし（霞そのもの） | 泡と砂を色と輝度で区別しやすくなった。背景のベージュの中間調、砂と浅水の見え方は保持。Air/mistに起因するという初期仮説を近景標本は支持しない。白さだけで濡れ接触や地表の写実性は改善していない。 |
| C：遠景の泡の見えにくさ | 改善（視認性） | 5時刻すべてで水際の白い筋／小片が明瞭になった。可視画素代理指標は全時刻で増加。新たな黒点や白帯の反復は5静止時刻で認めないが、既存の断続した切片・角張った小片は残る。ちらつきの不存在や自然な時間変化は静止画から判定できない。 |

霞については、泡外の表面とトーン圧縮が主因という診断に基づき、今回のScene設定は保持した。次にユーザーがシーン全体の改善を選ぶ場合は、まず同じ166の表面HDR・水の反射／屈折・Tone後を分離して確認し、水面の反射と下地の明暗配分、濡れた砂の色／粗さ、露出／Toneの方針を選ぶことを提案する。Airを一律に薄くする変更を既定にせず、今回のMaterial工程へ混ぜない。

残る問題は、平板な塗膜、厚い芯・巻いた先端・濡れ接触、流送場の薄い帯と支持欠落による遠景の断続、微細孔と画素以下の連続時間品質。Materialの変更だけで場／Geometryの不足は解消しない。次工程は保存画像で優先順位を決め、必要なら明示した別範囲で場・Geometryの支持と厚い先端を扱う。明るさで形の粗さや白板感が見えやすくなった箇所もあり、写実の総合改善・画質受理とはしない。

新規runの余剰PNGだけを整理し、比較用の99／166／232／299／365と中間166を保持した。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v3.json)。旧run／候補は保持、GIFは作成していない。

## v4 工程

2026-10-25。[v4作業指示書](tidal-foam-texture-lighting-workorder-v4.md)を実行した。最終候補は`candidate-tex4-v3`、Source集約SHAは`d80e5554aa9e4ce4eba52cfd94dcf34081dbf8760c2c2c5dd8b484da0e41fe51`。実装・指定撮影・比較・最小確認を完了。画質・写実・時間品質は未受理。git commit／branch操作なし、EngineBuild0／componentBuild0。下記の画質判定は実行成功と区別する。

### 前縁の診断：場・支持・Materialの切り分け

[詳細61点×2時刻の表](../artifacts/tidal-foam-texture-20261025/diagnosis-before-implementation-v4.md)、[全数値](../artifacts/tidal-foam-texture-20261025/front-diagnostic-v4.json)。水深6mmの最岸側交点を前縁とし、X=-2.98〜-.02mの61点を約4.93cm間隔で調べた。各点で前後24cm（-.18〜+.06m、13位置）の最大alphaを採った。166は保存済み実GPU Atlas／tile5を再利用し、232はv3同候補の診断runで取得した。C/Hは実GPU場、支持は実三角形のXZ内外検査、alphaは既存MaterialのCPU再構成でv3の光学係数へ補正した推定である。GPU quad微分／実Depthによる遮蔽／実影の直接読出しではない。表の分類はalpha<.12を弱い寄与とし、C<.4またはH<.3mmの場不足を優先した主分類で、全域への証明ではない。

| 遠景frame | 寄与あり | 場C/H不足 | 支持欠落 | Material減衰 |
| ---: | ---: | ---: | ---: | ---: |
| 166 | 21 | 40 | 0 | 0 |
| 232 | 55 | 2 | 0 | 4 |

![166前縁のC/Hとalpha](../artifacts/tidal-foam-texture-20261025/compare-v4/front-diagnostic-166.png)

![232前縁のC/Hとalpha](../artifacts/tidal-foam-texture-20261025/compare-v4/front-diagnostic-232.png)

[166の実画面上の位置](../artifacts/tidal-foam-texture-20261025/compare-v4/front-diagnostic-166-positions.png)／[232の位置](../artifacts/tidal-foam-texture-20261025/compare-v4/front-diagnostic-232-positions.png)。別保存の`positions-4x`はnearestの4倍表示であり、native近景の代用ではない。

166では場不足が多く、出生の目標`0.90×network`が谷へ十分なC/Mを供給しないことが前縁の断続を生む。232では場が厚く、多くの点が既に寄与し、一部はMaterial減衰である。支持を失ったと分類された点はこの標本で0。Geometryの支持閾値を緩める根拠は得られなかったため、支持・傾斜／深さ・primitive guard・seat／接触を維持した。支持ありは画面上で必ず見えることや自然な連続線を保証しない。

全幅の補足診断も保存GPU Atlasから行った。X=-31.5〜31.5mを65点（間隔.984375m、領域端各.5mを除く）とし、同じ前縁・帯を使う。Geometryは既存sourceの共有knot／傾斜・深さguard／profileをCPU再構成したもので、全6tileを直接GPU Captureしたわけではない。実tile5の9標本で位置誤差最大は166で2.71e-7m未満、232で2.64e-7m未満。alphaは局所三角形と隣接pixelのCPU近似。画面外／局所pixel未交差をMaterial拒否と混同しない。

| 遠景frame | 寄与あり | 場C/H不足 | 支持guardによる欠落 | Material減衰 | 画面外／局所pixel未交差 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 166 | 26 | 29 | 1 | 9 | 0 |
| 232 | 25 | 33 | 2 | 4 | 1 |

![166全幅の前縁](../artifacts/tidal-foam-texture-20261025/compare-v4/front-fullshore-166.png)

![232全幅の前縁](../artifacts/tidal-foam-texture-20261025/compare-v4/front-fullshore-232.png)

[全幅の全65点表](../artifacts/tidal-foam-texture-20261025/front-fullshore-diagnostic-v4.md)、[全数値](../artifacts/tidal-foam-texture-20261025/front-fullshore-diagnostic-v4.json)。全幅では1／2点の支持欠落もあり、局所tile5の0点を全水際へ一般化しない。主因は場不足だが、Material減衰と急な／深い面に対する既存支持guardも残る。guardを弱めて幕や接触破綻を復活させる変更は採らず、Geometryは維持した。これは全幅の自然な連続線の達成を認証する結果ではない。

### 変更ファイルと式

[差分](../artifacts/tidal-foam-texture-20261025/source-diff-v4-final.patch)、[入力／上限／数値照合](../artifacts/tidal-foam-texture-20261025/scope-check-v4.json)。変更は作者側の`ShoreFoamIntegrationMaterial.cs`と`ShoreFoamIntegrationAuthoring.cs`の2入力。v3の残る30入力と26製品は同byte。`ShoreFoamIntegrationGeometry.cs`に加えAuthoring内のGeometry生成部分、共通Hのprofile式も文字列同一である。

Materialはcoverageの幾何AAと光学厚みを分けた。各帯域の高さ`h`（RまたはB）、目標`p`、閾値`t=1-p`、差`δ=h-t`に対して次を使う。

```text
幾何coverage = smoothstep(t-AA,t+AA,h)
局所厚みalpha = .15 + .85 × smoothstep(0,.20,δ)
帯域alpha = 幾何coverage × 局所厚みalpha
薄膜 = .025 × smoothstep(-.12,-.02,δ) × (1-smoothstep(-.02,.02,δ))
AA = max(.012,.5×(|ddx(h)|+|ddy(h)|))
```

厚み遷移幅.20はAAとは独立した高さ空間の幅。流送chartとTextureの局所勾配により世界幅が変わるため、全縁で固定mm幅とはしない。未解像時はrank高さを一様とした上式の積分平均へ戻す（p≥.20なら`.15p+.85(p-.10)`）。薄膜平均を近似加算し、2帯域と2chartを既存のunionで混ぜる。mip・rank相関を含む厳密な面積／放射保存の認証ではない。

Aの第3帯域は約3cmの小泡を縁・孔に低alphaで残し、既存fine sampleのAに約5.7cmの大きめの気泡を接続した。中心を最大26%透過させ、約3cm側の中心は最大16%透過、小泡の外側は最大.07の低alpha。小泡はLOD .5〜3、大泡は1.5〜4で平均へ戻す。未解像の大泡の平均減衰は`.065×rawCoverage`の近似で、点の配置は既存の整数hash/Worleyと流送chartに従う。規則格子を画面へ直接置かない。

albedoは厚みcoverage、H、R、G、Aで変化する。薄部最大10%、小Hの薄部最大4.5%、Rの低い部分最大12%の減光、Gは±4%、大泡中心は最大8%、小泡中心は最大5.5%の減光と小さなrimを加えた。既存の局所AO最大25%、最大3.2mmの起伏Normal、無彩色Sun/Sky・Sun係数4.5、albedo基準.97、roughness .86、Emission0、全sampleのLOD0〜8を保持した。遠景の小Hへのk2400〜6000のfootprint補正も保持する。

出生は既存の水深増分・浅水・深度勾配による供給機会`source`と排水を保持し、目標と出生厚みだけ変更した。

```text
旧birth = max(.90×network - survival.C,0) × (1-exp(-8×source×dt))
新birth = max(max(.42,.90×network) - survival.C,0) × (1-exp(-8×source×dt))
旧M追加 = birth × (.002+.010×smoothstep(.55,.95,network)^2)
新M追加 = birth × (.0025+.0095×smoothstep(.55,.95,network)^2)
```

谷にもC/Mを供給しつつ、networkによる大小の濃淡を残す。0.42〜0.90の目標、出生厚み2.5〜12mmで、既存Stateの`M≤.022C`に収める。冷起動・Pause・dt／有界性guard、輸送・排水、二chart、全域共通epoch、Atlas形式、全水際64m／6tileには同じ式を使う。Camera分岐や中央だけの補正はない。ただし全64m・全時刻の可視連続性を今回の標本だけで認証しない。

### 実行・上限・回収

[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary-v4.json)。GPUは逐次実行。中間166は近景初版・遠景初版・近景修正版の合計3runで打ち切った。別に指示された232の実GPU診断を1run行った（166の診断は既存出力再利用）。初版は白面を増やしすぎたため残し、下限.68→.55・出生最小厚み4→2.5mmへ下げ、大小の気泡と内部減光を調整したv2で指定名の本番を撮影した。

その本番5時刻で近景の白面化という具体的な退行を確認した。`near-tex4-motion`／`far-tex4-motion`は正常実行でも画質不採用として原本を保持し、[退行版の比較と数値](../artifacts/tidal-foam-texture-20261025/compare-v4-rejected-v2/README.md)へ分けた。原因は`.55+.35network`が既存networkの中密度部まで底上げしたこと。式1箇所を`max(.42,.90network)`に絞り、高密度部への追加出生を除去したv3を、**追加の中間撮影なしで近遠各375frame、一度だけ原因修正確認**した。本指示の予定2本に対し375frameは計4runになったことを明記する。合格を探す追加撮影はここで終了した。旧runの上書き・移動はない。最終比較列は`near-tex4-motion-v3`／`far-tex4-motion-v3`で、元の指定名と区別する。

| run | frame | Compile秒 | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| near-tex4-motion | 375 | 3.148 | 0／0 | 正常終了・回収 |
| far-tex4-motion | 375 | 4.093 | 0／0 | 正常終了・回収 |
| far-tex3-diagnostic232-v4 | 232 | 3.488 | 0／0 | 正常終了・回収 |
| near-tex4-preview | 166 | 3.340 | 0／0 | 正常終了・回収 |
| far-tex4-preview | 166 | 3.688 | 0／0 | 正常終了・回収 |
| near-tex4-preview-v2 | 166 | 3.566 | 0／0 | 正常終了・回収 |
| near-tex4-motion-v3 | 375 | 3.092 | 0／0 | 正常終了・回収 |
| far-tex4-motion-v3 | 375 | 3.798 | 0／0 | 正常終了・回収 |

本番と原因修正確認は全て`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、既存Close／Overview。最終2runのfailure／cleanupFailureなし、375GPU完了／Present、5History各376、初期CameraとHistory frame数は旧v12と一致した。エンジン製品26個は再利用し再Buildなし。

near-tex4-motion-v3：producer 949／949、consumer 25／25、live／allocation0、共有handle 9／9、consumer終了確認。peakはproducer 1,008,902,416bytes／consumer 34,836,480bytes。Material Native19／nodes374／resources4、最大SPIR-V 177,240bytes。GPU stage中央値35.564／p95 45.219ms。

far-tex4-motion-v3：producer 949／949、consumer 25／25、live／allocation0、共有handle 9／9、consumer終了確認。peakはproducer 1,008,902,416bytes／consumer 34,836,480bytes。Material Native19／nodes374／resources4、最大SPIR-V 177,240bytes。GPU stage中央値34.978／p95 51.110ms。

Native32／nodes4096／resources8／1MiB shaderと全予算を保持し、29作者Pass・5Historyはv3と同数。Stateは新fixtureを追加せず、既存の有界性NaN guardとfull-output-domain GPU検査、正常完走、最終AtlasのC/M/age moment・速度の有界性、最終tile5全64,512頂点の有限性を確認した。Geometry生成とguardは同byte。最終CaptureのCPU集計は全375frameの全Atlasを読出した監査とは区別する。

GPU stageは1080p・全frame PNG撮影、先頭30除外345標本。共有copy／Presentを含む全frame時間ではなく、旧runとの同条件の速度比でもない。安定60FPSは未認証。全旧suite／他Runtime／長期性能は指示どおり追加していない。

### 色・前縁の連続性・黒画素と白飛び

[三列比較](../artifacts/tidal-foam-texture-20261025/compare-v4/README.md)、[色計測](../artifacts/tidal-foam-texture-20261025/color-metrics-v4.json)。v3と同じ近景166の固定ROI(650,700)〜(1000,1050)の線形輝度上位25%を芯推定とした。乾砂は遠景166の(1400,850)〜(1750,1000)。Camera・大気経路の差があり、厳密alpha分離やHDR測光ではない。sRGB逆変換後のRec.709輝度と画素HSV彩度を使う。

| 候補 | 芯推定の平均RGB | 平均彩度 | 乾砂の線形輝度比 |
| --- | --- | ---: | ---: |
| 旧v12 | (173.49, 168.71, 169.16) | 0.03390 | 1.43145 |
| tex3 | (228.45, 228.41, 228.37) | 0.00091 | 2.78094 |
| tex4 | (230.24, 230.24, 230.25) | 0.00052 | 2.83084 |

乾砂の指定ROIは三者5時刻でRGB完全一致。芯の白さの目安（平均215〜240、彩度≤.035、乾砂比≥2.3）を今回の標本でも保持した。広い白面の自然さの合格を意味しない。

[遠景の可視画素代理](../artifacts/tidal-foam-texture-20261025/far-visibility-v4.json)はv3と同じ固定ROI(900,550)〜(1750,780)、乾砂線形輝度×1.45以上、HSV彩度≤.12を使う。

| frame | 旧v12 | tex3 | tex4 |
| ---: | ---: | ---: | ---: |
| 99 | 30 | 5356 | 8080 |
| 166 | 94 | 4467 | 6669 |
| 232 | 16 | 3493 | 4570 |
| 299 | 26 | 5312 | 7869 |
| 365 | 42 | 5539 | 8892 |

[前縁の連続性代理](../artifacts/tidal-foam-texture-20261025/front-continuity-v4.json)はv3の最岸側の低彩度明画素から共通曲線を作り、欠落列を線形補間。右水際X900〜1750pxを5px間隔171点、曲線前後16px／左右2pxの帯で三者に同じ閾値を使う。最長途切れは欠落標本数×5のスクリーン投影pxで、world長でも厳密な連結成分でもない。帯内の後方泡や反射が混じり得る。色付きmaskを比較先に保存した。

| frame | 可視率：旧v12／tex3／tex4 | 最長途切れpx：旧v12／tex3／tex4 |
| ---: | --- | --- |
| 99 | 4.68%／77.19%／86.55% | 680／85／50 |
| 166 | 7.02%／76.02%／84.80% | 640／65／65 |
| 232 | 1.75%／76.02%／81.29% | 795／50／40 |
| 299 | 1.75%／82.46%／87.72% | 820／50／50 |
| 365 | 3.51%／87.13%／95.91% | 660／50／15 |

[黒画素](../artifacts/tidal-foam-texture-20261025/black-pixels-v4.json)は全1920×1080の全RGB≤1。旧v12／tex3／tex4は指定5時刻×近遠すべて0。[白飛び](../artifacts/tidal-foam-texture-20261025/highlight-clipping-v4.json)はv3同ROIのいずれかの成分254以上を数え、tex4は5時刻×近遠すべて0。全画面の太陽反射とは区別する。

### 実画像の判定と残務

近遠の全景5時刻、近景のnative等倍と細部、遠景の水際native等倍、実写比較を閲覧した。実写とCamera・照明・露出・スケールは一致しない。指定750frameは全frame撮影したが連続動画としての全frame視聴や中間距離移動は行っていない。ちらつきが無いこと、時間品質・写実の合格を静止比較から宣言しない。

| 問題 | 判定 | 実画像の観察と制限 |
| --- | --- | --- |
| 1：縁の半透明・切り絵感 | 改善（局所） | 299の孔縁・166の網の周囲に灰色の薄部と柔らかい移行が増え、硬い白い切り抜きが一部弱まった。ただし場の外縁の密度iso、角張った輪郭・段差、広い白面は残る。切り絵感の解消という全体目標は未達。 |
| 2：内部の濃淡・大小気泡 | 変化なし（総合） | 166／299の薄部には細かな濃淡・孔の縁の変化があるが、厚い白芯と薄膜の立体差や独立した大小気泡としては弱い。99／365の密な面はなお一様で、365にはv3より白面が増える局所悪化もある。初版本番の白板化を減らしたことだけで改善と数えない。 |
| 3：遠景で途切れずにつながる前縁 | 改善（連続性） | 5時刻で白い点の間を埋める細い筋が増え、特に99／365で線として追いやすい。171点の可視率は全時刻で増加した。一方、166／299の最長途切れは短縮せず、232の断続・粗い支持格子に沿う角片・幅の太い区間も残る。全水際が自然につながる目標を満たしたとは認定しない。 |

v4の3目標の全面達成には至らない。最終候補は比較用の保存候補として保持し、画質採用はしない。次は保存画像の166／365を基準に、追加した連続成分が輸送・圧縮・残留で白面になる原因を出生／排水と光学平均へ分け、前縁を維持しながら後方に均一な白膜を残さない量・寿命を設計する。実写の厚い芯・巻いた先端と濡れ接触、独立した大小気泡、中間距離と連続時間のちらつきは別途確認が必要。支持guardを弱める変更は既定にせず、急な面の支持欠落は安全なseat表現と併せて扱う。追加の合格探しの撮影は行っていない。

新規runの余剰PNG 740枚／1,066,360,542bytesを整理した。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v4.json)。本番は99／166／232／299／365、中間は166、診断は232だけを保持し、旧run／旧候補は変更していない。GIFは作成していない。

退行版・中間runの先行整理は[別記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v4-rejected-v2.json)に保持した。peakメモリには要求したPNG／最終Tensor Captureのstaging等を含み、正式な全所有メモリ監査ではない。通常表示の画像readback／CPU転送0と、制作のために要求したCaptureを区別する。

## v5 工程

2026-10-25。[v5作業指示書](tidal-foam-texture-lighting-workorder-v5.md)の実装・近遠各375frameの本番・指定比較・最小確認を実施。最終保存候補は`candidate-tex5-v4`、Source SHAは`9a806230826623f578bc306e1cdb06aa872dcf06c2358526118891e8378140de`。画質の3目標の達成度は下記に分けて記録し、画質・写実・連続時間品質は未受理とする。git commit／branch操作なし。EngineBuild0／componentBuild0。

### 実装前の原因診断

[診断の説明](../artifacts/tidal-foam-texture-20261025/diagnosis-before-implementation-v5.md)、[場・支持・投影幅](../artifacts/tidal-foam-texture-20261025/front-field-diagnostic-v5.json)、[輝度profile](../artifacts/tidal-foam-texture-20261025/front-luminance-v5-before.json)。最終v4の166／232で右水際の共通曲線に沿い、x900〜1750pxの851列を調べた。前後16pxの最大線形輝度が共通乾砂×1.45に届かない連続区間を途切れとする。166は17区間・最長64px、232は23区間・46px。可視列の低彩度明画素の縦列総数の中央値は7／6px。可視なのに1画素以下の列も51／34列あり、局所的な未解像はあるが、すべての点線をsubpixelだけでは説明できない。

最終v4を232まで診断再生した。166／232のPNGは以前の最終v4とSHA一致。実GPU Atlasとtile5の支持を、水深6mmの最岸側交点に沿う局所61点で調べたところ、232は全点でC/H・支持があり、閾値以上の帯の投影幅も1pxを超えた。Texture閾値・接触／遮蔽等の残因は直接分離できていない。166の最終v4の場は未保存だったため、出生下限.55の中間v4を補助標本にした（場不足33／残因28）。これを下限.42の最終v4のC/H測定へ読み替えない。166の最終v4場、GPU quad微分・実Depth遮蔽の直接読出しは未実施であり、原因の完全な分類は未完了。全64mの可視性の認証でもない。

白面については、年齢がMaterialのpackingに使われず、C=1ではband target=1となって孔が閉じる構造を確認した。出生下限.42はnetworkの谷も供給するため撤去したが、その寄与量だけを独立比較した実験ではない。

### 変更した式と入力

[最終差分](../artifacts/tidal-foam-texture-20261025/source-diff-v5-final.patch)、[凍結receipt](../artifacts/tidal-foam-texture-20261025/candidate-tex5-v4-receipt.json)。変更は作者側の`ShoreFoamIntegrationMaterial.cs`と`ShoreFoamIntegrationAuthoring.cs`。残る30入力と26runtime製品は最終v4と同byte。エンジン・既存Geometry生成／支持／primitive guard／seat・接触検査／共通H profile・State形式／2chart／epoch・64m／6tileは保持した。

年齢は`age=ageM/max(M,1e-8)`、chartへ渡す合計packingを`min(C,.90)×(1-.48 smoothstep(.30,1.80,age))`とする。古い泡は同じCでも最大.52倍へ減り、若い泡の密さを残す。二つのchartへの分配・条件付きunion、半透明縁・薄膜・大小気泡・厚みalphaと従来の未解像平均を再利用する。低周波の微小補正とband間相関があるため、実画素のcoverageや放射の厳密な上限／保存則を認証したものではない。

外形は既存TextureのAを1.8m周期で2chartから読む。3cell成分なので変形前の主スケールは約.6m。`Ceff′=saturate(Ceff+.52(n-.5)edge(Ceff)confidence resolve)`、`edge=1-smoothstep(.04,.30,abs(Ceff-.32))`。芯と空の場には寄与せず、既存chartの流送・伸びに従う。新Texture／flow mapは0。実world footprint .025〜.09mで揺らぎを0平均へ戻す。全sampleはLOD0〜8、信頼度不良のchartは平均へ戻す。支持外へ新たなGeometryや厚みは作れない。

未解像の輪郭は、既存smoothstepと`clamp(.5+(Ceff′-.32)/max(2 fwidth(Ceff′),.0001),0,1)`をworld footprint .008〜.035mで混合する。局所線形のbox積分に基づくalphaの近似であり、Textureのrank・mip相関や2次元の厳密な面積保存は未認証。Emission0、無彩色Sun/Sky、albedo .97、Sun係数4.5・砂／水／空／Air／露出は保持する。

出生の前縁帯は`B=smoothstep(.0005,.002,depth)×(1-smoothstep(.10,.18,depth/max(|grad depth|,.02)))`。局所平面の距離近似で、幅10〜18cmを狙うが、曲率・非一様Atlas・勾配下限により実帯幅を厳密固定しない。既存wetting doseと`B×smoothstep(.002,.06,(depth-oldDepth)/dt)`の大きい方をsourceに使い、`birth=max(max(.62B,.90network)-survival.C,0)×(1-exp(-8 source dt))`。全域の.42下限はない。新生Mは既存2.5〜12mmの式、age momentへの新生加算は0。輸送・排水・dt／Pause／cold／有界性guardは保持。Camera分岐も中央だけの補正もない。

### 実行と制限

中間撮影は合計3run。最終v4の232診断を1runと数え、近景166を独立再生せず近景365run中の166／365で兼ね、最後に遠景166を1run撮影した。指定された短い確認より診断を232まで延ばした理由は、最終v4の232の場が未保存だったため。GPUは常に逐次実行した。別に、撮影前の失敗が2回ある。初版はNative33となって既存32上限で拒否、v2はFloat2を既存Float4専用成分取得へ渡してCompileエラー2。どちらも0frameで原本保持。前縁帯を既存Source関数のFloat4第2成分へまとめ、上限と再利用APIへ収めた。

中間v3は近365／遠166を完走したが、遠景の太い白板を確認した。前縁目標.82→.62、帯内継続供給2→1/s、外側22→18cmへ絞り、外形揺らぎ.30→.52・適用幅.22→.30へ変更したv4を、追加の中間撮影なしで本番へ進めた。中間版を最終版の証拠に混ぜない。本番は近遠各1回だけ、`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、Close／Overview、実1920×1080。

| run | frame | Compile秒 | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| far-tex4-diagnostic232-v5 | 232 | 2.735 | 0／0 | 正常終了・回収 |
| near-tex5-preview | 0 | 2.242 | 0／0 | 失敗原本保持 |
| near-tex5-preview-v2 | 0 | 1.935 | 0／2 | 失敗原本保持 |
| near-tex5-preview-v3 | 365 | 1.944 | 0／0 | 正常終了・回収 |
| far-tex5-preview | 166 | 2.187 | 0／0 | 正常終了・回収 |
| near-tex5-motion | 375 | 2.294 | 0／0 | 正常終了・回収 |
| far-tex5-motion | 375 | 1.976 | 0／0 | 正常終了・回収 |

[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary-v5.json)、[入力／上限／場の確認](../artifacts/tidal-foam-texture-20261025/scope-check-v5.json)。本番2runは375GPU完了／375Present、failure／cleanupFailureなし、5History各376、初期CameraとHistory frame数はv12と一致。29Pass／5History、Native32／nodes4096／resources8／1MiB shaderを保持。MaterialはNative21／387nodes／4resources、場はNative32。最大SPIR-Vは967616bytes。

本番のproducerは近遠とも949／949、consumer25／25、live／allocation0、共有handle9／9、consumer終了確認。producer peakは近1008902416／遠1008902416bytes。要求したPNG／Tensor Capture等のstagingを含み、正式な全所有メモリ監査ではない。通常表示と制作Captureを区別する。

場の既存NaN guard・full-output-domain GPU検査と完走を確認。最終AtlasのC有界、M≤.022C、ageM≤64M、速度有界、全成分有限と最終tile5全64,512頂点の有限性を集計した。全375frameの全AtlasをCPUで監査したものではない。新しいfixture、全旧suite、他Runtime、長期性能は追加していない。

GPU stageは先頭30除外345標本の中央値近38.689／遠37.549ms、p95近46.464／遠52.134ms。1080p全frame PNG撮影を伴い、共有copy／Presentを含む全frame時間ではない。速度比・60FPSは未認証。

### 比較と数値

[三列比較の全索引](../artifacts/tidal-foam-texture-20261025/compare-v5/README.md)。旧v12｜最終tex4｜最終tex5で指定5時刻の近遠全景・近景等倍／細部・遠景水際等倍を保存した。実写比較も保存。芯の色・砂比は従来と同じ近166のROI(650,700)〜(1000,1050)の線形輝度上位25%、乾砂は遠166の(1400,850)〜(1750,1000)。厳密alpha分離・同光路のHDR測光ではない。

| 候補 | 芯推定RGB | 彩度 | 乾砂線形輝度比 |
| --- | --- | ---: | ---: |
| near-v12-motion | 173.49, 168.71, 169.16 | 0.03390 | 1.43145 |
| near-tex4-motion-v3 | 230.24, 230.24, 230.25 | 0.00052 | 2.83084 |
| near-tex5-motion | 212.99, 212.03, 211.04 | 0.00999 | 2.36924 |

[色](../artifacts/tidal-foam-texture-20261025/color-metrics-v5.json)。最終tex5の指定5時刻×近遠の全RGB≤1の黒画素は0、同じ比較ROIのいずれかの成分254以上は0。[黒画素](../artifacts/tidal-foam-texture-20261025/black-pixels-v5.json)／[白飛び](../artifacts/tidal-foam-texture-20261025/highlight-clipping-v5.json)。乾砂ROIは三者5時刻で完全一致。

白面率は芯に近いsRGB215相当の線形輝度以上・彩度≤.035の画素率。候補ごとの閾値合わせはしない。近景の共通細部ROIを用い、99だけ泡が左上にあるため(0,200)〜(350,550)、他は上記ROI。泡IDや均一白板の連結面積そのものではない。[白面率](../artifacts/tidal-foam-texture-20261025/white-area-v5.json)。

| frame | tex3 | tex4 | tex5 |
| ---: | ---: | ---: | ---: |
| 99 | 42.67% | 40.67% | 24.47% |
| 166 | 29.85% | 39.75% | 12.21% |
| 232 | 9.33% | 5.50% | 0.64% |
| 299 | 23.55% | 19.73% | 19.68% |
| 365 | 39.10% | 64.38% | 20.88% |

遠景可視画素と171点の連続性はv4と同じROI・曲線・閾値・5px間隔。前縁profileは同じ曲線の851列を1pxごとに調べた別の指標。可視率は前後16px／左右2px、profileは前後16px／同じ1列。途切れの数は低輝度の連続列の区間数で両端も含むため、ほぼ全域が暗い旧v12で数が少なくても良いとは解釈しない。後方泡や反射を含み得る代理であり、厳密接続・world距離・全64mの認証ではない。

| frame | 可視画素：旧v12／tex4／tex5 | 171点可視率：旧v12／tex4／tex5 | 最長途切れpx：旧v12／tex4／tex5 | profile途切れ数：旧v12／tex4／tex5 |
| ---: | --- | --- | --- | --- |
| 99 | 30／8080／6389 | 4.68%／86.55%／76.61% | 680／50／70 | 10／20／19 |
| 166 | 94／6669／6171 | 7.02%／84.80%／84.21% | 640／65／65 | 11／17／16 |
| 232 | 16／4570／4282 | 1.75%／81.29%／76.02% | 795／40／55 | 5／23／21 |
| 299 | 26／7869／6791 | 1.75%／87.72%／81.29% | 820／50／70 | 4／19／16 |
| 365 | 42／8892／8811 | 3.51%／95.91%／95.91% | 660／15／20 | 6／29／24 |

[可視画素](../artifacts/tidal-foam-texture-20261025/far-visibility-v5.json)／[171点の連続性](../artifacts/tidal-foam-texture-20261025/front-continuity-v5.json)／[輝度profile](../artifacts/tidal-foam-texture-20261025/front-luminance-v5.json)。profileの狭帯±2pxと明画素の縦列数も保存した。

### 実画像の判定・残務

最終本番の近遠全景5時刻、近景のnative等倍と細部、遠景の水際等倍、既存実写との比較を閲覧した。比較基準は最終tex4。旧v12は履歴列として併記する。連続750frameの全視聴・中間距離Camera移動は行っていない。

| 問題 | 判定 | 観察と制限 |
| --- | --- | --- |
| 1：外形の不規則化 | 変化なし | 99の周囲の小片、166／299の細い孔縁には欠けと薄部が増えた。ただし166の大きな湾と365の房状の外形はなお滑らかな曲線で、指状の突起・深く入り込む湾へ崩れたとは言えない。299の角張った切片・直線も残る。微細な変化だけで主目標の改善としない。 |
| 2：広すぎる白い面の抑制 | 改善 | 365の手前の白板が網へ戻り、166／99も孔と下地の露出が増えた。白面率は5時刻で低下し、365は64.38→20.88%。ただし若い前縁や299には広い白面・塗膜が残り、232の薄部は弱くなりすぎた。166の芯推定RGBは約230→(212.99,212.03,211.04)へ下がり、215〜240の従来目安を下回る。白面率の低下を白さ・写実の全面改善とは扱わない。 |
| 3：遠景の前縁の連続性 | 悪化 | 166中央や232右端には太くつながる区間がある一方、99／232／299の細部は弱まり、角片と太い白い区間も残った。171点の可視率は4時刻で低下、365は同率。最長途切れは166が65pxのまま、他4時刻で増えた。851列profileの途切れ数は減ったが、長い欠落が増えた結果でもあり連続性の改善とは数えない。自然な明るい線を5時刻で維持する目標は未達。 |

最終候補は画質不採用として保存。大きく滑らかな外形・角片、太い白い前縁、芯の減光、遠景の長い欠落、厚い芯／濡れ接触・時間品質が残る。次は最終166／232で場・接触・Textureの寄与を同時に分離し、若い前縁の光学量を保ったまま後方だけを多孔化する設計と、支持内で外形の湾を広げる設計を見直す。上限・Geometry guardを弱めず、追加の合格探しの撮影はしない。

全750frameは撮影したが、指定5静止時刻の比較を全frame連続視聴や中間距離Camera移動の検証へ読み替えない。ちらつきの不存在・時間品質・写実品質は未認証。全水際64mには同じ規則を適用するが、全時刻・全域の自然な見え方は今回の局所診断と2Cameraで認証しない。

比較用frame以外の今回のPNG1498枚／2192976595bytesを整理。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v5.json)。本番は99／166／232／299／365、近景中間は166／365、遠景中間は166、診断は166／232を保持した。旧候補／旧runは変更せず、撮影前の失敗原本も保持。GIFは作成していない。

## v6 工程（統合と保存点）

2026-10-25。[v6作業指示書](tidal-foam-texture-lighting-workorder-v6.md)を実行した。**保存点には`candidate-tex4-v3`を採用**する。統合を試した最終`candidate-tex6-v4`は白面を抑えた一方、修正後も遠景前縁の小さい退行が残ったため、指示書の代替条件を適用した。tex6を画質採用したという意味ではない。[採否の記録](../artifacts/tidal-foam-texture-20261025/selection-v6.json)。砕波の頭の白波は次工程とし、今回は変更しない。

保存点のSource SHAは`d80e5554aa9e4ce4eba52cfd94dcf34081dbf8760c2c2c5dd8b484da0e41fe51`、比較したtex6最終Source SHAは`fc95538712c680293fa523a049b55f2afaf615bac56b1492b01d9d2d03e0e492`。branchは`codex/tidal-foam-texture`、基点は`codex/learning-walk-experiment`の`a701ed0`。保存点commitは本節を含む単一commitであり、そのhash・commit後の`git status --short`・`git show --stat`は[Git記録](../artifacts/tidal-foam-texture-20261025/git-checkpoint-v6.json)へ作成後に保存する。pushは行わない。

### 統合候補と1回の原因修正

tex4-v3を複製し、tex5から次の年齢packingだけを取り込んだ。場のAuthoring、Geometry・支持・seat／接触・primitive guard、共通H、State形式・epoch、全64m／6tileをtex4と同byteで保持した。tex5の外形noise、未解像輪郭のbox積分への切替、前縁帯の出生・継続供給は取り込んでいない。tex4の出生下限`.42`もそのまま残す。

```text
age = ageM / max(M, 1e-8)
agedPacking = min(C, .90) × (1 − .48 × smoothstep(.30, 1.80, age))
```

2chartへの既存分配と条件付きunionを使い、年齢はcoverageに適用する。色・起伏法線・Sun／Sky照明は元のpackingから計算した。Emission0、albedo基準.97、Sun係数4.5、海・砂・空・Air・露出を保持した。それでも最初の中間`near-tex6-preview`の166では芯推定RGBが約211.53／210.42／209.26まで低下した。新しいcoverage閾値が局所厚みの閾値も動かし、残存部分まで薄くすることを原因と判断した。

許された1回の画質原因修正として、占有を決める閾値だけを年齢で動かし、残った部分の厚みalphaはtex4の閾値で評価した。未解像平均も、元の厚み関数の積分を新しい占有区間に限定して求めた。mip・rank・2chartの相関を含む厳密な放射保存の認証ではない。追加の中間撮影は行っていない。[最終差分](../artifacts/tidal-foam-texture-20261025/source-diff-v6-final.patch)。

撮影前に2件の失敗を保持した。`candidate-tex6-v2`はnullable構造体を既存APIへ渡してCS0411、`candidate-tex6-v3`は展開した積分式がNative式の入れ子上限で拒否された。前者は`.Value`、後者は積分関数を短いNativeへ分けて修正し、上限を維持した。どちらも0frameで、画質の追加修正・中間撮影としては数えない。失敗原本を上書きしないため、成功した本番名には`-v4`を付けた。比較scriptのrun名の参照誤りも保存PNGだけで修正して再集計し、GPU再撮影はしていない。

### 実行・上限・回収

GPUは全て逐次実行した。中間は近景365frameの1runで166／365を兼ねた。本番は`near-tex6-motion-v4`（Close）と`far-tex6-motion-v4`（Overview）を各1回、`-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera -Profile`、実1920×1080で実行した。[実行集約](../artifacts/tidal-foam-texture-20261025/run-summary-v6.json)。

| run | frame | Live Compile秒 | 警告／エラー | 結果 |
| --- | ---: | ---: | --- | --- |
| near-tex6-preview | 365 | 2.811 | 0／0 | 正常終了・回収 |
| near-tex6-motion-v4 | 375 | 2.321 | 0／0 | 正常終了・回収 |
| far-tex6-motion-v4 | 375 | 2.403 | 0／0 | 正常終了・回収 |
| assets-v6-smoke | 64 | 2.741 | 0／0 | tex4保存点を直接読込・正常終了・回収 |

tex6本番は両方375GPU完了／375Present、failure／cleanupFailureなし、5History各376、初期CameraとHistory frame数は旧v12と一致した。各runでproducer947／947、consumer25／25、live／allocation0、共有handle9／9、consumer終了を確認した。要求したPNG Captureと通常表示の画像転送を区別する。producer peakは各1,000,513,808bytes、consumer peakは34,836,480bytesであり、正式な全所有メモリ監査ではない。

tex4に対する変更入力はMaterial1件のみ、残る31入力と26製品は同byte。EngineBuild0／componentBuild0。29Pass／5History、Native32／nodes4096／resources8／1MiB shaderの既存上限を保持した。最終MaterialはNative21／551nodes／4resources、全shaderの最大SPIR-Vは967,616bytes。既存NaN guard・full-output-domain GPU検査と正常完走を確認したが、今回は追加のAtlas／Geometry Capture、全frame場のCPU監査、新fixture、全旧suite、他Runtimeは実行していない。

near-tex6-motion-v4のGPU stageは先頭30除外345標本、中央値37.559ms／p95 48.818ms。
far-tex6-motion-v4のGPU stageは先頭30除外345標本、中央値38.808ms／p95 59.796ms。
1080p全frame PNG撮影を伴う制作時の区間値で、共有copy／Presentを含む全frame時間・tex4との速度比・安定60FPSの認証ではない。

### 比較と測定

[三列比較の索引](../artifacts/tidal-foam-texture-20261025/compare-v6/README.md)。旧v12｜tex4-v3｜最終tex6-v4で99／166／232／299／365の近遠全景、近景native等倍cropと細部、遠景水際native等倍cropを保存し、全景5時刻と近景166／365・遠景166／232の等倍、実写比較を閲覧した。実写とCamera・照明・露出・実スケールは異なる。連続750frameの全視聴や中間距離移動は行っていない。

芯は従来と同じ近166のROI(650,700)〜(1000,1050)の線形輝度上位25%、乾砂は遠166の(1400,850)〜(1750,1000)。sRGB逆変換後のRec.709輝度と画素HSV彩度であり、厳密alpha分離や同光路のHDR測光ではない。[色計測](../artifacts/tidal-foam-texture-20261025/color-metrics-v6.json)。

| 候補 | 芯推定RGB | 彩度 | 乾砂線形輝度比 |
| --- | --- | ---: | ---: |
| near-v12-motion | 173.49, 168.71, 169.16 | 0.03390 | 1.43145 |
| near-tex4-motion-v3 | 230.24, 230.24, 230.25 | 0.00052 | 2.83084 |
| near-tex6-motion-v4 | 226.99, 226.90, 226.80 | 0.00149 | 2.74108 |

白面率は全版で共通のsRGB215相当以上の線形輝度・彩度≤.035。近景の上記ROIを使い、99のみ泡の位置に合わせた(0,200)〜(350,550)を全版に使う。泡IDや一様な白板の連結面積ではない。[白面率](../artifacts/tidal-foam-texture-20261025/white-area-v6.json)。

| frame | tex4 | tex6 |
| ---: | ---: | ---: |
| 99 | 40.67% | 33.75% |
| 166 | 39.75% | 23.95% |
| 232 | 5.50% | 2.85% |
| 299 | 19.73% | 19.71% |
| 365 | 64.38% | 37.47% |

前縁はv4／v5と同じv3由来の共通曲線、x900〜1750pxの5px間隔171点、前後16px／左右2px。乾砂線形輝度×1.45以上・彩度≤.12を可視とする。後方泡・反射が混じり得る画面上の代理であり、全64m・厳密な連結成分・world距離の認証ではない。[171点](../artifacts/tidal-foam-texture-20261025/front-continuity-v6.json)／[可視画素](../artifacts/tidal-foam-texture-20261025/far-visibility-v6.json)／[851列の別profile](../artifacts/tidal-foam-texture-20261025/front-luminance-v6.json)。

| frame | 可視率：tex4／tex6 | 最長途切れpx：tex4／tex6 |
| ---: | --- | --- |
| 99 | 86.55%／85.96% | 50／50 |
| 166 | 84.80%／83.04% | 65／65 |
| 232 | 81.29%／80.12% | 40／45 |
| 299 | 87.72%／87.13% | 50／50 |
| 365 | 95.91%／95.91% | 15／15 |

最終tex6の比較5時刻×近遠は全RGB≤1の黒画素0、従来の比較ROIでいずれかの成分254以上の白飛び0。全画面の太陽反射のclipとは区別する。乾砂ROIは旧v12／tex4／tex6の5時刻でRGB完全一致。[黒画素](../artifacts/tidal-foam-texture-20261025/black-pixels-v6.json)／[白飛び](../artifacts/tidal-foam-texture-20261025/highlight-clipping-v6.json)。

### 判定と保存点の選択

| 項目 | 判定 | 観察と限界 |
| --- | --- | --- |
| 白い面の抑制 | 改善 | 166／365で孔と下地の露出が増え、365の白面率は64.38→37.47%。299は19.73→19.71%でほぼ同じ。若い密な面・塗膜と滑らかな外形は残る。 |
| 白さ | 中間版から回復、tex4より軽微に低下 | 修正後の芯推定RGBは(226.99,226.90,226.80)。従来の215〜240・彩度≤.035・乾砂比≥2.3の目安内だが、tex4の約230と厳密同一ではない。残存部分の厚みと照明を保持しても、孔と半透明部が上位25%標本へ混ざるため、標本の平均は下がり得る。 |
| 遠景の前縁 | 小さい退行が残るため非悪化条件未達 | 全景と等倍では線の大きな崩壊は認めないが、171点の可視率は5時刻中4時刻で0.58〜1.75ポイント低下し、232の最長途切れは40→45px。365のみ可視率・最長途切れが同じ。小さいが同じ固定標本で確認できる低下を非悪化と数えず、保存点は指示書の代替候補tex4-v3とする。 |

1回の原因修正後も前縁の非悪化条件は未達と判断したため、追加の合格探しの撮影はせず、**保存点をtex4-v3へ戻した**。統合候補・失敗候補・中間／本番のログと比較は保持する。滑らかな外形／角片、太い／断続した遠景前縁、厚い芯と巻いた先端、濡れた砂・水との接触、ちらつきを含む時間品質は未受理である。tex4を保存しても画質・写実・60FPSの正式受理へ読み替えない。

### assetsへの反映と直接読込確認

採用tex4-v3の全32入力を比較し、異なった次の2fileだけを候補と同byteで置換した。[全32件の照合表と候補外一覧](../artifacts/tidal-foam-texture-20261025/assets-reconciliation-v6.json)。残る30入力（shore-foam-labの共有3fileを含む）は既に同byteだった。Geometryや他の入力に未反映の差分はなかった。

- `assets/showcase/tidal-cove/ShoreFoamIntegrationAuthoring.cs`
- `assets/showcase/tidal-cove/ShoreFoamIntegrationMaterial.cs`

HEADの2fileには、`FieldLayout`／`RenderFieldBinding`による新しい参照経路も入っていた。採用した凍結候補は今回の26製品で動く明示UV／slice参照の版であるため、この作者側の参照も候補の内容へ揃えた。対応するworld→Atlasの区分座標は同じであり、エンジン側の汎用Field API本体は変更していない。元のassetsはartifactに退避し、[Material差分](../artifacts/tidal-foam-texture-20261025/assets-material-diff-v6.patch)を残した。

候補にない23fileは置換していない。内訳は次の通り。

- `assets/showcase/tidal-cove/`：`CoastalFoamDetail.cs`、`CoastalFoamRelief.cs`、`CoastalSpray.cs`、`FoamShapeChecks.cs`、`GeometryDetailChecks.cs`、`README.md`、`WaveBandChecks.cs`、`check-foam-shape.json`、`check-geometry-detail.json`、`check-wave-bands.json`、`inspect-waves.ps1`、`live-offshore.json`、`live-runup.json`、`live-shallows.json`、`live-shore.json`、`live-source.json`、`live-underwater.json`、`run.ps1`。
- `assets/showcase/shore-foam-lab/`：`Module.cs`、`Pipeline.cs`、`README.md`、`Scene.cs`、`live-source.json`。

既存入口`assets/showcase/tidal-cove/run.ps1`へ`SourceDirectory=assets/showcase/tidal-cove`と26製品を明示して、Close／64frame／AnimationStep .08／CaptureEvery32／NoFreeCamera／Profileを1run実行した。候補の凍結Sourceからの再生ではなく、置換後のassetsを直接Live Compileし、近景の泡表示を実PNGで確認した。[直接読込・回収記録](../artifacts/tidal-foam-texture-20261025/assets-smoke-v6.json)。failure／cleanupFailureなし、全GPU資源・handleを回収した。最初の`.1`指定は既存float引数のValidateRange（0.10000000149>0.1）で起動前に拒否されたため、run未作成を確認して`.08`で起動した。この失敗ログも保持する。

### commitする代表画像と範囲

次の4枚はgit管理する縮小版で、各1MB以下。近遠の三列は旧v12｜採用tex4｜不採用tex6である。実写比較の右列も不採用tex6であり、採用保存点の画像と取り違えない。native等倍の原本はartifact側に保持する。

![近景166の三列比較](images/tidal-foam-texture/v6-near-166-three.png)

![近景365の三列比較](images/tidal-foam-texture/v6-near-365-three.png)

![遠景166の水際比較・縮小版](images/tidal-foam-texture/v6-far-166-native-crop.png)

![実写と不採用tex6・撮影条件は異なる](images/tidal-foam-texture/v6-reference-and-tex6.png)

commit範囲は上記assets2file、作業指示書初版〜v6、当進捗、AGENTSの泡要約のみ、代表PNG4枚。AGENTSの泡以外にあった改行差分はcommitへ含めず、既存本文の内容がHEADと一致することを照合した。無関係な未追跡`plans/engine-branch-consolidation-workorder.md`、`plans/engine-followup-cleanup-workorder.md`、`plans/llm-minigame-eval-harness-workorder.md`は含めない。エンジン本体の変更はなく、engine branchのマージ・SDK公開・pushは実行しない。

今回の比較以外のPNG1104枚／1,498,001,588bytesを整理し、本番各99／166／232／299／365、中間166／365、assets確認32／64を保持した。[整理記録](../artifacts/tidal-foam-texture-20261025/png-pruning-v6.json)。旧候補・旧runは変更せず、GIFは作成していない。

## v7：保存点を tex6 へ差し替え

2026-10-25。[v7作業指示書](tidal-foam-texture-lighting-workorder-v7-swap.md)に従い、`codex/tidal-foam-texture`のv6保存点`965f201`へ追加1commitを作成した。遠景232の最長途切れ+5px（40→45px）は目視でほぼ区別できず、近景365の白面率64.38→37.47%の改善を優先するユーザー判断により、保存点を最終`candidate-tex6-v4`へ差し替えた。v6時点の非悪化条件未達という測定結果は変更しない。

v6で近375＋遠375frameを撮影した凍結候補の`ShoreFoamIntegrationMaterial.cs`と`ShoreFoamIntegrationAuthoring.cs`をassetsへ再配置した。tex4-v3とtex6-v4の全32入力をSHA-256で照合し、差分はMaterial1fileだけ、Authoringと残る30入力は同byteだった。26製品も全件同byteであり、反映後のassets全32入力はtex6-v4と一致する。[全入力照合・差分一覧](../artifacts/tidal-foam-texture-20261025/assets-reconciliation-v7.json)。Authoringは再配置してもGit上の内容差分はない。

assetsを直接読む既存入口でClose／48frame／AnimationStep .08／NoFreeCamera／Profileの短時間起動を1回だけ実行し、48GPU完了／48Presentで正常終了、failure／cleanupFailureなし、全GPU資源・共有handleを回収した。[直接読込・回収記録](../artifacts/tidal-foam-texture-20261025/assets-smoke-v7.json)。PNG・Tensorの再撮影は行っていない。Live Compileは3.211秒、警告0／エラー0で成功した。近遠375frameの再実行は行わず、同じSourceのv6記録を保持する。EngineBuild0／componentBuild0。

遠景前縁の可視率低下（5時刻中4時刻）と232の最長途切れ+5pxは残務。滑らかな外形／角片、太い／断続した遠景前縁、厚い芯・巻いた先端、濡れた接触・時間品質も継続し、画質・写実・全frame60FPSの正式受理には読み替えない。上のv6比較代表画像の右列tex6は今回の保存点に対応し、v6本文の不採用表記は当時の判定履歴である。

追加commitの対象は指定Source2file（Authoringは同byte）、当進捗、AGENTS.md、v7作業指示書だけ。エンジン本体は変更せず、engineへのマージ・SDK公開は対象外。pushなし。
