# 洗い波の丸い小cap・接続点

2026-10-14。[制作契約](../spec/breaker-foam-round-cells-v1.md)。前工程は[閉泡の低い座面と短い外縁](breaker-foam-contact-seat-progress.md)。最終v5の丸型・小cap化だけを局所受理し、細泡surfaceと配置原点変更の試作は画質不採用。

## 制作内容

Washの二肩断面を、seedで少し傾いた滑らかな一cap断面へ替えた。du／daと低い座面を同じ形状から作り、角方向の強い変形を弱めた。既存六shell/siteを四つの小cap＋local bridge＋peer neckへ配分し、Washだけ長さ／幅／高さを`.48/.72/.60`へ調整する。Crestの2／3／4cap、既定REST支持、childとpeer軸、出生・接触・Motion／Historyは保持する。

閉泡MaterialのNormal wrapは`.55→1.05`。水の光学Normalは保持。既存grain texture・UVを最終で再利用する。新Pass／buffer／History／Native／resource0、464shell／33,408頂点／194,880indices、30Pass／6Historyを保つ。今回Engine Build0、前成功Vulkan v8の23runtimeを同hash再利用した。

## 候補と判断

v1はlocal `skew`の名前衝突CS0136でCompile失敗、Presentなし。v2で修正し、短い丸capとwrap変更を実288Presentで確認、角片の削減を局所受理した。

v3は専用14cellの細泡texture、強度3.4、shell別固定UVを試した。実288Present／限定データ204・投影512点不一致0だったが、皺・彫刻した小石のような溝が目立ち画質不採用。v4は強度1.6、弱いcavity、平面UVで溝を抑え、近景288＋全景288で確認した。細気泡としての改善は弱く、専用textureとUV変更を全てv2凍結byteへ戻した。失敗と実Captureは各runに保存する。

v5は四つの小cap化を追加。小cap化と角片削減だけを局所受理した。v6でWash全体をcap0原点へ移し、実近景288・データ204の512投影一致・全景288まで確認したが、直線bridgeの露出と三角／梯子状の人工的な網が強まり画質不採用。最終はv5 Geometryの凍結byteへ戻し、v5同Sourceの近景／全景／データを使う。v6の原点共有や結果を最終へ移し替えない。

## 最終確認

最終v5 Sourceは `db0956967d0eed5f47dde6cf7c461c7915e82a5ca9db59f5d530f9b405ea9c52`。同Sourceの実1080p近景288＋全景288、限定データ204Present・通常画像readback／CPU画像転送0・全回収を確認した。Geometry3038／25Native／5resources、Motion858／22／6、Signal4017／32／8、Color1447／32／8。新Cookは最終Geometryの1製品、既存枠とnative peakを維持。producer peakは近景／全景894,100,480bytes、データ896,528,656bytesで診断stagingを含む。owned author論理byte値は未exportのため数値を推定しない。

実データ204のWorld／Field全有限、候補数14以内、header／binary q／水lane等の検査と選択512点の独立三角形投影は不一致0。独立double数学mirrorはv5 frozen Sourceに固定し18項目passed、du／da最大誤差約3.12e−11／2.60e−11m。保守anchor radiusはspread1.30で.267m。これは全clock／全接触証明ではない。v6 mathは別Sourceの平行移動限定検査として残す。

実run・凍結Source・使用製品・回収は [completion](../artifacts/shoreline-quality-20261012/foam-round-completion.json) と [保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)へ。近景／全景の実GIFは次から参照する。

- [実近景GIF](../artifacts/shoreline-quality-20261012/foam-round-v5-breaker/recording/shoreline.gif)
- [実全景GIF](../artifacts/shoreline-quality-20261012/foam-round-v5-scene/recording/shoreline.gif)

## 残務

丸い小cap化だけを局所受理する。四つのcap全部の連結、密集した白い接触網、群間の空白、peer端とcapの接触、灰角片・暗い下面／広いFilm、自然な細孔と破断、参考品質は未達。独立math mirrorは実C#・全clock・接触証明ではない。NoProfileで新GPU時間／60FPSは未計測。

次は実接触範囲に沿った群内bridgeと群を跨ぐ低いbodyの配分を調整し、孤立した粒の列を減らす。画質工程1を継続し、再利用部品化と画像自動修正の工程2／3へ完了扱いで進まない。
