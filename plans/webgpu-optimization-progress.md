# WebGPU の GPU選択・描画・メモリ・起動準備

2026-10-11。ユーザーの四項目を順に改善する。作業は `codex/webgpu-ocean-local-20261011` の専用 checkout。海は受理済み `548a33050d9bb5c14c071f610796573d98614fd2` の16 C#・同36設定を維持する。Windows CoreCLR/Vulkan の描画は変更しない。

## GPU と比較条件

Browser Renderer は既定で `requestAdapter({powerPreference:'high-performance'})` を使い、要求値と実 `adapter.info` を別に記録する。SDK の `/?diagnostics&width=1920&height=1080` は最初の成功描画後に一時停止し、Native の 1/60 秒更新と固定時計の timestamp 計測を提供する。通常ゲームには診断 UI を出さない。`powerPreference=default|low-power` の比較も可能。

実 adapter probe は通常／省電力／高性能のいずれも Intel `gen-12lp`。IAB は Chrome155、通常Chromeは154。各 GPU の4byte write/map 値42を確認した。`nvidia-smi` は RTX4070 Laptop／driver610.78を返したが、ブラウザがこの GPU を返した証拠はない。特定vendorの強制選択や Windows と同一GPU比較を達成したとはしない。OSのGPU設定・既存ブラウザprocess再起動は変更していない。

Intel adapter の `maxColorAttachmentBytesPerSample` は128、既定deviceは32だった。advertised上限以内の52を明示要求し、実device限界もreportに記録する。

## 描画Pass

新publicationは、既存主出力28bytesに UVのRG32Float8bytes、前成功WorldのRGBA32Float16bytesを加える52bytes／6MRTを提供する。対応deviceでは一回描画に統合。32bytes deviceは主28＋補助24の二回描画、旧publicationは従来splitで実行する。Material独自UV・CPU/GPU変形・Layer選択・深度勝者・Motion契約を保持し、精度を落とさない。

同1080pで full は追加深度二面16,588,800bytesを省く。auxiliaryは一面8,294,400bytesを省く。Cook8.10秒／警告0error0。新17 raster WGSLのhash／ABI確認、32／52／旧publicationの8CPU groups、CPU deformation13groups、preflightが成功。詳細は `spec/webgpu-gbuffer-raster-paths-v1.md`。

## メモリと同期

二重accepted/candidateと最終GPU finite guardは維持する。Motion Historyの私有初期seedをreset時だけ確保し、成功／失敗のGPU利用が完了してから退役する。通常frameでは4Historyの67,923,232bytesを常駐させない。最終receiptのmap完了が検証commandに依存するため、その後の重複queue完了待ちを省く。accepted swap／Native commitに先行するcommit queue待ちは維持する。History sourceのborrowやColor accepted buffer全面aliasは今回導入しない。

## 起動準備

Deviceごとの上限4件の準備poolと、上限付きimmutable Shader／Pipeline／Layout cacheを使う。失敗した場合も開始済み全taskがsettleしてから候補を回収する。動的buffer、texture、bind groupはcacheしない。baseで未使用だった2Shaderを除外。作成数・cache hit・CPU wall stage・並列数をreportへ記録する。ブラウザ／driverによるWGSL変換自体は残る。

## 実GPU比較と証拠

`artifacts/OceanLatest/Optimization-v1/` に新規出力を分離する。BaselineSdkは30Native SDK入力＋18ゲームC#がBuild-v6とexact hash一致し、同実WASM `0630eb02…d26872` を再利用した。凍結Plan・Scene・clockは同じ。診断fixtureはSDKの外に分離する。

baseline-checks-v2 は IAB155／Intel／1920×1080／Native tick4・0.05秒の固定Frame、4warmup＋12samples。GPU区間中央値402.915328ms、Draw wall426.4ms。旧splitの未計測だったdeformation rasterにもfixtureでtimestampを付け、全compute／guard／scene raster／postを比較する。commit copy／resolve／Present／maps／compositorはGPU区間から除外。Draw wallは待機を含む。60FPS・長時間の認証ではない。

変更前13実GPU確認は成功：初回Native frame、3更新、GPU NaN拒否とaccepted状態／History全hash／Mesh／memory保持、同proposal retry、不正Native入力、reset失敗保持とretry、全WGSL／Pipeline、dispose0／通常pixel readback0。最初のfixtureのエラー名regex誤判定は別原本に保存し、実拒否 `WEBGPU_AUTHORING_GPU_INVALID` を正しく判定するよう修正した。

## 改善版の実結果

最終 publication は `Publication-verified`、SDK／Game／通常サイトは `Sdk-final`／`Game-final`／`site-final`。最終 Cook-host Build は1.01秒、警告0／error0、Shader compiler/process starts は0で既存WGSLを再利用した。SDK Native入力30件とGame C#18件が前回Build-v6に完全一致し、同じ実WASMを再利用した。新payload204件の全hash／bytesを確認した。

| 実条件／結果 | 旧 split | 新 full／52 | 新 auxiliary／32 |
| --- | ---: | ---: | ---: |
| 主水面の raster回数 | 3 | 1 | 2 |
| 通常時の論理GPU所有bytes | 1,515,241,936 | 1,430,729,904 | 1,439,024,304 |
| Shader module実作成 | 58 | 46 | 50 |
| Pipeline実作成 | 54 | 43 | 47 |
| 起動→初回成功Frame（ms） | 81,616.2 | 27,739.8 | 29,640.2 |
| GPU区間中央値（ms） | 402.915328 | 387.317760 | 409.862144 |
| GPU区間p95（ms） | 426.835968 | 389.414912 | 420.020224 |
| Draw wall中央値（ms） | 426.4 | 405.9 | 430.8 |

同IAB Chrome155／Intel gen-12lp／1920×1080／Native tick4・time0.05／4warmup・12samples。fullで80.597MiB（5.58%）の常駐論理量を削減、GPU中央値は3.87%、Draw wallは4.81%減。ただし少数固定Frameの計測で、長時間FPS／実VRAM／すべての端末の高速化を認証しない。32byte互換方式は今回高速化を確認できず、baselineよりGPU中央値1.72%増。精度／guard／深度勝者を維持する互換経路である。

起動の三値は各一回の観測値。ブラウザ／driverの既存cacheを消していないので、起動短縮率を厳密なcold性能として主張しない。fullでは取得とDevice compileの実並列peakはいずれも4、Module／Pipeline cacheのcold hitは0、Layout hitは17。cacheの効果は同Deviceでの再prepare fixtureで別確認した。動的owned製品のcacheは行わない。

`candidate-checks-52.json`／`candidate-checks-32.json` は各13実GPU checksが成功。全WGSL／Pipeline、3Native更新、GPU NaN拒否、accepted Native／History／Motion／Mesh／所有bytes保持、同proposal retry、reset失敗保持／retry、dispose0／通常pixel readback0を確認した。4History全体のSHA-256とNative state／Frame／CPU Mesh hashは旧split・新full・新auxiliaryの三者で完全一致した。normal seedは0、fullのreset試験中のpeak論理量は1,499,588,464bytesで、既存2GiB上限内に保持した。診断によるHistory readBufferは検証だけで実施した。

準備pool・cache・失敗／late-job／HTTP非OK本文cancelは26 mock checks、seed10／raster8／CPU deformation13も成功。SDK境界は `Sdk-verification-final-r4/report.json` の22checks成功。旧Motion-clock専用publication不在の4checksは明示skipし、現在の海publicationでdefault未map／明示1clock／他author値保持／不正・重複binding拒否を確認した。SDK fixtureのNative bytesは明示dummyで、この境界suiteをNativeAOT実行証拠とはしない。固定.NET未指定、旧DLL Reference identity assertion、Windows link privilege、旧artifact不在による初期fixture失敗の原本も保持した。

最終監査でHTTP非OK応答のbodyが回収待ちから外れる箇所を修正し、body cancel完了までactive/pendingに保持する。開始済み4cancel／待機3reject、終了時active/pending0を確認した。

通常preview `http://127.0.0.1:8098/` を `site-final` に切り替え、ロードUI→実ゲーム自動起動を確認。実画面は `playing-final.jpg`。テスト専用8099／adapter probe8100は終了し、他セッションの8101を変更していない。

## 残務

高性能GPU要求を追加しても、このブラウザはIntelを選択した。NVIDIAへの切替とWindowsとの同一GPU比較は未完了。残る約1.332GiBは所有寿命・aliasの更なる設計が必要で、commit待ち／receipt maps／accepted-candidate二重保持を除去していない。WGSLのdriver compile自体、起動中に長いcaustics-density等、安定60FPSも残る。NativeのNormal数値差・他Target等の旧残務は `plans/webgpu-ocean-source-progress.md`／旧completionを継承し、許容誤差を変更しない。

2026-10-11、ユーザー提供のUnity／Chromium資料を一次情報で照合した。[Unityの担当者回答](https://discussions.unity.com/t/unity-webgpu-build-running-on-integrated-gpu-not-nvidia-discrete/1677545)は設定未転送とブラウザによる最終選択を区別している。UUM-114664の転送修正は[6000.0.59f2](https://unity.com/releases/editor/whats-new/6000.0.59f2)、[6000.2.8f1](https://unity.com/releases/editor/whats-new/6000.2.8f1)、[6000.3.0f1](https://unity.com/releases/editor/whats-new/6000.3.0f1)の公式Release Notesで確認した。[Unity公式Manual](https://docs.unity3d.com/ja/6000.0/Manual/class-PlayerSettingsWebGL.html)もPower Preferenceをbrowserが無視し得る要求と説明している。

[Chromiumのgpu.cc](https://chromium.googlesource.com/chromium/src/+/master/third_party/blink/renderer/modules/webgpu/gpu.cc)のGPU::RequestAdapterImplはIS_WINかつpowerPreference明示時に無視の警告を出し、他のChrome workloadと同じadapterを使用する旨を記している。一方AsDawnTypeは値をDawnへ転送するため、Blinkで値自体を削除すると説明しない。このsource確認と今回のIntel実測から、GPUの確実な指定はエンジンの未実装機能として扱わず、ブラウザ／OS側の選択制約として追跡する。[Issue369219127](https://issues.chromium.org/issues/369219127)の本文・現在statusは取得できず、未解決statusの確認済み証拠とはしない。

制作方針として、高性能要求と実adapter／limits記録を維持し、次の品質調整はvendor名だけで決めず、実測GPU時間と必要なlimitsに基づく。Intel選択からNVIDIA搭載の有無を推定せず、ユーザー操作によるGPU設定変更は結果を確認するまで成功扱いにしない。今回は資料照合と記録更新のみで、GPU設定／描画品質／SDK製品は変更していない。

今回の実装はWebGPUとSDK診断／fixtureに限定し、Windows CoreCLR／Vulkan、凍結ゲームの16C#／36設定、Native演算と数値許容誤差を変更していない。commit／push／公開deployは行っていない。
