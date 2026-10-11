# 参照画像を目標とする焚き火のブラッシュアップ

2026-10-10。ユーザー指定の夜の森の焚き火を目標に、既存Campfireの炎とSceneをゲーム側の公開C#から改修する。[制作契約](../spec/vfx-campfire-reference-v1.md)。実測12入力を凍結し、対象検査・実録画・短期Profileまで確認した。末尾の改行整理は原本を保持して別途照合した。参照と同等の品質は未認証。

## 制作したもの

立てた5本の薪の根元へ6本の体積flame laneを配置し、上方向へ動く2 octaveの連続3D noiseと侵食、白熱した芯をゲーム側媒体式で制作した。従来の体積だけでは細いhot筋が弱かったため、保持したimport炎素材の公開mipから128×128／16frameを取り出し、同じ共有Effectのflame slotをsprite補助層として使う。3D密度とspriteの同時合成は芸術的な近似である。

煙の出生を薪の上方へ移し、opacityを抑えて薄い上昇流へ調整。火の粉は上向きに細くし、速度・寿命・age応答を変更した。128slotと4Historyは維持する。有限schedule、共通clock、出生点curl、global sort、保守Boundsを既存の公開契約へ接続し、新しいEngine機能を追加しない。

薪の先細りと縦溝、炭42個、周囲石14個と散石6個、奥の幹10本、暗い背景板、広い地面を追加した。石の大きさ・幅・高さ・傾きと配置を変える。暖色PointLight、弱い月光、炭の発光を同期し、Bloomを調整して根元の暖かい照り返しを作る。局所光の影は追加しない。

土／樹皮のbitmapをbuilt-in image generationで作り、原本PNG・prompt・provenanceをSample内へ保存した。2枚とも実原本1254×1254、runtimeは同一RGBAをlossless gzip化して保持する。C# Texture importで512×512／Srgb／Linear／Repeat、基底を含む10 mipへ取り込む。原本の描き直しやpixel編集は行わない。Bark画像の縦方向とLogの長軸UVを合わせ、通常のScene BaseTextureへ接続した。

## 固定する制作境界

受理済み `artifacts/line-renderer/products/live-v2` の全Engine／Live DLLを再利用する。今回Engine／Backend／ABI／保存schemaは変更せず、rootの並行海SourceをこのSampleの凍結製品へ読み替えない。閉包は9 C#＋`fire.json`＋2 runtime gzipの12入力。補助PNGとprovenanceを閉包のruntime件数に合算しない。

21作者Pass／15Compute／20Buffer／4History、16step、128slot、1080pの公開StorageBudget128MiBを維持する。3 Particle atlasは炎128×128／煙64×64／火の粉32×32。scene-owned土／樹皮512 mip textureの容量はPipeline owned atlas保存とは別に記録する。既存24Pass／4History、Native32／nodes4096／resources8、owned512KiB等の上限は維持する。

`CallerFilePath` に基づき素材を読むため、Sampleを複製する場合はruntime gzipを含む相対構造を保ち、複製先のC#から再コンパイルする。cold Pipeline保存だけでcaller Scene geometryやこの2 textureを配布済みとはしない。

## 途中候補と保持する失敗原本

原本は `artifacts/vfx-campfire-reference/` の各 `stage-vN`、対応log／execution JSONへ保持する。失敗候補を成功候補で上書きせず、検査の許容値やEngine上限を緩めて通過させない。

|候補|結果と修正理由|
|---|---|
|stage-v1|constructorで `GPU_BILLBOARD_SHAPE_OPTIONS` 拒否。shape設定を公開範囲へ修正。画面成功扱いにしない|
|stage-v2|constructorで `GPU_EMITTER_OPTIONS` 拒否。変更した出生位置を明示origin boundsへ合わせた|
|stage-v3|constructorで `SHADER_NATIVE_SIGNATURE`。Nativeの引数type／semanticと宣言を合わせた|
|stage-v4|Live compile後、Cookの `SHADER_NATIVE_BOUNDS`。64括弧の境界を超える式を公開outlined Nativeへ分割。Engine上限は維持|
|stage-v5|描画候補。支持外へ密度が漏れる見た目を不受理とし、field densityと温度要素を切り分けた。床端と森の黒い帯も確認|
|stage-v6|支持外のdensity漏れを修正した候補。最終確定・品質完成扱いではない|
|stage-v8|床端と石配置は改善したが、炎の侵食が強く白熱した連続部分が不足、幹と紺背景の差が巨大な黒い帯に見える。120／180実Captureを目視し画質を不受理とした|
|stage-v9／v10|noise gate・芯発光・Bark UV・幹／背景輝度を調整。強い体積が薪に沿った白い面へ見える品質を不受理とした|
|diagnostic-no-volume|同じScene／光／spriteでVolume amountだけ0とした180実共有frame。白い面が消え、主因が薪材質ではなく前面VolumeとDepth clipであることを確認。通常構成の認証へ合算しない|
|stage-v11|体積の中心／半径yを.32／.28mへ下げ、光を抑えた候補。上へ離れるspriteの塊が残るため速度・縦寸法を再調整|
|stage-v12|体積の発光を抑え、炎spriteをRate32／寿命1.1秒／上昇速度.35m毎秒／Aspect(.55,3)へ変更。180実共有frameで根元からの連続部分と木肌の空隙を目視。最終SourceはCameraとInspect説明だけを続けて変更し、対象検査・録画で凍結照合する|

stage-v8の改善点は地面の質感・火の粉・立て薪方向・石のばらつきであり、参照への品質到達とは区別する。単一静止画や短い候補runだけで全frameの時間品質を主張しない。

## 最終確認・実録画・費用

最終結果は[completion](../artifacts/vfx-campfire-reference/completion.json)。9 C#＋manifest＋2 runtime gzipの12 SHAは実GPU Probe／Video／Profileの前後・run間で一致し、全Engine／Live5 DLLも一致した。現行Sourceには描画後に改行／末尾空行だけの整理を施したためraw workspace一致は主張しない。[形式整理の照合](../artifacts/vfx-campfire-reference/source-format-final-verified.json)は正規化したSource全byte一致、再Build3.03秒／警告0／error0、CPU／Cook7項目、132個のIR／Slang Source／SPIR-V／Reflection全byte一致を確認した。公開planはfresh Cook出力rootだけが異なる。旧Scene／炎素材の無変更原本形式を保持し、実測Source／receiptを上書きしない。7件を実GPU20件へ合算せず、同じGPU runを繰り返さない。並行海Sourceを含む全workspace一致は主張しない。前工程の118検査や旧GPU費用を今回Sourceへ合算しない。

|対象|今回の結果|
|---|---|
|実測Source／入力hash・再利用製品hash|実GPU12入力と全Engine／Live5 DLL、全run前後一致。実Live C# compilation SHAはVideo／Profile一致。現行は改行整理のみ、132 Cook artifact一致・raw current不一致を別記|
|対象Build／focused確認|3.33秒／警告0／error0。focused20（CPU／Cook含む）passed。有限clock／残存寿命／GPU field・bounds／停止volume identity／失敗旧版保持／回収を確認。Native最大28／nodes518／resources7|
|3 Particle atlas込み `SaveCurrent` owned bytes|509,446bytes ≤524,288。3 atlas／Material defaults込み。192×128同Sceneで全ProgramBindingを除去し16frame warm後の粒子／体積／画面exact。初期Live478,293bytesはatlasなし|
|caller Scene texturesのbytes／mips|各512×512／10 mip／1,398,100bytes、2枚計2,796,200bytes。caller Sceneが供給しPipeline owned保存と別所有|
|共有1080p producer／consumer Present|Video720／Camera719変更、Profile360／Camera359変更。共有1440×810 scaled Present、通常画像readback／CPU転送0|
|4History世代|両runの4Historyは全世代1、Video frame721／Profile361|
|資源回収|Probe accepted／rejected／cold、Live producer／consumer／sharingとNT handlesを回収。failure／cleanupFailureなし|
|実録画GIF|[Sample内](../assets/showcase/vfx-fire-lab/preview.gif)、768×432／120frame×100ms／12秒、8,633,081bytes。SHA256 `ade6d62de3376cc828cf936fe5260dcd4c687ad3ad2191db66ed97f6ede32156`。実1920×1080 Capture sequence6..720、縮小／paletteだけ、生成・補間frameなし|
|短期Profile|36 native stage、warm31..360の330frame中央値6.199888ms／p95 7.8651456ms。体積2Pass1.229824ms／粒子8Pass .205088ms／Bloom6Pass .564224ms。非Capture Draw wall329frame中央値7.9596ms。active／停止／再開を含む|
|native peak memory|producer798,331,920bytes。短期全360frameで同量、資源回収後live0／allocation0|

通常の描画readback／CPU画像転送と要求したCapture、既存Geometry検査metadataを区別する。GPU queryは共有publication copy／consumer Presentを含めない範囲を明記し、個別Passの中央値を加算しない。短期の数値から安定60FPSや旧製品との高速化を認証しない。

## 残る品質と未確認範囲

参照が示す細く明るい炎の時間連続性、白熱した根元と暗い薪の空隙、煙の自然な広い渦と分裂、照明を受ける石と森の自然さを継続評価する。体積の16stepで細い密度を読むため、ray／Cameraによる欠落とちらつきの余地がある。spriteと体積の重なり、煙／体積のjoint optics、Volume Motion／Temporal／jitter、局所影、一般Scene衝突、燃焼／流体solverは今回追加しない。

Windows CoreCLR／HDR Forward／GPU1の対象確認と、SDK／NativeAOT／GPU2／他Target・全root Build・長期安定60・参照品質認証を区別する。今回の実GPU確認を上の有限Source／製品／対象範囲で受理する。画像層の重なりと粗い先端破断、石の面・遠景幹の自然さを次の画質残務として保持する。解析script初回のProbe teardown field名caseの誤読は失敗logを保持し、receiptを変更せずparserのみ修正した。
