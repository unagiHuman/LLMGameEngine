# 描画準備・Main採用・Present・背景Reloadの追加最適化

2026-10-09、ユーザーの「それぞれ順番に」に従い、`codex/render-thread` の `3302749` から次の4項目を実装した。公開契約は[追加最適化v1](../spec/render-residual-optimization-v1.md)、先行結果は[Uniform準備・背景監視](render-uniform-watch-progress.md)。Windows CoreCLRの限定確認を完了した。mainには未統合。

1. Material／Assetの重複export・文字列・hashを、exact入力と現在の資源世代を照合して再利用する。公開可変入力とMaterial／Shadow／field／Backendの検査を維持する。packet内のreadonly viewも再利用する。
2. Present応答を待つ間も完成済みrenderをpumpし、Mainがそこへ到達しない遅延を減らす。Taskの非inline continuation、FIFO exact Release、最大2件、絶対timeoutを維持する。
3. 単独実行でGPU／Present待ちを切り分け、既存の有界Present contextをLive consumerへ接続する。source copy Fenceと正確なReleaseを省略しない。通常描画のquery／画像readbackを増やさない。
4. 候補Compile／C# authoringとGPU準備を背景化し、旧Playを継続する。一般descriptor／typed frameから準備できる入口を既存候補基盤へ追加し、DPV保存容量をLiveの必須条件にしない。thread-affineなmoduleを無断で別threadへ移譲しない。

## 実装と確認

Material／Assetの純粋なnative hashを128件以内でmemo化した。Libraryの元のimmutable Bindingと、現在Shadow／fieldの資源identityを使い、毎回生成されるShadow付きBindingのwrapperにhitを依存させない。Uniform・Projection値は既存値hashへ残す。CPU Hash hitはGPU成功receiptではなく、検査やfield依存実行を省略しない。packetは公開export-copyを維持し、内部readonly viewを一度だけ作る。

Main待機には固定2 TaskのBCL待機と絶対deadlineを使い、renderが先に完成すればFIFO先頭を送る。consumerは既存Present2 contextへ接続した。共有copy Fence／exact Release／Capture時drainは維持し、CloseのPresent最終receiptを観測へ追加した。

背景ReloadはCPU workerのCompile／初回Frame／Compose／Parametersとprivate GPU Setを分離する。cookerはworkerで生成し再利用する。marker未宣言のconstructorをworkerで実行する前に拒否し、Mainのcached emission再試行へ戻す。DPV保存上限を引き上げず、一般descriptor＋typed packetから準備する。候補Readyまで旧Playを進め、採用境界だけdrain／共有再接続／旧owner退役を行う。source変更取消後に同じhashへ戻る再要求と、GPU回収例外時にもCPU joinを必ず通るCloseを加えた。

- 新規CPU確認はMaterial Hash29、Main待機25、背景準備26の計80確認passed。Hashだけのwarm1,024 lookupは旧7,086,792bytes→新0bytes。BCL待機や全Frameの割当0を意味しない。
- Live／Probe Buildは警告0／error0。初回Buildのnullable2箇所を修正し、成功製品を分離して保持した。
- 通常比較151確認、限定Reloadは同期27／背景31確認passed。画像一致、4Historyの世代／scheduled・completed整合、通常画像転送0、native／NT／export／ALC回収を確認した。

## 同製品の4条件比較

原本は`artifacts/render-residual-comparison-v1/summary.json`と各`analysis.json`。製品は`render-residual-build-v1`。同じTidal Cove・moving Camera・固定1/60 animation、producer1920×1080／consumer1440×810縮小共有表示、GPU2／Jobs0／owner直接出版、true NoProfile。各条件warm60＋通常1200＋診断tail1、共有出版は1261。Captureはseq8／1261で全4条件byte一致。比較直前に他のエンジン描画processが無いことを確認したが、実行全期間のGPU排他は保証しない。

| 条件 | Hash生成／hit | process割当bytes | 出版→Main採用 p95 ms | Present Fence待機 | reply throughput FPS／p95 ms |
| --- | --- | ---: | ---: | ---: | --- |
| 旧Hash／旧待機／Present1 | 20,192／0 | 599,152,464 | .1529 | 1,261 | 84.654／14.4255 |
| 新Hash／旧待機／Present1 | 8／20,184 | 564,607,272 | .1582 | 1,261 | 81.748／15.0248 |
| 新Hash／新待機／Present1 | 8／20,184 | 563,764,944 | .0668 | 1,261 | 80.610／14.9667 |
| 新Hash／新待機／Present2 | 8／20,184 | 563,785,928 | .0754 | 2 | 78.098／15.5249 |

Hash生成を約99.96%減らし、同窓のprocess割当は約5.77%減った。待機変更の隣接比較では出版→Main採用p95が約58%短縮。Present2は全1261件を退役し、Fenceが未完了でblockした回数は2、実pending peakは1だった。context容量2を同時pending2の証明としない。

FPSは逐次低下している。順序・周波数・OS等を制御した因果比較ではなく、これらの削減を全体高速化と呼ばない。最終native pending p95は23.2063msだがGPU2のキュー／実行／owner観測を含む。1 frameのShader時間と解釈しない。長期安定60も未認証。

## GPU時間の別診断

`artifacts/render-residual-gpu-profile-v1/analysis.json`。同じ製品・SceneでGPU1を60frame、timestamp／metadataを明示有効にし、seq9～59の51件を集計した。現在GPU2はProfileを拒否するため、GPU2通常比較へこの時間を当てはめない。

GPU stage中央値10.5578ms／p95 13.0299ms、producer wall中央値15.2626ms／p95 27.9052ms。Source／Postはstage totalへ一度だけ含め、重複加算していない。主なPassの中央値は反射2.1422ms、可視雲輸送1.5234ms、Temporal resolve .6932ms、水colour .6267ms、水signal .5222ms。残るShader主費用は反射と雲で、Present retirementだけでは解消しない。scanout・一般映像品質の証明ではない。

## Reloadの対照

原本は`artifacts/render-residual-reload-legacy-v1/summary.json`と`render-residual-reload-background-v1/summary.json`。同じ最終`render-residual-build-v2`、private source copy、Time0、GPU2／Present2／新Hash／新待機／背景Source監視。invalid C#→valid編集→同source forced refresh→Closeを逐次実行した。source pathは別の私有dirで、ソース内容と制作条件を同じにした。両runのbaseline PNG hashも一致する。

| 指標 | 同期 | 背景 |
| --- | ---: | ---: |
| valid候補の準備全体 ms | 1519.5 | 2292.8 |
| forced候補の準備全体 ms | 1071.8 | 1353.0 |
| valid／forced準備中の旧Play frame | 0／0 | 178／108 |
| valid／forcedのMain切替 ms | 全体に含む | 80.6／72.7 |
| 非Capture連続reply最大間隔 ms | 1541.4 | 94.0 |
| 非Capture連続loop最大間隔 ms | 1545.9 | 175.1 |

背景化は候補準備そのものを短縮していない。旧PlayとGPU準備の競合や下位priorityを含む。応答の最大間隔は約94%減ったが、80ms程度の切替と通常runの外れ値は残る。`FirstNewPresentMilliseconds`は候補の準備時間を含み、Main停止時間ではない。

背景workerはMain2／worker17、active1＋latest pending1＋ready1、GPU Set1。今回requests3／started3／taken3、compiler starts0／persistent hits56。errors1は意図的なinvalid C#拒否で、正常復帰を確認した。2 GPU Setが完了、16bytes finite診断、旧Pixel保持とvalid／forcedの同Pixel、3 ALCのlive0を確認した。producer各ownerは687／687、native live0／allocation0、共有outstanding0、consumer NT／native回収、worker join後active／pending／ready無し・audit drop0。

per-owner native peakは872,717,504bytes。背景候補と旧版の並存によるprocess全体のピークは未測定であり、回収台帳を足し合わせて独立寿命総数や同時peakとしない。取消／latest／active中Close／marker fallbackのCPU fixtureは確認したが、任意Source B→C→Bの実GPU timing、任意consumer故障、GPU回収timeoutは未認証。

## 製品と次の工程

最終Codeの棚卸しは`render-residual-build-v2/source-inventory.json`（914 source／project／設定file）。CPU・通常比較・GPU時間診断はv1、Reloadはv2。差分は`LiveReloadAuthoring.cs`の旧owner退役例外で所有参照を保持する修正だけ。v1の対応source原本・投影inventoryを同dirへ保存し、v2の全コードをv1で試験したとは扱わない。全依存やmainのsnapshotではない。

次の性能工程は、反射／雲のGPU費用と帯域、残る共有再接続・旧owner退役のMain切替、通常runのhost外れ値の分解。追加の有界背景化を、低負荷の正常系や既存資源の寿命を崩さず検討する。成功済みGPU2／scheduled観測／Console suiteを再開しない。

main再統合、任意consumer異常終了／未出版guardの同process回収、NativeAOT／正式SDK全export／他Target、長期安定60／映像品質・LLM制作評価は別工程として維持する。海の画質は[参照映像ロードマップ](ocean-reference-quality-roadmap.md)で判定する。
