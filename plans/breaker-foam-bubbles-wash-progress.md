# 小泡・実孔と着水から洗い波への接続

2026-10-13。[制作仕様](../spec/breaker-foam-bubbles-wash-v1.md)。主波の低いplateを小さい丸capと短枝へ替え、着水の前成功Stateを既存の保存泡へ接続した。最終は [candidate-bubble-wash-v5](../artifacts/shoreline-quality-20261012/candidate-bubble-wash-v5/receipt.json)。小泡・実孔とplate削減の局所改善を受理する。自然な破断全体、持続する密な洗い波と参考画質は未達。

## 制作内容

- 8群の各9 siteを3個の不等径cap＋3本の短い曲面bridgeへ置換した。実際の隙間を残し、孔を光学coverageで埋めない。capとbridgeは異なる年齢で細り、bridgeが先に退く。全体は464閉shell／33,408頂点／194,880indices。固定topologyと前成功World Motionを保つ。実際にtopologyを割る流体の破断ではない。
- 着水childのXZ拡大を最大2.4／3.5倍から1.3／1.35倍へ減らし、丸い不等2 lobeと細る中央neckへ遷移する。接触点と最大35mmの高さ半径を保持した。大きな独立plateは弱まったが薄い多角形片は残る。
- 主波の閉泡だけ、Normalを上向きへ平らにする補正を1.45から.55へ弱めた。subshellごとの固定UV phaseも変え、同じgrainの反復を減らした。水の光学Normalは保持した。
- 同frameの実水面への接触P／N／hit clock／ParameterUvを保持する既存Stateを、時間進行時に保存UVの現在水面へ追従させる。Pauseでは接触値を保持する。これを波面上の物質advectionとは呼ばない。
- Coastは直前に成功したLanding Historyを読み、16接触の局所泡源・濡れ支持・Flowへ渡す。水面Geometry→Landing State→Coast→水面Geometryの循環を、明示1frame遅延で断つ。出生は2.1秒、岸向きFlowは.8m/sを基本とし、接触速度の20%を加える。接触同士はbounded union、Flowは追加coverage寄与で混合する。濡れ支持と拡幅は作者のproxyであり、実水深や質量保存の証明ではない。
- 27作者Pass／6History、State8×12を維持。頂点stream256×261、Previous World128×261を固定Meshの実数へ一致させた。毎TickのCPU Mesh生成や頂点readbackは追加しない。

## 実画面・実行結果

[近景の実GIF](../artifacts/shoreline-quality-20261012/bubble-wash-v5-breaker/recording/shoreline.gif)／[空と海岸を含む全景の実GIF](../artifacts/shoreline-quality-20261012/bubble-wash-v5-scene/recording/shoreline.gif)。両方は同じ最終Source `1a4ff7d1…395ccf22`。凍結入力・製品hash・診断原本は [completion](../artifacts/shoreline-quality-20261012/bubble-wash-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json) を参照する。

- 各240Present、6Historyとも240completed。1080p producer／1440×810共有表示。GIFは作者clock約6秒の実Capture previewで、表示FPSの測定ではない。
- 通常画像readback／CPU画像転送0、両runともGPU資源・共有handle全回収。必要時診断は通常転送とは別に記録する。
- 近景Stateの必要時Captureは1,536bytes。水面接触16／地形0／miss0、保存UVはすべて有限・範囲内・valid1。
- 保存Coast Fieldの必要時Captureは524,288bytes、全有限。全Field最大q=.941168、q>.3のcell685、q>.6のcell466。接触足元のnearest cell qは.817〜.929だった。既存の作者surfも含む実Fieldであり、全密度を着水源だけへ帰属させない。この数値から白い洗い波の見た目が完成したとも判断しない。
- 最終近景の新CookはCoast3468nodes／Native31／resources6、Geometry1966／18／3。Signal2782／32／8は同byteのv2製品を再利用した。全景では新Cook0。他の再利用製品を全Shaderの新検査へ付け替えない。
- 今回Engine Build0、既存Vulkan v7組合せの23runtime filesを同hash再利用。20C#／23凍結入力のLive Compileは近景1.768秒、全景1.702秒。初回Presentは近景30.334秒、全景10.992秒で、Compile以外のCompose／Cook／GPU初期化を含む。
- producer peakは近景892,181,008bytes、全景891,656,736bytes。近景にはCoast必要時Captureのstagingを含む。NoProfileで新GPU時間・高速化・安定60FPSは未認証。

## 途中拒否と残務

v1はGeometryのouter Fold27内へcap Fold3を入れたため `SHADER_FOLD_NESTING` でframes0の拒否。内側3個だけを標準C# forで展開し、outer27と演算順を保持した。Pipeline側の16接触Foldは入れ子原因ではなく維持した。v3／v4はFloat2にComponent／Dotがあると誤って仮定した作者コードでC# Compile拒否。公開Scalar APIによるFloat4成分の混合へ修正した。失敗Sourceと診断を保持し、成功実績へ含めない。

実150では小さい丸cap・短枝と実水面が抜ける孔へ変わり、186では残留群の小泡密度が上がった。一部childの薄い片、似た三つ葉状の反復、細泡の密集不足が残る。204以降は泡量が減り、228では広い白帯より薄い膜と輪郭が支配的だった。広い洗い波への**データ接続**は成立したが、その**持続する白い泡帯の画質**はまだ受理しない。

次は、洗い波の新しい密度が細い孔縁へ偏る表示経路を、出生年齢と同じ実支持に沿って整える。その後、cm単位の密集小泡と非反復の接触網・自然なneck破断・sprayへ進む。全域Film／光学gainで白面を塗る調整は今回行っていない。移動meshの連続sweep、全片体積の衝突、真のtopology分裂、流体の質量保存、他Target／SDK全root、参考品質と60FPSを未完了のまま保持する。前工程の限定GPU33接触fixtureは同byteのintersection helperだけを継承し、新Geometry／State追従／Washの新GPUfixture確認へ合算しない。
