# 小泡の接続と着水後の立体Wash v1

2026-10-13。Tidal CoveのContinuous Surfaceに対するゲーム側C#制作契約。[前工程](breaker-foam-bubbles-wash-v1.md)の接触・State・1成功frame遅延を保持する。実行結果と画質の受理範囲は[専用進捗](../plans/breaker-foam-network-wash-progress.md)へ記録する。

## 接続形状

制作入口は `BreakerFoamGeometry.cs`、`BreakerFoamAuthoring.cs`、`Pipeline.cs`。公開の型付きShader／StorageBuffer／GeometryVertices／GeometryPreviousWorldを用い、Rendererの固定Pass列にSample分岐を追加しない。

1siteの6閉shell枠へ、seedに応じて次を割り当てる。

- 2cap＋1bridge。残る3枠は水面下の有限形状として退役する。
- 3cap＋2bridge。chainまたはfanとし、3点を閉じる三角loopを作らない。
- 4cap＋2bridge。不等な短い2組を作る。

回転、位置、寸法、軸方向は異なるseed位相で変える。光学のBodyDomainCoverageも同じcap数・寸法・回転・年齢を使う。外側Fold27の内側4capは標準C#のforで展開し、Shader Foldを入れ子にしない。bridgeは自身のOpaque Materialで描く。光学支持は名目REST領域の作者proxyであり、実raster coverageやfold後worldの逆写像とは区別する。

8群×9site、464閉shell枠／33,408頂点／194,880indices、stream256×261、前成功World128×261、State8×12を保持する。可視shell数はfamilyと年齢で変わる。index、shell address、Material UVを毎frame組み替えない。

## 着水片

ChildCenter、接触の保存P／N／clock／ParameterUv、重力飛行を保持する。接触後のXZ拡大係数は1.10、断面には `H=P*(2-P)` と同じ式の微分 `H'=2*(1-P)*P'` を使う。最大35mmの高さ半径契約を保ち、厚みだけを無制限に増やさない。6ring×12sideと端fanに起因する多角形の解消を、この式だけで認定しない。

## 保存泡の白い本体

水側RearCoverageは、既存輸送座標のRから局所密部を選ぶ。`q` は既存TailAppearance後の密度、`R` は既に読むBridgeTileMetres=.70mのsampleとする。

```text
age = S(meanAge,.25,3.30)
patch = S(R,.46,.72)
youngBody = .40*q*patch
body = open * lerp(youngBody,.01*q,age)
```

孔のB、細孔G、bridge侵食、rimの6層応答、既存Geometry W／Normal／実Depth、出生優先順位を保持する。Sandはinterior0。新しいsample、texture clock、source、Film、全域光学gainを追加しない。これは局所的な光学密度の制作であり、新しい気泡体積や質量保存ではない。

全openへ `1-(1-q)^3` を載せた試作は、広い平坦な白面へ戻ったため画質不採用とする。密度値や有限性だけで洗い波の完成を判定しない。

## 退役bodyの再利用

着水後の立体泡は、可視crestが消えたbody shell枠を再利用して制作する。新しいMesh・stream・Pass・Historyを追加しない。各siteの旧lifeは `rawAge-layout.BirthOffset` なので、再利用の開始・anchor切替・Motion世代はこのsiteAgeへ一致させる。global rawAgeだけで切り替え、遅いsiteの可視泡を跳ばさない。

current Landing Stateのwater接触と有効な保存ParameterUvからRESTを復元し、作者の局所配置・岸方向の移動を加え、正式なParameter変換で現在の実水面三角形をsampleする。fold後world XZから逆算した高さを使わない。contactが無い場合や別epochへ進んだ場合に過去の洗い波を創作しない。

site0〜4はchild3、site5〜8はchild4のcontactを使う。`siteAge>=1.50` と水contact、chart、有限性、同epoch、detached、clock進行の証人を共通helperで検査する。範囲外の配置UVは非活動とし、Clampで端へ貼り付けない。Pauseの表示保持には `time>=lastTime`、100ms以内を用い、泡sourceの新しい出生と分ける。最終v3の再利用lifeは次の作者式である。

```text
grow = S(min(contactAge,2.1),0,.8)
restXoffset = layoutX*layoutSize*(.90+.70*grow)
restZoffset = layoutQ*layoutSize*(.85+1.15*grow)
restShoreOffset = shore*.80*min(contactAge,2.1)
life = witness*.75*S(siteAge,1.50,1.65)*(1-S(contactAge,1.30,2.10))
shapeAge = .25+.45*min(contactAge,2.1)
```

RESTの旧site offsetは作者座面の移動だけに使う。Shape内のcap寸法・接続の寿命・有限floorを保持する。Anchorへ渡すParameterをsample前に選ぶため、別の水面image／resourceは追加しない。GeometryとMotionのlife／modeは同じhelperを使う。

前成功Worldのタグは `2*epoch+mode`（crest0／Wash1）とし、旧タグ一致と `floor(currentTag*.5)==StateEpoch` を要求する。crestからWashへの位置切替frameでは旧配置をMotionとして受理せず、以後は同modeの成功Worldだけを使う。着水位置からの配置拡大は作者の表現モデルであり、実Fluid advection・全片の体積衝突・topology破断ではない。正確な凍結式と結果は進捗の対象Sourceを参照する。

## 完成判断

同clockの近景150／186／204／228と、空・海岸を含む全景を実Captureで確認する。三つ葉の反復削減、薄い片の削減、若い小泡から遅いWashへの時間接続を個別に判定する。広い白板、灰色Film、丸い団子・短棒の反復へ変わっただけなら参考品質として受理しない。実Present、通常画像転送0、全資源回収の成立は画質や60FPSの証明とは別に記録する。
