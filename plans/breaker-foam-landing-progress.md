# 主波の白幕・閉泡群と実水面への着水

2026-10-13。[制作仕様](../spec/breaker-foam-landing-v1.md)。主波を覆う広い光学白幕を減らし、104個の閉じた泡片と実水面への接触・広がりを制作した。最終候補は [v7凍結入力](../artifacts/shoreline-quality-20261012/candidate-landing-v7/receipt.json)。局所形状と着水追従の改善を受理する。参考動画の泡品質、自然な砕波全体と広い着水泡の完成は未達。

## 制作した内容

- 8群×13片、合計104閉shell／7,488頂点／43,680indices。従来の40片からbodyを増やし、各片の不等径・前後の配置・出生遅延を共通C# helperへ集約した。各bodyは同frameの最終GPU水面を別々のREST座標で読む。毎TickのCPU Mesh生成・頂点readbackは追加しない。
- 活動中の主波のfresh coverageを同じ出生・寿命・配置の生成領域へ限定し、旧6層の密度増幅を外した。Offでは従来の応答を保持する。これはREST上の制作支持であり、実閉体積のcoverageや質量保存ではない。
- 主波へ付着するbody断面を低く絞った。v7の高さ振幅係数は `.26`、縦profileは `P` とその同一微分。離脱片の丸い断面・接触位置・全寸法・固定indexは保持した。v6に比べ大きいcapの膨らみが減ったが、似た低い山形片・青い側面は残る。
- 観測した離脱の前成功anchor P／N／速度から16childを放出する。各childの前成功中心から現在中心へのfoot segmentを、同frameの実水面638三角形と静的地形Atlasへ検査する。退化・平行・逆向き・範囲外を未命中にし、最小tを採る。cold後半開始で過去の発射・着水を作らない。
- 着水の位置・Normal・時刻・水／地形mode、命中した三角形のbarycentricから得るParameterUvを同Historyへ保持する。水面接触後はそのUVの現在の実水面に追従し、0.18秒の遷移で姿勢を合わせ、0.45秒まで横へ拡大して厚みを減らす。v5で発見した、波面が下がると固定接触点の泡が浮く問題をv6で修正した。
- 既存の前成功World頂点Motionを継続する。27作者Pass／6Historyを維持し、Stateだけ8×4から8×12へ拡張した。pause／epoch／巻戻し／100ms超のstepに対する保持と無効化を明示する。

## 実画面・検査・製品

最終同Sourceで近景と全景を実行した。実条件・hash・GPU回収・接触Captureは [完了receipt](../artifacts/shoreline-quality-20261012/landing-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json) を参照する。

- [近景の実GIF](../artifacts/shoreline-quality-20261012/landing-v7-breaker/recording/shoreline.gif)。主波の白幕削減、低い泡片、落下・着水から残片への時系列。
- [空・海岸を含む全景の実GIF](../artifacts/shoreline-quality-20261012/landing-v7-scene/recording/shoreline.gif)。同じ最終Source。
- 両runは1080p producer／共有表示、各240Present、6Historyとも240completed frames。通常画像readback／CPU画像転送0、GPU資源・共有handle全回収。録画は作者clock6秒の実Captureから作成したpreviewであり、表示FPSの測定ではない。
- 最終近景の必要時State Captureは8×12×RGBA32F＝1,536bytes。水面接触16／地形接触0／未命中0、16UVすべて有限・範囲内でvalid1。今回の実シーンだけの接触結果であり、全配置・時刻の保証ではない。
- [限定GPU接触fixture v2](../artifacts/shoreline-quality-20261012/landing-contact-checks/gpu-v2/receipt.json) は33検査passed。実helperの同byte snapshotで平面／Fold最短／退化／逆向き／範囲外／coldと有限miss UVを確認し、158資源を全回収した。fixtureの命中点はtri0で、tri1のUV式は独立読取確認に留める。CPU20条件は独立scalar状態モデルであり、実C#の全State GPU認証へ合算しない。
- 今回のEngine Buildは0。受理済みVulkan v7組合せの23runtime filesを同hash再利用した。`stage.py`の累積 `engineBuilds:8` は過去工程のBuild receipt数であり、今回のBuild回数ではない。20C#／23凍結入力をLive compilerで処理した。
- v6新CookのStateは1,499nodes／Native28／resources4、Geometryは1,533／17／3、Motionは154／15／5。v7で新CookしたのはGeometryだけ、同構造費用を維持した。Signalはv5の2,300／32／8を再利用した。新Cookと再利用を全Shaderの再検査へ付け替えない。
- 最終producer peakは886,478,752bytes、旧v9実近景885,555,376bytesから923,376bytes増。これはnativeの実allocationであり、全製品の論理容量とは区別する。NoProfileのためGPU高速化・安定60FPSは未認証。

## 途中候補と残務

v1〜v4は配置表Nativeの括弧不足によるShader compile失敗で不受理。最終の括弧修正後にSlangと実GPUで確認した。途中で比較式の字句曖昧性を疑った試作は原因ではなく復元した。失敗Source／Cook／ログを保持し、成功実績へ含めない。v5は実接触を確認したが固定接触点による浮きが残る。v6は水面追従を確認し、最終v7は付着body断面だけを低くした。

残る優先項目は、低い泡片をつなぐ小さな気泡・孔・崩れの密度、着水片から広い洗い波へ続く輸送、spray。現在の拡大は各childの局所変形で、保存UVへの追従は波面上のfoam advectionではない。接触は局所点segmentと現在meshの検査であり、移動meshの連続sweep・全落下経路・泡全体の衝突・流体の体積保存は未実装。主波の枕感は減ったが完全解消ではなく、参照品質／他Target／SDK全root／GPU速度／60FPSの残務を維持する。
