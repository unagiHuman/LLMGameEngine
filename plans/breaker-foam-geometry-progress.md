# 実波面追従の泡Geometry・厚みと離脱

2026-10-13。[制作契約](../spec/breaker-foam-geometry-v1.md)／[一般indexed GPU Motion契約](../spec/geometry-previous-world-v1.md)。採用は[候補v9](../artifacts/shoreline-quality-20261012/candidate-gpu-foam-v9/receipt.json)。公開C#のCompute／Geometry／Resource／Historyを使い、最終GPU水面の三角形に付着する40閉shellを制作した。厚みと分離の局所改善を受理する。旧水面の大きい白幕・枕状の全体輪郭、自然な着水崩れと参考品質は未達。

## 制作したもの

8群のbody1／短neck2／child2、2,880頂点／16,800 indicesを固定し、毎frameのGPU水面の位置・補間Normalへ接続した。REST点を同Continuous mapのparameterへ逆変換し、Fold後のWorld XZを逆引きしない。Body／neckは現在の波面へ追従する。観測した離脱thresholdで実anchor位置・速度・Normalを8×4 Historyへ保存し、childを重力9.81m/s²・最大0.7秒の短い放出／落下／縮小へ移す。indexを破断する流体simulation、体積保存や着水衝突ではない。

Shader Motionは現在三角形に対応する前成功World頂点をGPU Historyから作り、公開`GeometryPreviousWorld`で既存Deformationへ接続する。birth／epoch／cold／逆行／大きいclock jumpの無効化とcanonical finite guardを明示する。通常の頂点readback／CPU Mesh再生成を追加しない。CPU岸泡の旧経路は保持する。

v8実画面の長い薄片を不受理とし、v9で長さを縮め、幅・高さを増した。端taperと高さ`P*(2-P)`の微分をNormalに共用する。新しい小泡塊は頂部の厚み・陰影と離脱が見えるが、規則的な局所groupと主波の大きい白bodyは残る。全体の参考品質を完成扱いしない。

## 実画面と対象製品

- [近景の実GIF](../artifacts/shoreline-quality-20261012/gpu-foam-v9-breaker/recording/shoreline.gif)：1080p producer／共有240Present。
- [全景の実GIF](../artifacts/shoreline-quality-20261012/gpu-foam-v9-scene/recording/shoreline.gif)：同Sourceで240Present。
- 両runは同最終Source SHA `14d566530bbb4f6c7853612d23ffe3cf823a999c2de54edfbe5e6e4bf1f2fa2f`、通常画像readback／CPU画像転送0、6Historyとも240completed frames、全GPU資源・共有handle回収。録画は作者clockの6秒であり、実Present FPSを表さない。
- v9で新Cookされた`breakerFoamGeometry`は1,082nodes／Native15／resources2。全体27作者Pass／6History。旧24／4から3作者Pass／2Historyを追加した。
- [最終receipt](../artifacts/shoreline-quality-20261012/gpu-foam-completion.json)に凍結18C#／21入力、23 runtime files、実条件・原本・回収を保存した。NoProfileのためGPU高速化・安定60FPSは主張しない。

最終製品はRendering foam-v1、Rendering.Live foam-v2、Host foam-v3、Vulkan v7の4projectを限定Buildした組合せ。最終Buildはそれぞれ警告0／error0、他の受理済みDLLを再利用した。途中Build／候補を最終製品の実績へ付け替えない。

## 容量と途中拒否

初回の16C#制限を、各1MiB／合計16MiBを保って最大32ファイルへ拡張した。v1の未対応Native `fmod`／`any`を公開演算へ修正し、v2の長いdonor Nativeは型付きID選択へ分離した。v3は宣言時の共通予約を含む資源見積りで拒否。追加Geometry profileでは予約なしの推定と完全backend検査を区別した。

v4／v6の完成グラフは111resources／53Passで旧Extended96／48を超えた。新しい明示`ExtendedGeometry`だけ128resources／64Pass・作者32Pass／6History／combined40へ定義した。既存profileとStorage／owned byte budgetは維持する。複数GeometryのCopy／Host receiptを集約して2Passを削減し、各guardと16byte receiptは保持する。完全グラフをDraw前に検査する。

失敗診断を追加したv5はreflection無効のJSON出力で失敗し、AOT対応の文字列へ修正した。v7はLive差分Snapshotの整形診断が64KiBを超えた。内容を保ち空白だけ省略して同64KiBで再検査する。v7の拒否ownerは554created／554destroyedで回収した。v1〜v7の実原本と凍結Sourceは残している。

## 限定検査と次

[最終GPU API checker](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/gpu-final-v7/receipt.json)は最終DLLで39条件passed（CPU26／GPU12／回収1）。新旧graph枠のmax受理／1超拒否、任意indexed triangleの重複Material UV、前成功World、cold／birth、w0／非有限候補の拒否と旧revision／History保持、owned coldとGPU旧頂点upload0を確認した。旧gpu-v1はCPU理想rayとraster subpixelの精度差により失敗。頂点をpixel境界へ揃え、許容値は緩めずgpu-v3／最終を確認した。旧失敗・数学監査は別原本のまま保持する。

次は主波の大きい白bodyへ閉Geometryの密度・輪郭を接続し、疎らな塊や短neckを自然な泡群へ整える。その後、落下先の実波面／地表との交差から着水泡・薄層へ接続する。一般collision／spray、流体の保存、SDK／NativeAOT／他Target、全root検証、参考画質とGPU性能は今回の限定検査に含めない。
