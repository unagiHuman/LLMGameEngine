# 波打ち際の先端に沿う白い泡帯

2026-10-11。[仕様](../spec/ocean-waterline-edge-v1.md)。前工程の砂上の白い残留表示は、ユーザーが求める現在の水際の先端泡を表せていなかった。今回はその区別を修正し、実水面と砂の交差へ狭い白い帯を接続する。

基準は[shore-wash stage-v5](../artifacts/ocean-shore-wash/stage-v5/freeze.json)。Pipeline／Scene／Moduleの3game入力を変更し、同24入力／16C#・Engine／Live19製品を再利用する。Geometry／clock／Motion／泡History、Camera／露出を維持する。既存Shader cacheを再利用し、別のcacheコピーは作らない。

Signalでは実water−terrain depthの2〜25mm帯を先端coverageへ接続し、既存owned atlasとSun／Skyの泡照明を使う。Colorは同じ帯でFilm coverageを補う。広い砂残留泡は.25倍へ弱める。新Pass／Buffer／History／resource／Nativeは追加しない。

初期stage-v1はdense crestのfresh細部を再利用し読み取り追加0だったが、実240／300／420Frameで均一な白い線が残るため画質を受理しない。stage-v2は先端細部を別に作り、入力coverage.65からR密度で孔を開けて最大.95へ戻す。Patch1.2m／Bubble.8m、Breakup1／BubbleStrength.9／CoverageErosion.95。追加atlas読み取り2回。旧輸送泡の表示を`1-band`で抑え、孔の位置を旧coverageで埋めない。Historyの内容は変更しない。初期のPNG／閉じたrunは比較原本として保持する。

stage-v2の実300／420Frameでは先端が薄い灰色の断片で、白い泡として弱いため画質を受理しない。stage-v3は2→4mm立ち上がり／22→26mm fadeへ帯を広げ、一定coverage.65のdetailを正規化してSmooth(.08,.5)で白い密部と孔を分ける。最後に.98×bandを掛け、bandの弱い部分で孔の形が変わるのを避ける。洗い波plateau26.864mmは帯外。24Pass／4Historyと既存上限を維持する。

## 最終の実描画と容量

[stage-v3](../artifacts/ocean-waterline-edge/stage-v3/freeze.json)／[閉じたcoastsun-v3](../artifacts/ocean-waterline-edge/coastsun-v3/live.json)で、240／300／420Frameの現在の水際に、孔と欠けを持つ白い帯を確認した。[8秒の全景](../artifacts/ocean-waterline-edge/recording-v3/preview.gif)／[水際の拡大](../artifacts/ocean-waterline-edge/recording-v3/waterline-focus.gif)は実PNGから作った記録で、補間や合成画像ではない。10fpsのengine-clock間隔であり、画面が60FPSで動いた証明ではない。拡大はworld clock4〜8秒、crop(320,650)〜(1920,1080)、元画素のまま41枚。

今回の帯は先端表示として実装したが、平たい白いpatch、粒の粗い輪郭、薄い水膜状の印象が残る。自然な泡の厚み／cm気泡・崩壊／spray、参照動画の画質は受理しない。前工程の砂上の残留泡を先端泡の完成と呼んだ判断も維持せず、今回の位置・合成の修正と区別する。

- 24game入力／16C#中Pipeline／Scene／Moduleの3入力変更。Engine／Live19製品を完全再利用し、Engine Buildなし。
- Inspect Compile1.569秒、実Live Compile1.570秒。新author Cook2、同じ既存cacheを再利用。初回Present待ち78.509秒は残り、ゲームCompileの時間とは分ける。
- producer1920×1080、共有Swapchain1440×810 scaled、480Present／Camera479変更。通常表示のimage readback／CPU画像転送0。PNGの診断Captureは別に行う。
- 24作者Pass／4History・同世代、正常終了。producer／consumer／共有handleを全回収。
- 実書き出し変更IRはSignal1512nodes／Native32／resource7、Color1023／32／8。同detail Nativeを再利用。全cached Shaderの製品identity認証や全Targetではない。
- warmup30とCapture Frameを除く375点でGPU stage中央値24.186880ms／p9526.190688／最大96.581728、Draw wall中央値28.6053ms／p9533.0394／最大101.7345。GPU stageは共有copy／Presentを含まない。native allocation861,767,072bytesで前工程と同量。

前工程の23.000msより今回の中央値は高いが、同一製品・順次runでも統制した往復性能pairではない。追加2fetchは帯外でもeager評価される費用を持ち、速度改善・ばらつき解消・安定60FPSとはしない。v1／v2の未受理画面と計測原本を保持する。[completion](../artifacts/ocean-waterline-edge/completion.json)／[Source・数値・実IR確認](../artifacts/ocean-waterline-edge/review-waterline-v3-source.json)へ条件を記録した。

次の制作は先端の泡の厚みと細かな気泡陰影、輪郭の自然な分裂。一般connected-front分類、folded surface metric、遠景footprint、完全owned8MiB・SDK／NativeAOT／他Target・一般LODと安定60の残務を保持する。旧成功suiteは再実行しない。
