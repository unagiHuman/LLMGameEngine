# 白波の細部・内部陰影→岸へ広がる着水泡

2026-10-11。[仕様](../spec/ocean-whitewater-shore-v1.md)に従い、同Continuousの波を順に仕上げる。基準は[breakup stage-v3](../artifacts/ocean-crest-breakup/stage-v3/freeze.json)／同19 Engine製品。今回はゲーム側の公開C#制作を更新する。

白波の細部／内部陰影を先に調整し、次に岸側へ着水源を広げた。公開C#の既存Foam detail／Radiance／Coast materialを使い、4ゲーム入力だけを変更、Engine／Live19製品を再利用した。24作者Pass／4History・97×193 topology／前成功Motion・既存Native32／nodes4096／resources8上限を維持する。通常の実装・主要表示確認を終えた段階で、参考画質の受理とは区別する。

白波は同rest座標の.70m patch／.26m pore tile、breakup .74／bubble .30／erosion .40、packet光学gain1.75を使う。fresh内のold表示を1−.40freshへ抑え、History自体は削除しない。泡だけの2.5Y micro-normalと55%方向付きSky、coverageに応じた.70 Sky／.55 Sun floorで面内の差を残す。実水面Normal・水光学・露出は維持する。水面全体の不透明Shadowは海底／集光も遮るため有効化せず、同Sunと既存geometry Shadowを使う局所陰影近似で進めた。実自己Shadowや独立泡体積ではない。

着水源の岸側fadeを.95〜1.60mから1.8〜3m、出生後のfadeをpatch開始+1.1〜+1.55秒から+1.5〜+2.3秒へ広げた。現在のthin-wet／shallow gate、岸向きflow、物質座標・平均年齢・減衰は既存Historyへ接続する。[独立した支持の数値確認](../artifacts/ocean-whitewater-shore/shore-support-review.json)では0〜1の非重複支持と、最終源5.85秒／周期境界7.5秒の零点を確認した。支持積分約1.94倍／時間積分約1.66倍はwet gate前の作者包絡で、実泡量や可視幅の保証ではない。波本体のheight／gradient／rate式は保持するが、TailFoamとHistoryを経由する尾部reliefは変わる。

## 実画面と記録

- stage-v1／detail-v1（480Moving）とstage-v2／detail-v2（240Moving）は、白波が青く沈む画面を受理しなかった。原本を残す。実Sunの方向では岸向き垂直面のnormal wrapが約1.792以下だと直射項が零になり、.85／1.35は青いSkyだけになった。Cookの新係数とIR／SPIR-V製品の一致を確認し、古いキャッシュが原因ではないと切り分けた。
- stage-v3／detail-peek-v3（固定time3.6、24frame）で白い面の回復を実確認した。これは固定clockの画面確認で、Moving録画や性能比較ではない。
- [stage-v4](../artifacts/ocean-whitewater-shore/stage-v4/freeze.json)／coastsun-v4は着水源拡幅後の実1080p producer、共有1440×810 scaled480Present／Camera479変更、通常画像転送0・正常回収。[8秒の実録画](../artifacts/ocean-whitewater-shore/recording-v4/preview.gif)は実PNG80枚を10fpsで再生したもの。測定表示FPSやwall-clock録画ではない。
- 最終公開Sourceは[stage-v5](../artifacts/ocean-whitewater-shore/stage-v5/freeze.json)。Pipelineの旧モード側だけ、.14／.30の元float literalを明示して丸め差を戻した。Continuousの式・定数は同じ。[Sourceレビュー](../artifacts/ocean-whitewater-shore/final-source-review.json)と実final-source-v5の8Present／Camera7・通常転送0・全回収、Compile1.393秒／警告0／error0を確認した。v4の測定／録画をv5の測定として付け替えない。Liveが全disk依存keyを出さないため、全使用GPU製品のhash完全一致も主張しない。

実frame306／360では白灰色の崩れた波頭・内部の暗い筋と、湿った岸へ延びる薄い白い泡を確認した。広い白い面、縦に伸びた模様、滑らかな塊状の波はまだ残る。孔の設定追加と支持拡幅を自然な多孔質の形状／参考映像の品質達成へ読み替えない。

## 費用・再現

[v4性能](../artifacts/ocean-whitewater-shore/performance-v4.json)はwarm30とCapture6倍数を除いた375件でGPU stage中央値22.489984ms／p95 24.176224ms、Draw wall中央値26.493ms／p95 34.0582ms。GPU queryは共有copy／Presentを含まず、Capture近傍の影響は残る。実確保861,410,720bytesは旧breakupと同じ。旧22.411872msからほぼ同費用だが同条件長期高速化比較ではなく、安定60は未達。初回Present約61.943秒も残務。v5はCook0／compiler0／disk hit31で既存製品を再利用した短い確認で、初回待ち削減を認証しない。

凍結Source・製品・実行・録画・回収の対応は[completion](../artifacts/ocean-whitewater-shore/completion.json)へ。再現は `artifacts/ocean-whitewater-shore/run-candidate.ps1 -Stage stage-v5 -Name <fresh-name> -Frames 480 -CaptureEvery 6 -CameraMotion Moving -Profile` を使う。実Engine製品は凍結receiptの19製品、Shader compilerはocean-quality-q1の固定aを使う。現workspace全体や他セッションのBuildをこの実測へ読み替えない。

次はfolded surface metricへ細部を正しく輸送し、筋状の模様と広い白い面を減らす。その後、岸泡の自然な分裂・薄層の輪郭・spray／実体積へ進める。選択的foam Shadow／透過Shadow、一般shore／全B2/B3、完全owned8MiB、全root／SDK／Native／他Target、参考品質と安定60は残務。旧成功suiteを反復しない。
