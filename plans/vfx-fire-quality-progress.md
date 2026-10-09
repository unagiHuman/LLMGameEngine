# 炎の実画面品質の改修

2026-10-09。ユーザーの「炎としてのクオリティーが高いとはいえません」という指摘を受け、[単体炎の初回](vfx-fire-appearance-progress.md)の機能確認から、素材・配置・時間方向の見た目へ戻った。初回の32確認は公開APIと所有の検査であり、炎の制作品質の合格を意味しない。

## 見た目の変更

初回は大きい中央taperを約41個重ね、HDR scale12で黄色い面と水平な裾が目立った。短い炎へ変更した候補も、3本のsheetが同じ羽・足型に見えた。3D密度のasset bakeは、塊または輪郭線へ寄りすぎたため採用しなかった。各候補のSourceと実Captureは `artifacts/vfx-fire-quality/source-v1`〜`source-v6` と `preview-v1`〜`preview-v6` に残す。

採用候補v7は、built-in ImageGenで作った16コマの炎寿命素材を使う。小さい出生片から成長、curl、裂け、消失へ進む。画像そのものと[正確な生成prompt](../artifacts/vfx-fire-quality/generated/fire-pyro-16-v1.prompt.txt)、[技術的import記録](../artifacts/vfx-fire-quality/generated/import-manifest.json)を保存する。セルごとのリサンプリング、local V反転、sRGBからlinearへの変換だけを行い、リサンプリング後のalphaを保った。燃焼流体や物理simulationの結果として扱わない。

現行[Scene](../assets/showcase/vfx-fire-lab/Scene.cs)はRate18／寿命1.05秒、約19生存、Radius.27、Aspect(1.15,2.05)、origin.y.16、size .45→1→.72→.12。縦速度のspreadと出生回転を広げ、有限swayを使う。HDR scale6／opacity.45、soft距離.055m、透明History weight.25。64slot／13Pass／4Historyを維持する。遮蔽物を小さく右へ移し、Cameraを近づけて炎全体を確認できる構図にした。Cameraと配置も違うため、旧Captureとの画素一致や同条件性能A/Bとして扱わない。

素材は64pixel×4×4、256×256／262,144bytesのstraight RGBA。lossless gzip 54,660bytesを73,685bytesの[生成C#](../assets/showcase/vfx-fire-lab/FireAtlas.generated.cs)へ埋め、Live Sourceの監視・hash対象へ含める。新しいBackend、Shader ABI、History、容量上限を追加していない。

実GPUのv7 sequence96／144では、同型の葉の反復と白い丸capが減り、明るい筋、曲がる面、内部の空隙が外形へつながることを確認した。中央の黄色と根元の丸い明部は残る。一般の高品質受入、物理燃焼、立体視／多視点のvolume、Sceneへの火の動的照明は完成扱いにしない。

## 検証の条件

エンジンを変更せず、前工程の `artifacts/vfx-fire-foundation/products/live-tuned` を再利用する。共有rootの並行Grid／Glare等のSource変更を今回の製品へ混ぜない。Probeも前工程の207 C#原本に今回のScene／atlas／cold検査だけを上書きした[独立検証Source](../artifacts/vfx-fire-quality/verification-source.json)から、受理済みエンジンDLLへのbinary referenceでBuildする。CoreCLR Buildは警告0／error0、22.01秒。Source SDKや全Engineを再Buildしたという意味ではない。

保存について、初回Liveの371,314bytesは起動前に作るShader／Plan中心のDPVで、atlasを含まない。初回ProbeのDraw後SaveCurrentは384,716bytesで、atlasのFTX2とMaterial defaultsを含む。前資料をこの違いへ訂正した。今回はinput MaterialのProgramBindingを全て外し、保存defaultsだけからcold描画する検査を追加した。Liveの初期DPV容量を、texture込みの保存容量へ読み替えない。

## 確定結果

[最終Probe](../artifacts/vfx-fire-quality/gpu-final/report.json)は34確認passed／failed0。この34にCPU14とGPU20を含む。別suiteへ合算しない。独立のbirth／寿命曲線／回転Quad／Bounds／depth rank、旧Cameraの対応点、同clock保持、死亡／世代交換／rewind、失敗候補の旧owner保持、旧11生成Source hashを再確認した。HDR数値fixtureはColor=One／scale12／opacity.5／soft.08を明示し、制作defaultsのscale6とは分ける。全5件のnative teardown観測はcreated=destroyed、live0、allocation0、poisoned=false。

今回のDraw後[SaveCurrent DPV](../artifacts/vfx-fire-quality/gpu-final/fire.dpv)は411,444bytes、既存512KiB内。保存したfire-material defaultsのappearanceAtlasのhash／256×256を照合した。入力の全Material ProgramBindingを除いた新ownerでも、保存defaultsだけからfinite／nonzeroの透明layerとexact particle state／独立Geometry oracleを確認した。GPU checkpointの保存ではない。Liveの初期DPVは368,777bytesで、引き続きtextureなしのShader／Plan保存である。

[最終Live集計](../artifacts/vfx-fire-quality/live-summary.json)は同じ受理済みエンジンProduct、Source hash `2eb0670a4e2c3d2fe936375124da4b9532bff40167862fab2129bf4f938ec96f`。1920×1080 producer→1440×810 consumer共有Presentを720frame、Camera719変更で確認した。query Profileなし、13Pass／4Historyは各generation1／frame721。通常画像readback／CPU転送0、producer335／335・consumer25／25・NT9／9・export9／9、live資源0と正常回収を確認。producer native peak682,255,424bytes。Captureありの品質確認で、性能A/Bや安定60の証明には使わない。

[改善した炎の実録画GIF](../artifacts/vfx-fire-quality/vfx-fire-improved.gif)はこのshared Presentの実Captureのみから作った。sequence12〜720を12frame間隔で60枚、960×540へ縮小、200ms／枚、12秒、1,905,119bytes。[生成台帳](../artifacts/vfx-fire-quality/gif-manifest.json)に原本とhashを残す。4秒Stop／4.35秒Start、6秒Move、8秒Kill／8.25秒Startを含む。生成画像はruntime texture素材だけで、動画のフレームは実GPUの描画結果である。

今回変更したruntime／Probe6Sourceの[最終snapshot](../artifacts/vfx-fire-quality/source-final.json)と独立検証Source、実行引数、製品の実行前後hashを保存した。on-disk製品の記録であり、loaded dependencyの自己認証とは区別する。[manifest](../artifacts/vfx-fire-quality/product-manifest.json)へ原本をまとめる。

素材・粒子の改修で、明るい筋、内部の抜け、曲がる先端は改善した。単一billboard素材の多視点・時間方向の連続性、中央の黄色と根元の丸い明部、煙／火花の構成とSceneへの照明は引き続き制作課題。Compositeと魔法弾のtrailへ進む前に、実表示の品質を独立に判断する。
