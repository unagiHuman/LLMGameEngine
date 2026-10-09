# 魔法弾・出生点軌道の制作と確認

2026-10-09。炎の成果を`codex/vfx-campfire`の`d0af0eff20a398a308ae212dc7ea7e2e0851dd26`へcommitし、originへpushした後、次のエフェクトとして青白い魔法弾を制作した。[公開契約](../spec/vfx-birth-path-v1.md)／[制作Source](../assets/showcase/vfx-magic-lab/Scene.cs)／[ガイド](../assets/showcase/vfx-magic-lab/README.md)。魔法弾の変更は炎のcommitには含まれない。

現在のroot checkoutと既定indexを保持し、炎のcommitは既存VFX tipを親にした独立snapshot branchへ作成した。173 fileの限定Rendering／Vulkan閉包とVFX成果を保存し、CoreCLRの通常ProjectReference Buildを確認した。他セッションの物理・ECS・学習などの未コミット変更を含めていない。`artifacts/vfx-commit/commit.json`／`push.json`へroot HEAD／index不変とremote exact commitを記録した。

## 制作結果

- .45秒に発射、1.6秒の二次Bezier相当の飛行、2.05秒に青紫の火花を24個発生。残光は出生時刻の曲線上へ置き、出生後はその場所へ留まる。
- core16／trail64／impact32とpadding16の共通128slot。単発shotを有限timelineで宣言し、rate60／残光寿命.65秒、impact寿命.8秒。約2.85秒で終わる演出を3.2秒で検査する。
- 3Data atlasは64²＋32²＋32²、RGBA8計24,576bytes。床、壁、標的、手前box、軌道へ追従するPointLight、有限の着弾pulseを公開C#から構成する。
- 共有粒子8Compute、透明Temporal3Pass、multiscale Bloom6Pass、Target Tone1Passの18作者Pass／14Compute／19Buffer／4History。既存24作者Passと64MiBの既定StorageBudgetを維持する。

初回previewは背景が暗く、残光が粒ごとに途切れて見えた。材質・明示ambientとroom光、Camera距離を調整し、trailのalphaを広げ、出生jitterを減らした。弾道・capacity・rate・寿命・atlas bytesは維持した。

出生点軌道のために`GpuParticleEmitterOptions.BirthPath`、有限`GpuParticleBirthPathOptions`、Computeの`GpuParticleBirthPathAuthoring.Evaluate`を追加した。section Origin＋出生clockのBezier offset＋spawnをBirth.xyzへ保存する。現在clockで旧粒子を追従させず、現在／前回Geometry、透明Motion、sort、Boundsを同じ保存Birthへ接続する。新しいHistory／packet形式は追加しない。pathだけsnapshot schema3へ保存し、旧nullのschema1／2を維持する。

## 確認対象と原本

今回の製品は、前工程の凍結VFX閉包へBirthPathのAPI6 file、Catalog v83、新focused checksとMagic Sourceだけを適用した。rootの並行描画変更全体を採用していない。accepted Core／Live hostを使うWindows CoreCLR／HDR Forward／GPU受付容量1が対象。全root Build、GPU2、NativeAOT、SDK、他Targetの認証とは区別する。

原本は`artifacts/vfx-magic-flight/`。`source-v1-before-build.json`、`source-v2-before-probe.json`、最終`source-v3-before-probe.json`と`verification-source/`、`game-source-v1/`／調整後`game-source-v2/`、`products/engine-v1`／`live-v1`／`probe-v1`／`probe-v2`を保持する。Build logs、各execution receiptのProduct／Source hash、`performance-summary.json`、GIFのsource PNG hash台帳を保存する。

LiveのVulkan DLLはwin-x64のAMD64／PE32Plus、ProbeのProjectReference成果はRIDなしAnyCPU／PE32／32BitRequiredなしで、x64のCoreCLR processで検査した。Vulkan実Source／csprojの差分0、全15,111 MethodDefinitionの名前／signatureと14,988 body／1,226,412 IL bytes、RIDのobj prefixを除く全323 PDB Document checksumは一致。107生成Documentのpath、PE targetとMVID／PDBが異なるためDLL hashは違う。`product-provenance.json`へ別Productとして識別し、同hashと扱わない。同Productを使うvideo-v2／profile-v1の比較とは区別する。

凍結後、root Catalogは並行する海波面の登録でv84へ進んだ。BirthPathを含む`vfx.gpu-emitter`契約の内容は凍結v83と同じで、差分を`parallel-root-catalog.diff`へ保存した。今回のCatalog76／32,664bytesは凍結v83の確認であり、root v84の確認結果へ読み替えない。後発の別Sourceを追って成功suiteを再実行していない。

エンジンと最終Probeは警告0／error0。Catalog76確認passed、v83 overview UTF-8は32,664bytesで32,768bytes内。初回focused-v1は38件目のMagic Cookで必要feature `transparent-layer-history-appearance`の検査側Profile宣言不足により停止した。失敗原本を残し、SampleのAppearanceScopeを維持して専用Profileへfeatureを明示した。

最終`focused-v2/report.json`は70確認passed（CPU/API/Cookを含む）、GPU passed。独立double Bernsteinと旧timeline oracleからrate／burst／Move／ringのBirth、global ID、generation、現在／前回shape・Geometry、Camera Motion、depth sort、Bounds／dead包絡を検査した。同clock／pauseでBirth保持、rewind再構成、候補失敗の旧owner保持、null-pathの旧生成Source完全一致、schema1／2維持とstrict schema3を確認した。

Magicの受理後SaveCurrentは436,228bytesで既存512KiB内、実3atlas込み。bindingなしの新ownerで4Historyがcoldから始まり、同出生state／packetを復元した。3.2秒に全Live key0、全age1、quad全cornerが同位置のradius0へ縮退し、通常転送0を確認した。各accepted／rejected／cold ownerの6回収台帳はすべてcreated=destroyed／live0／allocation0。件数を過去suiteと合算しない。

## 実GPUの録画と費用

同じLive Productと調整後Sourceで、video-v2は固定animationStep1/60の240frame、Camera178変更、Profileなし。profile-v1は180frame／Camera165変更。Cameraは演出の前後に止まるのでframe−1を変更数としていない。producerの実Captureは1920×1080、共有Presentは1440×810。両runで4History世代1、通常画像転送0、producer／consumer／NT handleの回収を確認した。

video-v2の6frameごとの実40枚を960×540へ縮小・GIF palette変換した。[実録画](../assets/showcase/vfx-magic-lab/preview.gif)は4秒。静止した同一画像がPillowで統合され32GIF frameになり、冒頭200ms／中間30枚各100ms／末尾800msで総時間を保持する。補間や生成画像は加えない。再生のcapture間隔は実機FPSを表さない。初回encodeの40GIF frame固定検査が止まった原本も残し、同一画像の統合を台帳へ明示した。

profile-v1のseq31〜180、150件でnative33stageのtimestamp clock／順序／delta合計を検査した。first-start〜last-endのGPU span中央値4.266192ms／p95 6.2255952ms。粒子8Passのdelta和中央値.203296ms、透明Temporal3は1.058816ms、Bloom6は.619008ms、Toneは.302080ms。これら群の中央値を足して全中央値としない。共有publication copy／Present／scanoutはこのspanに含まれず、安定60FPSの証明ではない。

producer native peakは694,510,800bytes。初期Live DPVは256×144の432,066bytesで、focusedの実受理Material全3atlasを含む`SaveCurrent`436,228bytesとは別原本。初期DPVの数値を完全owned保存量へ読み替えない。

## 品質の範囲と次

飛行の芯、曲線に残る発光、床／標的への青い光、着弾火花の段階が実画面で読める制作入口。背景は簡素な検査Sceneで、現状の残光は柔らかい粒子の連なり。細いribbonの連結、先端の複雑な渦、接線方向へ整列した衝撃spark、屈折や局所光の影は未完成。

着弾位置・時刻は明示timeline。Scene collisionの結果ではなく、impact velocityの乱数も球面一様分布としていない。任意Curve／attachment pose履歴、GPU checkpoint、indirect大量粒子、GPU2／Native／SDK／他Targetは今回の範囲外。次の制作は連続したribbonと先端のdetail、衝撃波・消散を、保存・Motion・sort・既存予算へ接続する工程として扱う。
