preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 有限の魔法弾

AI用の魔法弾Sampleとして[素材索引](../ai-samples.json)へ接続する。安定IDは`vfx.magic-birth-path`。[AI参照metadata](ai-sample.json)にLive入口、複製するSource、調整点と対応範囲をまとめた。[実録画preview](preview.gif)はローカルに生成した場合のみ参照でき、リポジトリには含まれない。

`magic.json`をLive sourceへ指定する。公開C#で青白い芯、青紫の粒子残光、時刻指定の着弾burstを一つのGPU Effectへまとめる。炎SampleのSourceを使わず、このdirectoryの3個のC#だけで制作する。

1回の弾は.45秒に`(-1.1,.65,.1)`から発射し、制御点`(0,1.7,-.3)`を持つquadratic Bezierに沿って1.6秒後の2.05秒に`(1.1,.8,0)`へ到着する。芯のburst1は同じ曲線のballistic速度と加速度を使う。Rate60／寿命.65秒の残光は`GpuParticleBirthPathOptions`で出生clockの位置を評価し、その位置へ留まる。到着時に24個のimpact粒子を生成し、名目2.85秒で全粒子の可視表現が寿命で消える。境界のfloat丸めは終了直後の時刻で判定する。効果時刻をmoduloで繰り返さない。

core16／trail64／impact32の112slotと16個のpaddingを共通128slotへ収め、全Emitterを一つのdepth順で描画する。共有particle History2本と透明Surface／HDRのView History2本。HDR Forward→透明Temporal3→明示multiscale Bloom6→Target Toneを構成し、18Pass／14Compute／19Buffer／4Historyを宣言する。共有8Compute／11Buffer、透明Temporal1Compute＋2Color／1Buffer、Bloom5Compute＋1Color／7Buffer、Tone1Colorの構成で、既存Extended24Passと予算上限は維持する。

`MagicAppearance`は64²の芯、32²の残光、32²の火花をゲーム側で生成する。Data／Linear／Clampのstraight RGBA素材で、外部画像のruntime読込みは不要。青PointLightは単一の作者弾道へ追従し、到着時に有限pulseを加える。床、小標的、遮蔽boxは通常mesh／PBR Material。PointLightの局所影、実Scene衝突、連結ribbon、追尾や大量粒子は含まない。

床とboxの面が読めるように明示ambientとroom光を持ち、Camera半径3.8mで全弾道を見せる。粒子残光は小さな出生jitter、広いalpha envelope、寿命中のsizeから連なりを作る。隣接粒子の頂点を接続してはいない。

制作する入口（repository rootから新しい出力directoryを指定する）：

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
pwsh -File eng/engine.ps1 render showcase --watch --live-source assets/showcase/vfx-magic-lab/magic.json --output artifacts/vfx-magic/my-new-run --frames 240 --animation-step 0.016666667 --save-pipeline false
```

Windows CoreCLR／HDR Forward／GPU1が対象。`Scene.cs`の`Start/Control/End`と`CreateOptions`を変えると弾道、寸法、寿命・色・opacity曲線を調整できる。着弾時刻とLight、標的位置、Cameraも合わせて変更する。CPUで更新するのは有限controller入力、Cameraと一つのLight位置で、粒子ごとのCPU更新や通常Drawの画像readbackは追加しない。`FrameAt`は効果時刻とCamera時刻を別々に観察できる。

独立復元用の3素材と受理済みMaterial defaultsは描画後の`SaveCurrent`へ含める。初期Live保存とGPU checkpointを同じものとして扱わない。API／実GPU／画質・性能の確認結果と、未確認のGPU2／NativeAOT／SDK／他Targetは制作記録へ分けて記載する。

最終`focused-v2`はCPU／API／Cookを含む70確認passed、実GPUと全6回収観測を確認した。全3atlasを所有する描画後SaveCurrentは436,228bytesで既存524,288bytes内。全game bindingを外したcoldでschema3の有限snapshotとGPU packet／keysが一致し、3.2秒のGPU検査では全keys.Live0／Centers.Age1／全quad縮退、通常画像転送0を確認した。warm Historyの画像checkpointではない。Catalog v83は76確認、overview UTF8 32,664bytes。初回`focused-v1`はMagic検査専用Profileのfeature宣言不足で38件目に停止した原本を保ち、専用Profileを追加した。各確認ProductとLive Productの識別は専用進捗へ記録し、全root Buildや配布SDKの認証へ合算しない。

2026-10-09の凍結限定製品で、1080p producerから1440×810の共有Presentへ接続した`video-v2`240frame／Camera178変更、`profile-v1`180frame／Camera165変更を確認した。両runは18Pass／4History世代1、通常画像転送0、正常回収。Profileのwarm31〜180の150frameで33native query stageのfirst-startからlast-endまでのGPU全区間は中央値4.266192ms／p95 6.2255952ms、producer native peak694,510,800bytes。共有publication copyとconsumer Presentを含まず、安定60FPSやroot全体の認証ではない。[性能原本](../../../artifacts/vfx-magic-flight/performance-summary.json)／[公開出生点軌道契約](../../../spec/vfx-birth-path-v1.md)／[制作・検証記録](../../../plans/vfx-magic-flight-progress.md)。

[実録画preview](preview.gif)は960×540、simulationの4秒。10fpsの時刻で得た実Capture40枚をresize／palette変換し、Pillowによる同一frameの統合でGIF32frameとなった。durationは200ms、100ms×30、800ms、生成frameや補間を使わない。Capture間隔とGIF再生速度は実機FPSを表さない。Source、GIF、API契約を一緒に読み、時刻指定のimpact、粒子の残光、局所影のないPointLight、小型Sceneという制作範囲を保持する。repositoryのAI参照素材であり、配布SDKへの同梱は別工程。
