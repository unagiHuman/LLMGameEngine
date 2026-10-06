# ゲームとエンジンのBuild分離

2026-10-07。ユーザーの「ゲームコードとエンジンの分離は行いたい」により、`f582d4d`から別branch `codex/game-engine-build-separation`で実装・確認。[契約](../spec/game-engine-build-separation-v1.md)。総待ち時間の高速化は未達。

長期計画の§3依存方向、§11 Code／Stateの分離と§12 Runtime、104週計画W23〜W28を参照する。現在のengineアセンブリ分離を未実装として再開せず、Console Build準備の境界を分離する。

## 基準測定

`artifacts/game-engine-separation/before-v1/report.json`は実Console frontend・固定SDK10.0.401／Release／win-x64／warm NuGet、CoreCLR Walk／GravityとNative Walkの3反復。helperを各case中固定。GPU／Runner受入とは別のbuilder測定。

旧CoreCLR変更時のCscはgame 1件・engine 0件、engine評価は10 projectだった。旧Nativeはengine評価8 projectで、最初の反復だけengine Csc 8件、後2反復は0件。毎回engineを再Compileしていたとはしない。Native Build値にはgame Compileと全体ILC／linkが含まれる。

変更時wallはWalk CoreCLR 10.802／9.778／11.416秒、Gravity CoreCLR 11.386／10.623／11.016秒、Native Walk 40.294／19.769／20.185秒。Native初回反復の大きな外れ値を保持し、旧20.405秒へ差し替えない。

## 実装と検証

`eng/private/development-engine-bundle.ps1` で、game Sourceを持たないCoreCLR aggregateからengine ILを準備し、私有game mirrorだけを全engine DLL参照へ変換する。Sample／SDK・2 family／2 Runtimeで4 bundleを共有する。原本ProjectReference・C# APIを保持する。NativeAOTはCore-built AOT-compatible ILを使い、全体ILC／linkを維持する。

`acceptance-v3/report.json` は実Console 24case／216検査passed。Physicsの実CPU Runner再起動、完全game bytes保持、失敗時旧Runner保持とretry、Gravityのmemory hit／empty override拒否、Sample／生成SDK・両Runtimeの新frontend PID再利用を確認した。8変更buildのbinlogはengine評価／Csc各0、game Csc各1、warning0。原本は `artifacts/game-engine-separation/separated-events-v1.json` と `separation-summary-v1.json`。

`eng/verify-development-engine-bundle.ps1` は32 NoBuild検査passed、実engine Build 0。4閉包、NativeへのCoreReload混入拒否、native条件／CDATA・大小文字／inherited None／SDK rollForward拒否、lock解決値保持／malformed singleton array拒否、同mtime package／DLL／Source変更、hidden file追加、read-lock／失敗解放、Build後不安定のfallback禁止、PrivateOfflineのlockなし受理とLockedの事前拒否を確認した。synthetic製品での境界検査を実Runtime受入とは分ける。原本は `bundle-preflight-final-v2/report.json`。

generic cacheは `product-cache-v1/report.json` 24検査／14case（Native実行・独立BCL依存・同mtime／中間物破損・移動後race・失敗旧世代保持）、adapterは `adapter-final/report.json` 8検査passed。主checkoutの描画・学習関連の未コミット変更はこのbranchへ含めず、GPU／UI・全履歴suiteや他Targetを再認証しない。

## 3反復の時間比較

`before-v1/report.json` と `after-v1/report.json` は同frontend／固定SDK10.0.401・Release／win-x64／warm NuGet／NuGetAudit=false。before／afterは別blockで交互測定ではない。helperは各block内で固定。下表は3反復中央値。MSBuild値にはafterのengine bundle準備を含めず、外側は照合・出版・製品コピーまで含む。

|変更時|外側 before→after 秒|game MSBuild before→after 秒|
|---|---|---|
|Walk CoreCLR|10.802→12.471|2.593→1.935|
|Walk NativeAOT|20.185→20.977|11.926→10.896|
|Gravity CoreCLR|11.016→12.411|3.452→3.028|

同Sourceの外側はWalk CoreCLR 3.942→7.294秒、Native 3.032→6.923秒、Gravity CoreCLR 1.513→1.447秒。failed後retryは各3.082→6.373／3.016→6.028／0.518→0.524秒。Gravity同process hitのreceiptは以前の実Build値を持つため、そのbuildMsを今回の実処理時間として集計しない。全9測定のgame変更時engine bundleはcache hit。原本全sampleと費用は `performance-summary-v1.json`。

MSBuildの依存処理は減ったが、engine入力／package／製品の追加照合で総待ち時間とWalkのhit待ちが増えた。今回はBuild境界の分離を完了し、総時間の高速化達成とはしない。受理したengine証明の維持費用、常駐時の再利用、独立binary SDK／Native link境界は後続候補で、現在の完全bytes／変更拒否を緩めて速くしたとはしない。

## 失敗原本

`smoke-core-v1` は相対HintPathのMSB3245、`smoke-core-v2` は絶対pathの誤Join、修正後v3はpassed。相対参照の正規化前269〜281文字／後194〜206文字を観測し、legacy path長制限を有力候補とするが断定しない。`acceptance-v1` は重複hash削減のため中断、`acceptance-v2` はlockを持たないPhysics SDKが通常Buildへfallbackして分離受入に失敗。PrivateOfflineだけlock欠落を受理して最終v3で24caseを再確認した。NoBuild v1〜v4のschema／case guard／post-stage fallbackの失敗も保持する。

## 完了後の清掃

ユーザー依頼に従い、不要なテスト製品コピー、SDK専用cache、旧generation、空・重複wrapper logを整理した。約12.06GiBを削除し、9,669 evidence hashの保持、7 cache receiptの退避を確認。現在のgame／engine cacheとcompiler state、必要frontend／共有NuGet／工具は保持する。清掃結果は `artifacts/game-engine-separation-cleanup.json`（completed、最終567対象）。初回は自身の空wrapper logを選択して停止し、7対象だけ削除。出力先を対象外へ移して完了した。初回原本は `game-engine-separation-cleanup-partial.json` と失敗logに残す。
