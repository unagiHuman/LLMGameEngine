# River Spear・共通入力の追補（2026-10-18）

PR #7のレビュー対象c0547f4を基点に、専用worktreeの`codex/river-spear`で実装した。元の`codex/learning-walk-experiment`のHEAD 6a2284f・index SHA256・611件の未コミット状態は前回保存点と完全一致。rootの別開発は統合していない。PR #7は今回マージせず、後続差分として扱う。

## 変更

- Web終了後のfocus／blur／visibilityはphaseを先に検査し、破棄済みWASMへ問い合わせない。終了表示は保持したホスト情報から出す。
- keyboardと画面方向ボタンが同じ`GameInput`を使い、Tick前に離した短押しを一度だけ残す。
- 通常移動は最新のユーザー指定どおりゲーム軸の+X右／+Z前。既存world入力テープは維持。投影による画面方向補正は明示用途だけ。
- ポインター位置・押下時aim・sequenceと次Tickでの一度だけの消費を両ホストへ追加。Camera逆投影は共通`PointerInput`。停止／見た目変更／focus／終了で古いクリックを破棄する。入力記録は直近8192Tickの量子化aimとprimary、Camera版・欠落数を含む。
- 作品が見た目の名前・色補正と共通Planを定義する。未宣言のWindows候補は黙って昼へ読み替えず拒否する。
- `RiverSpearSession`／`SpearWorld`に、固定透視Camera・6匹の遊泳・有限の突き／引き戻し・魚と石と川底の最初の3D接触・4匹獲得を実装。魚の選択や自動追尾をせず、モリ先端と魚の相対sweepを使う。Save契約は整数値を文化設定と独立に記録する。

APIと制約は[公開契約](../spec/code-game-pointer-v1.md)、制作入口は[サンプルREADME](../src/Samples.LanternTrail/README.md)。

## 最終検証

|対象|結果|
|---|---|
|CPU mechanics|24条件passed。静止命中、移動の先読み、早い／遅い空振り、石遮蔽、川底、二重獲得、sequence再送、クリック後に照準を動かす、途中Save復元、不正Saveと退化aimの原子拒否、文化設定、透視逆投影、30／60／144Hz表示頻度での同一結果|
|Web host unit|13条件passed。終了後focus、短いtouch押下、押下座標の固定、focusと予約操作、保存の分離を実際の共通moduleで確認|
|Windows実GPU|7条件passed。短いmouse down/upと後続moveを一受信単位へ送り、元のaimへの命中、停止中の破棄、保持による非連射、4匹獲得、資源回収を確認。288共有Present、通常mapped／Consumer画像bytes 0|
|Windows既存ゲーム|保存失敗・F5/F9とworld軸の実キー操作を含む29条件passed。明示ScreenPlaneInputの旧用途も維持|
|独立Windows Player|移した205ファイル／90,961,659bytesの自己完結CoreCLR製品。SDK・工具のないPATH、無効DOTNET_ROOTで8条件passed、Cook 0・全回収。別PCの実行証拠ではない|
|NativeAOT-LLVM|3作品でCoreCLR最終state／Save完全一致。不正Save／入力の旧状態保持。魚172Action Tick、Lantern206Tick、Clockwork99Tick。既存2作品は近遠各4方向のworld軸確認|
|実ブラウザWebGPU|最終魚版の14条件passed、GPU errors 0、通常pixel readback 0。通常のcanvasクリックでもshotsとsequenceが一度進むことを確認。終了後に別タブへ移動・復帰してconsole error／warnなし、ownedResources／logicalGpuBytes 0|

証拠は専用worktreeの`artifacts/river-spear/`。`mechanics-shipping.json`、`host-shipping.json`、`gpu-shipping/spear-gpu-report.json`、`safety-v4/safety-report.json`、`isolated-user/verification/*/runs/*/player-report.json`、`browser-shipping.json`、`shipping-web-*/nativeaot-wasm.json`、`shipping-inventory.json`、`workspace-preserved.json`を保持。v1〜v3のWindows mouse検査失敗は削除していない。テストが1440×810を仮定した座標と、実client矩形による正規化が合っていなかったため、検査側も実client寸法を使うよう修正した。

Web最終Source hashは`57150defa59e395751003afe54b01fdc363838ab514d81d59d44f6cc9bea7a38`（253入力）。Windowsはcook-runのsources.jsonと各Capture receiptで実Source／Engine／Game／Host DLLを照合する。Build時Git親revisionはc0547f4であり、未コミット差分はファイルhashで固定した。後から別commitの実行証拠へ付け替えない。

## 配布と絵の確認

Windows製品は`artifacts/river-spear/shipping-windows/player`、ZIPは同じ親の`RiverSpear-Windows-x64.zip`（39,971,943bytes）。Web製品は`shipping-web-river-spear/site`。既存二作品も同じSource hashから再生成し、Siteへ置いた46／52／52payloadの全byteを配布manifestと照合した。

既存Sitesを同じowner-private範囲で更新した。ソースcommit `1c9c2d6aa1afb81b2460137ce4b10ac9d108f74e`、deployment `appgdep_6ad40f5db2f08191987652d0b55fa6fc`はsucceeded。[River Spearを遊ぶ](https://llm-game-lab-lantern-clockwork.red-kiwi-9143.chatgpt.site/river-spear/index.html)。

Windowsは同じSource／runtime・Tick0・照明・History0で1920×1080の近景と全景を取得し、Camera以外の状態を変えず24段階の中間距離も実Presentした。魚の輪郭、岩、モリと照準は追えるが、丸い魚body／角張った尾、直線の岸、単色の水中、弱いglintは試作の絵。Webは影とFXAAを省略するため輪郭と接地の見え方も異なる。自然な川・水面の画質は未受理。屈折・反射・一般物理・岩回避AI・音・別GPU／別PC・安定60FPSは今回の認証に含めない。
