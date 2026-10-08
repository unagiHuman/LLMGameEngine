# GI更新の同期負荷削減

2026-10-07の「では改善をしてください」に対応。[前工程](resident-probe-capture-progress.md)／[公開契約](../spec/gi-update-background-preparation-v1.md)を参照する。原計画W70／W75、UE対応R11／A10の限定改善で、一般GI品質・無hitch・長期60FPSとは分ける。制作ロードマップの現在地は10.43。

## 実装

- 完成したProbe／visibility pairからのWithProbe・保存・候補生成を、受理済み不変データだけを読む背景CPU処理へ移した。active1／最新Source、strict／明示age、Scope取消、採用直前のSource検査を維持する。
- generic `IDevBackgroundStagedAssetProvider`を任意実装したproviderだけ、開始時のCPU検査・候補Snapshot・GPU入力構築を背景へ移せる。未実装providerの従来経路を維持。Sessionや任意providerのPrepareを勝手にTask.Runしない。
- `PreparedRendererSet`の公開factory overloadは既存single laneで私有入力を生成・freezeし、呼び出したthreadをTake／Retire ownerとして維持する。expected count、取消、失敗、Completion回収を検査する。
- Sampleは受理Snapshotを私有bytesへ固定し、背景で完全検査／typed decodeする。accepted CacheVisualはworkerから触らず、候補全field／前後Visual全record／世代を照合し、最終Frameとreply budget・Source検査が成功してからtyped cacheを採用する。
- owned finite-validator製品があるPipelineでは、全float検査をGPUで行い、小さいflagだけを読む。上書きされるtransient／packing前成分の検査も保持する。owned製品が無い旧版だけ従来CPU全走査へ戻る。破損製品やDevice不足を暗黙に通さない。
- 背景Setで捨てていたColor readbackを省いた。最新Tick／Poseに対応する採用時の完全Captureとfull-State検査は維持する。必要時Captureの画像転送と通常共有表示を区別する。
- owner／background／IPCを別のbounded scalar診断へ記録。staged metadataの主Timingsは従来1件のまま、追加phaseは任意fieldとする。全State reply・保存・Plan／Shader ABI・wire上限を変更しない。

## 実測と確認

原本は`artifacts/gi-frame-budget`。16px Capture、実GravityGateのground／gate、単一pair、strict、常駐Capture／consumer再利用、1080p実Presentを同条件で比較した。対照`baseline-v2`は計測だけを追加した従来処理、`improved-v1`は最終修正。各1run、初回とgate除去の2更新であり、平均的性能や再現率の認証ではない。

|ms|対照 初回|改善 初回|対照 gate除去|改善 gate除去|
|---|---:|---:|---:|---:|
|staged準備開始IPC|319.051|17.491|171.302|40.305|
|採用assetCommit IPC|194.989|121.836|204.525|97.674|
|採用時sample間隔|285.875|221.795|278.975|160.575|
|全sample間隔最大|340.005|221.795|278.975|160.575|
|採用までsample wall|2,487.081|2,205.840|1,847.122|1,657.105|
|sample間隔中央値|10.873|10.976|7.575|7.011|

開始前の同期WithProbeは約62／25ms、asset Prepare約47／23ms、PrepareVisual約31／13ms、provider Begin約164／103msだった。最終版ではpublicationとprivate検査を背景へ移し、開始要求のsnapshotは11.707／4.377ms、background Beginは3.303／35.486ms。後者の2回目にはfreeze .379ms／Set開始 .309ms以外のowner処理が残るため、開始が常に1msとはしない。

最終採用のowner phaseはVisual .187／.036ms、最新State準備14.313／10.590ms、providerの最終GPU／Frame24.476／23.522ms。これらの和をIPC全体や画面停止時間と同一視しない。Session採用・再検査・reply／audit保存・consumer切替等がさらに含まれる。前工程の1,409ms sample間隔は今回の対照では再現しておらず、1.4秒→160msと直接比較しない。

CoreCLR Consoleは対照／改善とも34確認passed。通常共有表示の画像readback／CPU転送0、Play中の旧Tick／Present継続、Source staleで旧TPB／epoch／接続／warm History保持、誤旧connection拒否、exact Restartの別PID1080p再表示、consumer／producer／Capture／背景候補の正常回収を確認した。

保存CubeのDiffuse／Specular全mip／visibility計33,600bytes・8,400float・36 face-mipは全bits一致。TPB／Run／Source署名と画面RGBA全画素比較は別である。finite transient104／packed84確認passed（CPU確認を含む）。上書きNaN、末尾NaN、packingで捨てるwのNaN、旧owned製品のCPU fallback／正常回収を確認。検査の複数同時faultはGPUのresource順を使い、CPU旧順と同じ最初のfaultを保証しない。

Console／PipelineProbe Buildは0警告・0エラー、NativeAOT Runner publish成功。既存scalar／config／新旧IDのNative sourcegen確認も成功し、Nativeの自動GI全GPU・追加timing fieldのNative実wire確認とは分ける。最終run中に取得したsrcの712 C#／projectファイルhashの比較は変更0。完全依存閉包や全期間の凍結証明ではない。

`baseline-v1`は最初のConsole BuildでRID無しのrestoreを行ったため、Runnerのlocked win-x64 restoreでNU1004となった失敗原本。win-x64の固定依存へ戻し、別出力のv2で比較した。最初のNative contracts起動はdevelopment route flag不足で通常Sampleになったため、当該workspace executableだけを終了し、`--development-suite`付きv2で確認した。失敗原本を上書きしていない。

## 次の優先

約222／161msの採用sample間隔が残る。次はassetCommitのfull Snapshot複製／再検査、replyとauditの保存、consumer接続・Present境界を分解し、完全保存・最新性・失敗旧版保持を守ってowner処理を縮める。その後にproducer Device／Pipelineの世代再初期化やCubeの資源更新を検討する。今回の背景化をhardな16.7ms予算や無停止の完成として扱わない。

一般Sceneの漏れ／連続変化・時間blend、複数Probe／GPU積分／ray／多bounce、SDK／Native自動GI全GPU／他Target、長期60／LLM制作評価／全旧回帰／CI／正式保存点、2 Probe完全保存容量は後続。commit／pushは行っていない。
