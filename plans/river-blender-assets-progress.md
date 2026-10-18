# River Spear：Blender MCPによる鮎と石

2026-10-18。既存の鮎を流用し、川石4種類をBlender MCPで作成。専用worktree `codex/river-fish-life` でPR #9へ追補する。

## 制作・接続

元の `artifacts/blender-ayu-20261018/ayu.blend`（SHA-256 `88c480cff1bf8e1374162e1bb15bec7cc0d1b00b9a228b11ab35ca525de99d0c`）を変更せず、評価済みコピーへ軽量化・atlas変換を適用した。体とひれ14,792三角形＋尾2,976三角形。銀色、オリーブの背、黄色い肩の斑点、脂びれ、えら・目・口、二股尾を継承した。元の約22cmに対し現行ゲーム内は3倍の約66cm。胴体proxyは半軸250mm／半径65mmの向き付きcapsuleに調整。

石は花崗岩・粘板岩・緑色石・砂岩を意識した4つの創作。低周波の非対称形・磨耗面・鉱物模様・局所的な明るい筋を作成し、各2,068三角形。大岩は既存ellipsoid proxy内へ収め、小石の実Mesh最下点を川底へ接地した。

[編集SceneとGLB・制作script](../assets/gameplay/river-models/README.md)。ゲームは6 FMV1 Meshと512² RGBA atlasを2枚Assemblyへ埋め込む。公開Mesh／Texture／Scene APIだけで接続し、エンジン本体や作品専用ホストの追加はない。Windows・WASMともBlender／原本／checkoutを実行時に参照しない。

## 検証

- Windows CoreCLR build：警告0・error0、15.05秒。実RTX 4070 Laptop GPUの既存8検査passed、通常290Presentのmapped画像0・Consumer画像転送0、終了時全回収。近景／全景の1920×1080 Capture、水面有無の同Tick比較、短いCamera切替、固定64Hzの採餌→撹乱→復帰を既存経路で確認。
- CPU：35条件passed。縮尺／+X向き、4種類のdistinct geometry・portable予算・proxy包含、小石接地を追加。既存の因果的行動、連続命中、保存復元、30／60／144Hz表示時の同結果を維持。
- NativeAOT-LLVM：同じ43Tickの捕獲入力と7つの生活checkpointでCoreCLRと状態・Saveが完全一致。84 instance／3page、invalid input／save保持。

生記録は `artifacts/blender-river-20261018/`。Blenderの静止確認画像は `assets/gameplay/river-models/river-assets-preview.png`。GPUの実CaptureとBlob hash、ブラウザ・配布の結果は別のreceiptに記録する。

## 制約・品質

静止鮎を利用した尾だけのhinge animationで、骨格や胴体のしなりはない。Windows／Web共通opaque profileに合わせ、ひれの透過と元の微細Normalを省略。大岩は保守的なproxy、小石は従来どおり装飾。既存の水面反射の筋、単純な岸、川底の見え方は残り、水面を含む写実画質・自然な遊泳全体・安定60FPSは未受理。今回の制作と機能検査を水面品質の受理へ読み替えない。

初回に元のobject scaleをFMV1へ適用していない書き出しを検出し、world transformを適用して修正した。旧curve由来のzero normalは退化triangleを落とし、有効face normalによる補完へ修正、全Meshの有限性を確認。初回sandbox内Build／preview／Site同期の通信失敗と修正前のCPU例外は生ログに保持する。

ブラウザの実Chrome／WebGPU検証14条件passed、終了後ownedResources=0／logicalGpuBytes=0／errors=[]。Windows独立配布物の既存8条件passed、通常プレイCook=0。Webの記録ダウンロード操作でブラウザ接続が失われたため、新しい同版タブで再検証して画面のreportを保存した。

[同Tickの近景](../docs/evidence/river-blender-assets-20261018/near.png)／[全景](../docs/evidence/river-blender-assets-20261018/overview.png)／[水面なし](../docs/evidence/river-blender-assets-20261018/near-clear.png)と[検証receipt](../docs/evidence/river-blender-assets-20261018/evidence.json)。元rootのHEAD・611 status行・index hashは開始時と一致。

既存のowner-private試遊サイトへ同じWeb配布を反映。Site source `8a246ded34650ae6fca1ee8687669ff3e3c1b549`、deployment `appgdep_6ad42c0418cc8191b4dff328c61b9ea4` succeeded。アクセス範囲は変更していない。命中proxyを変えたため、旧設定のSaveは従来のworld署名検査で拒否される。自動移行は今回実装していない。
