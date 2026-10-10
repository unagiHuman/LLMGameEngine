# 単体の炎・寿命曲線・HDR放射の進捗

現在の素材・粒子設定と34確認／実録画は[炎の実画面品質の改修](vfx-fire-quality-progress.md)を参照する。以下は初回の機能実装・32確認と旧素材の履歴であり、炎の制作品質の合格を意味しない。

2026-10-09。ユーザー指定の制作順「炎単体 → 炎・煙・火花のComposite → 魔法弾・trail」の最初の工程を実装・代表確認した。[公開契約](../spec/vfx-fire-appearance-v1.md)／[サンプル](../assets/showcase/vfx-fire-lab/README.md)／[実画面GIF](../artifacts/vfx-fire-foundation/vfx-fire.gif)。複数Emitterとribbonは[次工程の設計](vfx-composite-effects-design.md)で、未実装。

## 実装した範囲

`RenderScalarCurve4`と`RenderColorCurve4`のimmutableな4点寿命曲線、公開appearanceの色／opacity／HDR radiance、公開Shapeの縦横比／サイズ／出生回転／角速度／有限sin swayを追加した。現在のGeometry、旧clockのshape、旧Cameraによる対応点を同じ式で計算する。保守Boundsを既存Geometry guardへ接続し、旧Shape=nullの生成順、旧SpriteMaterial、32byte頂点、schema、上限を保持する。新Backend分岐を作っていない。

炎サンプルは64slot、Rate28、寿命1.45秒、4×4／32pixel tileのstraight RGBA atlas、HDR scale12、全体opacity.25、soft距離.08m。game側のtaper／advected noise／heat core素材に直接Image透明Temporal、Bloom、Toneを接続した。13宣言Pass、4History、particle Compute8＋View pack1の計9 Computeで、既存Extended24Pass／4History内。実画面で密な柱状coverageと矩形の下端を確認した後、atlasの透明外周とopacityを調整した。一般の炎の画質受入、燃焼流体、動的な火のScene照明は完成扱いにしない。

## Sourceと製品

実行場所はrepository root。既存branch／未コミット変更を維持し、Git変更は行っていない。最終製品は `artifacts/vfx-fire-foundation/products/probe-tuned` と `products/live-tuned`、Windows CoreCLR。両Buildは警告0／error0。564対象Sourceの[Build時snapshot](../artifacts/vfx-fire-foundation/source-at-build-tuned.json)と[実行後差分](../artifacts/vfx-fire-foundation/source-after-runs-delta.json)を保存し、実行後差分は0。ProbeとLiveのCore／Rendering／Vulkanは同じbytes。

|DLL|SHA256|
|---|---|
|Engine.Core|9966a51b17dfa74f35d7f94d63cebee564d03a1be6b909d62e4672307d5ef5a2|
|Engine.Rendering|8b1277f18da0874b21c7abc69bf77cd11a10aac1f55839bd3da92854467eb5b8|
|Engine.Rendering.Vulkan|b6dc50f3a13a008979dd31cf651235f3c33d443438b840c59305c33f3be220a7|

先行Probe／Live、調整前のprofile、途中の失敗も同artifact配下に残す。[最終製品manifest](../artifacts/vfx-fire-foundation/product-manifest.json)は製品hash、選択した20ファイル、検証原本への参照をまとめる。Source snapshotは関連project／sampleを対象とした原本で、dirtyな共有rootの全変更が本工程だけに帰属するという意味ではない。Launcherの実行引数／環境／実行前後の製品hashは `execution-*.json`。on-disk製品の記録であり、loaded dependencyの自己認証とは区別する。実行後の文書更新では[差分](../artifacts/vfx-fire-foundation/source-after-docs-delta.json)にサンプルREADMEだけが現れ、runtime Source差分は0。新規4文書の相対リンクと検証wrapperのPowerShell構文も確認した。

## 確認結果

- 最終[GPU32確認](../artifacts/vfx-fire-foundation/gpu-tuned/report.json) passed／failed0。この32にCPU14が含まれる。別[CPU14](../artifacts/vfx-fire-foundation/cpu-final/report.json)は見た目調整前の同APIの確認履歴。調整後もGPU32内で再確認した。
- [Catalog76確認](../artifacts/vfx-fire-foundation/catalog-final.log) passed。v76／Plan27、全summary32,366bytesで32,768bytes以内。同じRendering DLLでの確認で、Compute全suiteへ合算していない。
- 独立の有限birth列、4点曲線、整数generation位相、sin変位、回転Quad、全頂点Bounds、alive／depth／slotのpermutationを照合。寿命の曲線境界、8slotへの10birth追加と世代交換、死亡、rewind、最大Aspect4／size4／sway各1m／frequency8／角速度範囲を確認。
- 現在／旧shapeの代表誤差は約4.0e-7／3.2e-8m。旧／現Cameraのrollを変えた57pixelの独立対応点照合はUV誤差約3.95e-6、depth約1.19e-7。最大shapeの頂点誤差約1.15e-5m。単独birthのHDR layer RGB>1と有限値、同clockのstate保持、通常GPU-only、失敗appearance候補の旧owner保持、保存したProbe DPVから作るcold ownerでのstate／Geometryを確認した。このcold検査は同じgame FrameのMaterial ProgramBindingからatlasを再供給している。
- 以前受理した直接Temporalのowned DPVと、旧粒子8＋Temporal3の11生成Source hashが一致した。今回のshape/materialを旧SpriteMaterialへ暗黙適用しない。
- 全5件のnative teardown観測はcreated=destroyed、live0、allocation0。これは観測台帳の件数で、独立資源寿命の総数へ合算しない。

失敗原本は `cpu-first` と `gpu-final`。前者はparticle Compute8にView pack1を含めない検査側の期待値を訂正。後者は最大swayでちょうど整数周期を選び、数学的に同DepthのcenterがGPU sinの約1e-5m以下の丸め差で並び替わったケース。Bounds／頂点は合格していた。非同順位の四分の一周期へ検査時刻を変更し、sortを含め最終passedを得た。エンジンの許容誤差を広げる修正はしていない。

## 実1080p共有表示と費用

最終同Live製品／同Source hash `5950afe3a60ee5b4c185c00113a44ae6bcc377e5ad2035f96f8c52022259ab61` を使用。1920×1080 producerから1440×810 consumerへの共有Present。[解析](../artifacts/vfx-fire-foundation/metrics.json)とlauncher原本へ記録した。

|run|frame／Camera変更|History generation／frame|結果|
|---|---:|---|---|
|profile-tuned|180／179|各1／181|通常画像転送0、全回収|
|noprofile-final|600／599|各1／601|query Profileなし、通常画像転送0、全回収|
|preview-final|720／719|各1／721|停止／再開／Move／Killを含む実Capture、全回収|

profileのwarm sequence31〜180、150timestampのproducer GPU合計中央値3.441／p95 5.620ms。粒子8 Computeの合計中央値.130ms、透明Temporal3合計.906ms、Bloom単独.290ms。reported pass値は前Passのendからの区間を含み、Shader自身のend−startだけを表すものではない。consumerや物理scanoutを含まない。native peakは682,058,816bytes。GPU高速化の比較結果や長期安定60の認証ではない。

NoProfileのwarm非Capture569返信は中央値11.944／p95 13.464／最大24.723ms。previewは頻繁なCaptureで返信p95 60.114msとなるため性能比較へ混ぜない。通常画像／CPU画像転送は全run0。profileのproducer335／335、consumer25／25、NT9／9、共有export／process／slotの回収も正常。全runの台帳はmetricsへ保存した。

Liveの保存DPVはsave-size256×144で371,314bytes、512KiB内。Shader／Plan／有限inputを含むが、この`pipeline-revision1.dpv`のMaterial library defaultsは空で、atlas textureは含まない。atlasはSceneのMaterial ProgramBindingから供給する。これは表示1080pのpacket容量や、完全なasset-owned saveの確認を意味しない。

Draw後に`SaveCurrent`したProbeの`gpu-tuned/fire.dpv`は384,716bytesで、Material defaultsにatlasの128×128 RGBA8／FTX2 65,560bytesと4 field bindingを含むことを保存bytesから確認した。ただしcold検査は同じgame FrameのProgramBindingからatlasを再供給しており、DPV defaultsだけからtextureを使う経路のGPU確認とは区別する。新ownerの粒子stateは保存した有限inputからcold再構成し、GPU checkpointは保存しない。

GIFは実共有Presentのsequence12〜720、12frameごとの60枚を960×540／200msとして連結した。余分なCapture8を除いて時間間隔を揃え、補間生成frameを作っていない。[原本・方法](../artifacts/vfx-fire-foundation/gif-manifest.json)。

## 次の作業

次は[共有EffectSystem](vfx-composite-effects-design.md)。最大3Emitter・各8section・総128slotの明示範囲で、異なるrate／life／velocity／shape／atlasを共有packet／packed stateへ載せる。global identity／global sort／旧pointを先に小GPU oracleで検証し、炎＋煙＋火花の実Liveへ接続する。その後に魔法弾のcore、連続ribbon、impact burst、aftermathへ進む。現在の16sectionのMoveを毎frameのattachmentとして使わない。連続pose、local／world空間、ゲーム由来event、Effect instance寿命／poolも公開契約を決める必要がある。

複数Emitter、ribbon／trail、cone／mesh spawn、drag／curl turbulence／attractor、歪み、動的な光、GPU2、NativeAOT、正式SDK、他Target、大量粒子／indirect、一般制作品質と長期安定60は残務。今回の32件をそれらの受入へ拡張しない。
