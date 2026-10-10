# 斬撃Sampleの制作と確認

2026-10-10。ユーザーの「斬撃よろしく」に対応し、既存の公開Compute Geometryで3連撃の剣軌跡を制作した。新Engine API／schema／Backendは追加せず、受理済み`artifacts/line-renderer/products/live-v2`の5Engine DLLとLive hostを再利用する。root並行Sourceの全Buildは実行しない。

## 制作した表現

3本の64segment connected stripを固定512頂点へまとめた。白い外側の刃線とcyan／violetの内側、先細りの三日月、.22秒の尾、24本の短い火花、同軌道で動く金属剣、周辺光、明示Bloomを使う。開始.55／2.30／4.10秒、振り.22／.24／.28秒、4.86秒までに消失。平面と角度を変えた3連撃で、単なる閉じた輪や粒子の連なりとは区別する。[実録画](../assets/showcase/vfx-slash-lab/preview.gif)／[AI制作ガイド](../assets/showcase/vfx-slash-lab/README.md)／[契約](../spec/vfx-slash-sample-v1.md)。

Sceneは剣先と帯の外縁を同clockへ合わせ、練習台のOpaque Depthで前後を読む。Capture42の薙ぎ、255の切り上げで尖った両端、白い刃線、彩色した内側と離れた火花を実画面で確認した。暗い小型stageは演出を読むためのもので、全視点・全速度の完成品質認証ではない。

## 限定確認

- 新Sampleと独立ProbeのBuildは警告0／error0。検査Sourceは`tests/Engine.Rendering.VfxSlash.Probe`、再実行入口は`eng/verify-vfx-slash.ps1`。
- `artifacts/vfx-slash-lab/focused-v2/report.json`の16確認passed（CPU／Cook含む）。固定接続、有限clock／pose、owned Plan、Native24、11clockの有限GPU頂点／Boundsと開始・中間休止・終了collapse、同clock exact、Camera spark向き、通常Draw転送0、失敗候補旧版保持、回収。
- 独立doubleの全strip Position最大誤差4.53749544249149µm。固定作者軌道の現在／過去clockと非対称内側taperを照合した。
- 描画後owned SaveCurrent236,632bytes／既存512KiB内。同Scene入力の全Material bindingを外したcoldで頂点と画像exact。Scene／武器poseの自動保存とはしない。
- `video-v1`／`profile-v1`各360Frame／Camera359変更、1080p producer／共有1440×810 Present、History0、通常画像転送0、資源・共有handle回収。Engine5DLLとgame4C#は実行前後・run間一致。
- 作者8Pass／6Compute／8Buffer／0Historyと既存上限を維持。native peak302,957,760bytes。Profileのwarm31〜360の330件・native17stage span中央値1.764288ms／p95 2.61384ms、頂点Compute .005632ms、Bloom6Pass .545792ms。active／idleを含み、共有publication copyとconsumer Presentを含まない。安定60とはしない。[性能原本](../artifacts/vfx-slash-lab/performance-summary.json)。
- 実Capture120PNGを960×540、50ms×120、6秒のGIFへ縮小・palette変換しSampleに保存。生成画像・補間frameなし。[原本manifest](../artifacts/vfx-slash-lab/slash-final.gif.manifest.json)。

初回Probe Buildのnullable検査エラーと、focused-v1のfixture identityが64hexでない`ASSET_PROVENANCE`拒否は失敗履歴として残す。検査fixtureを正しいidentityへ直し、許容値／予算／productionを緩めずfocused-v2を実行した。旧VFX・海suiteは繰り返さない。

## 残る接続

キャラクターanimationの任意武器pose履歴、実命中／damage／反発、斬撃の前頂点MotionとTemporal、局所影、大量同時使用、SDK同梱、GPU2、NativeAOT、他Target、長期安定60は別工程。今回の有限作者軌道Sampleはこれらの基盤完成を意味しない。次は必要なゲームに応じて剣の根元／先端の入力と時間履歴を接続し、命中位置に独立した着弾演出を追加する。
