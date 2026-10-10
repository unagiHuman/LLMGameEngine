# Uniform準備の再利用と背景Reload監視の進捗

2026-10-09の後続4項目は[Material Hash・Main採用・Present・背景Reload](render-residual-optimization-progress.md)へ記録した。本書の「次」は前工程時点の履歴として読む。

2026-10-08、`codex/render-thread` の `0b9bd32` を基礎に、ユーザー指定の1→2を実装した。[公開契約](../spec/render-uniform-watch-v1.md)。Windows CoreCLRのfocused CPU32＋32、同製品3条件比較96、限定Live Reload20確認passed。Uniformの重複export／検査／packingを減らし、Liveのソースhashを背景へ移した。FPSの改善・安定60は認証しない。

## 実装と維持する境界

- Shader PassごとにUniform layout、private受理済み辞書、packed／scratch payloadを保持する。immutable DefinitionのKind／IR／Clock／Resource／Producerと数値を検査し、exportを経ずにpackする。WriteまたはGPU2 slotへの即snapshot成功後だけ値を受理する。公開可変辞書の完全検査・copy、公開exportの編集隔離は維持する。
- GPU2は全Passの受理済み値の再送を維持する。未Submit録画失敗後の修復を省略せず、受理済みpayloadから送ることで再検査・辞書copy・packingを外した。Pending slotの値は独立snapshotである。管理stateはowner退役時に解放する。
- Liveは初期hashの後、Frameで既存immutable出版値だけを読む。変更通知を最新1件へ集約し、専用threadで有界読込・SHAと既定2秒の完全byte照合を行う。通知漏れ、同じ長さ・mtimeの編集、directory欠落の再照合を扱う。
- 手動Reloadはfresh確認ticketの完了後に候補を作る。古い実行中hashを流用しない。旧150ms debounce、失敗旧版保持、候補切替前drainを維持する。監視はGame／compiler／Renderer／collectible ALCを保持せず、終了時にworkerをjoinしwatcher／bufferを解放する。
- `ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION=1`／`ENGINE_SHOWCASE_LEGACY_SOURCE_POLL=1` はconstructorで比較政策を固定する。Uniform／監視の観測をLive最終reportとretirementへ接続した。通常GPU query・画像readback・毎Frameファイル出力は増やしていない。

## Buildとfocused CPU

固定SDK10.0.401、locked restore、既存local NuGet cache、CoreCLR Live／Probeを逐次Buildし、警告0／error0。同じBackend SHA `00e9e60185d63a47b2c8d77e6cbc14393ba51722054bca2966f3876c276b52b6`。Live初回35.999秒／Probe43.349秒、監視修正後Live16.319秒（stopwatch）。restore初回の並列設定／cache path失敗とBuild原本を保持し、依存／lockは変更していない。offline restoreではNuGetAuditを無効化したため、online監査成功を主張しない。

Uniform32確認は値bits／packing順／signed zero、公開export、旧状態保持、foreign Producer・Clock／Kind／資源変更の拒否、公開可変入力、Write失敗、受理済み再送と2slot境界。1,068node／36Uniform、prebuilt Definitionを512回更新＋各1再送するwarm CPU loopは旧6,459,392→新0bytes、private float payload504bytes。これは現threadのbinding／packing部分で、Definition制作、Frame、GPU、copy、JSON、compiler、process全体を含まない。

監視の初回 [api-v1原本](../artifacts/render-source-monitor-api-v1/report.json) は21確認後、背景readerの`FileShare.Read`がeditor書込を妨げて失敗した。`ReadWrite | Delete`共有へ修正し、編集／原子的置換を妨げないようにした。最終 [api-v2](../artifacts/render-source-monitor-api-v2/report.json) の32確認passed。実通知で編集／削除／再作成／rename、IO sentinelと復旧、oversize、通知なしの完全照合、256force stormの最新1件、fresh ticket、Context／ALC保持防止、固定legacy政策、join／回収を確認。warm Main出版値10,000読取はhash増加0・現thread割当0。複数fileをCompilerへ原子的snapshotとして渡す機能ではない。

## 同製品3条件の1080p比較

[比較helper](../eng/measure-render-uniform-watch.ps1)／[summary原本](../artifacts/render-uniform-watch-comparison-v1/summary.json)。同じProduct／Tidal Cove source／Shader、GPU2／CPU Jobs0／direct publication／Mesh再利用／新WithParameter／slot arenaを固定。true NoProfile、animationStep1/60、producer1920×1080／consumer1440×810縮小共有表示。各warm120＋通常2400＋診断tail1＝2521Publish、通常seq121～2520の2399reply間隔を集計する。seq8／2521Captureと隣接間隔は通常性能から除外する。process割当の窓はloop開始～final drainでwarm／tailを含む。

| 観測 | 旧Uniform＋Main poll | Uniform再利用＋Main poll | Uniform再利用＋背景監視 |
| --- | ---: | ---: | ---: |
| process累積管理割当bytes | 1,285,231,384 | 1,192,828,128 | 1,192,445,376 |
| Gen0／1／2差 | 103／102／0 | 95／5／0 | 95／94／0 |
| Definition更新／受理済み再送 | 15,132／52,941 | 15,132／52,941 | 15,132／52,941 |
| Definition export／packed builds | 15,132／68,094 | 0／15,153 | 0／15,153 |
| hash回数／完全rescan回数 | 289／0 | 311／0 | 21／20 |
| 最終hash thread（Main2） | 2 | 2 | 7 |
| Main watcher p95／最大ms | 1.0066／8.2065 | 1.1331／9.2239 | .5482／2.1787 |
| owner prepare p95ms | 1.8330 | 2.4677 | 1.5175 |
| reply throughput FPS | 82.93870 | 76.97441 | 70.28834 |
| reply p95／最大ms | 14.6432／69.3650 | 15.9451／22.2258 | 16.9871／35.3665 |
| reply16.667ms超／2399 | 20 | 40 | 176 |

両Main poll条件でUniform変更によるprocess割当は92,403,256bytes／7.19%減、packed buildsは77.75%減。再送量は減らしていない。全条件21Passのprivate float payload1956bytes、GPU upload23,354,544bytes、slot arena32KiB／6growth、native staging24,576bytesで同じ。約1.19GBのprocess割当は依然残る。背景化後のMain watcher区間にもrequest-file確認等があり、hash単独の時間ではない。監視counterは初期hash・startup・loopを含むlifetimeで、hash回数はelapsed時間にも依存する。

比較中、別checkoutの`artifacts/shadow-interpolation/live-v2`のLive描画process（PID29744）との重複を読み取りで確認した。重複開始・全区間は取得しておらず、比較順・外部GPU負荷・温度を分離していない。FPS／replyは上記の観測をそのまま保持し、性能の改善・悪化を変更の因果効果として主張しない。Gen1も5→94と揺れ、GC停止時間への換算はしない。追加の長期比較は行っていない。

全条件でCamera2520変更、4History世代1／Frame2522、scheduled／completed History・Motion一致、GPU peakPending2／drain後0。seq8／2521のPNG byte一致、通常画像readback／CPU転送0。正常退役でUniform PassCount／storage0、Mesh Count0、upload slot／storage0、監視Pending／Running／directory0。producer687／687・discovery76／76・consumer23／23、export／NT9／9、native live0／allocation0、ALC0、owner／worker閉を個別receiptで確認した。producer native peak872,717,504bytesは同じで、資源件数／peakは重複合算しない。

## 限定Live Reload

[helper](../eng/verify-render-uniform-watch-reload.ps1)／[summary](../artifacts/render-uniform-watch-reload-v1/summary.json)、私有source copy・fixedTime0、20確認passed。無効C#編集を背景通知で検出しrevision1とexact画像保持→正常編集revision2と同画像→同sourceのfresh forced Reloadでrevision3→Close。producer／consumer PIDを維持し、通常画像転送0。force request1／completion1、監視Error0／LastError null、join／directory0、Uniform storage0、3producer各687／687・discovery76／76・consumer47／47、NT27／27、ALC0を確認した。正常編集の候補準備1.347秒／同source forced1.029秒は残っており、Compile／Cook／候補切替自体は今回背景化していない。成功済みConsole suiteの再実行ではない。

[completion](../artifacts/render-uniform-watch-comparison-v1/completion.json)にsource／Product照合・原本・保存点を記録する。

## 次の依存

1. 約1.19GB残るprocess割当から、immutable Material／assetのexport・hash・照合やpacket／owner準備の重複を出所別に絞る。公開可変入力の検査と旧版保持を維持する。
2. 通知後Main採用の残る外れ値を対象にする。背景監視runの最大reply35.3665msにpublication→Main23.8499ms／観測GCdelta0が重なる。これはthread scheduling等の候補であり原因確定ではない。
3. nativePending／consumer copy Fence・Present cadenceは、外部GPU実行のない必要な区間で切り分ける。今回nativePending p95 21.5973→23.6688→26.6891msをShader時間として扱わない。Frame間のphaseは重なるため加算しない。

成功済みGPU2／scheduled観測／Console有界Submit・Complete・完了中Closeを未着手として再開しない。main再統合、任意consumer異常終了・未出版guardの同process回収、NativeAOT／正式SDK全export／他Target、長期安定60／LLM制作評価は別工程。海の動画品質は[参照映像ロードマップ](ocean-reference-quality-roadmap.md)で別に判定する。
